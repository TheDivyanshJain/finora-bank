using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinoraBank.Accounts.Api.Controllers;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Services;

namespace FinoraBank.Tests;

public class AccountsApiTests(AccountsApiFactory factory) : IClassFixture<AccountsApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private HttpClient ClientFor(string userId, string? signingKey = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(userId, signingKey));
        return client;
    }

    private static string NewUser() => Guid.NewGuid().ToString();

    private static async Task<AccountDetail> OpenAsync(HttpClient client, AccountType type = AccountType.Savings)
    {
        var response = await client.PostAsJsonAsync("/api/v1/accounts", new OpenAccountRequest(type), Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AccountDetail>(Json))!;
    }

    private static Task<HttpResponseMessage> DepositAsync(HttpClient client, Guid accountId, decimal amount, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounts/{accountId}/deposits")
        {
            Content = JsonContent.Create(new DepositRequest(amount, null), options: Json)
        };
        if (key is not null)
        {
            request.Headers.Add(AccountsController.IdempotencyHeader, key);
        }

        return client.SendAsync(request);
    }

    [Fact]
    public async Task Request_without_token_is_unauthorized()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_unauthorized()
    {
        var forged = ClientFor(NewUser(), signingKey: "another-key-that-is-long-enough-to-sign-with-0123456789");
        var response = await forged.GetAsync("/api/v1/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Opened_account_is_listed_with_a_masked_number()
    {
        var client = ClientFor(NewUser());
        var opened = await OpenAsync(client, AccountType.Current);

        var list = await client.GetFromJsonAsync<List<AccountSummary>>("/api/v1/accounts", Json);

        var summary = Assert.Single(list!);
        Assert.Equal(opened.Id, summary.Id);
        Assert.Equal(AccountType.Current, summary.Type);
        Assert.Equal(0m, summary.Balance);
        Assert.Equal(12, opened.AccountNumber.Length);
        Assert.Equal("XXXXXXXX" + opened.AccountNumber[^4..], summary.AccountNumber);
    }

    [Fact]
    public async Task Another_customers_account_is_not_found()
    {
        var owner = ClientFor(NewUser());
        var account = await OpenAsync(owner);
        var stranger = ClientFor(NewUser());

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/accounts/{account.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/v1/accounts/{account.Id}/transactions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DepositAsync(stranger, account.Id, 100m)).StatusCode);
        Assert.Empty((await stranger.GetFromJsonAsync<List<AccountSummary>>("/api/v1/accounts", Json))!);
    }

    [Fact]
    public async Task Statement_is_paginated_newest_first()
    {
        var client = ClientFor(NewUser());
        var account = await OpenAsync(client);

        foreach (var amount in new[] { 100m, 250.50m, 49.50m })
        {
            Assert.Equal(HttpStatusCode.OK, (await DepositAsync(client, account.Id, amount)).StatusCode);
        }

        var first = await client.GetFromJsonAsync<StatementPage>(
            $"/api/v1/accounts/{account.Id}/transactions?page=1&pageSize=2", Json);
        var second = await client.GetFromJsonAsync<StatementPage>(
            $"/api/v1/accounts/{account.Id}/transactions?page=2&pageSize=2", Json);

        Assert.Equal(3, first!.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal([49.50m, 250.50m], first.Items.Select(i => i.Amount));
        Assert.Equal(400m, first.Items[0].BalanceAfter);
        Assert.Equal(100m, Assert.Single(second!.Items).Amount);

        var detail = await client.GetFromJsonAsync<AccountDetail>($"/api/v1/accounts/{account.Id}", Json);
        Assert.Equal(400m, detail!.Balance);
    }

    [Fact]
    public async Task Page_size_is_capped()
    {
        var client = ClientFor(NewUser());
        var account = await OpenAsync(client);

        var page = await client.GetFromJsonAsync<StatementPage>(
            $"/api/v1/accounts/{account.Id}/transactions?pageSize=5000", Json);

        Assert.Equal(AccountService.MaxPageSize, page!.PageSize);
    }

    [Fact]
    public async Task Repeating_a_deposit_with_the_same_key_credits_once()
    {
        var client = ClientFor(NewUser());
        var account = await OpenAsync(client);
        var key = Guid.NewGuid().ToString("N");

        var first = await (await DepositAsync(client, account.Id, 500m, key)).Content.ReadFromJsonAsync<StatementLine>(Json);
        var second = await (await DepositAsync(client, account.Id, 500m, key)).Content.ReadFromJsonAsync<StatementLine>(Json);

        Assert.Equal(first!.Id, second!.Id);
        var detail = await client.GetFromJsonAsync<AccountDetail>($"/api/v1/accounts/{account.Id}", Json);
        Assert.Equal(500m, detail!.Balance);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.001")]
    [InlineData("1000000.01")]
    public async Task Invalid_amount_is_rejected(string amount)
    {
        var client = ClientFor(NewUser());
        var account = await OpenAsync(client);

        var response = await DepositAsync(client, account.Id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sixth_account_is_refused()
    {
        var client = ClientFor(NewUser());
        for (var i = 0; i < AccountService.MaxAccountsPerCustomer; i++)
        {
            await OpenAsync(client);
        }

        var response = await client.PostAsJsonAsync("/api/v1/accounts", new OpenAccountRequest(AccountType.Savings), Json);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}

public class MoneyTests
{
    [Theory]
    [InlineData("1", 100)]
    [InlineData("0.01", 1)]
    [InlineData("1234.56", 123456)]
    public void Converts_rupees_to_paise(string rupees, long expected)
    {
        Assert.True(Money.TryToPaise(decimal.Parse(rupees, System.Globalization.CultureInfo.InvariantCulture), out var paise));
        Assert.Equal(expected, paise);
    }

    [Fact]
    public void Masks_all_but_the_last_four_digits() => Assert.Equal("XXXXXXXX9012", Money.Mask("123456789012"));
}
