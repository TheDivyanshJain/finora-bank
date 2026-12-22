using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Messaging.ServiceBus;
using FinoraBank.Accounts.Api.Controllers;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Functions;
using FinoraBank.Ledger.Messaging;
using FinoraBank.Ledger.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinoraBank.Tests;

public class TransfersApiTests(AccountsApiFactory factory) : IClassFixture<AccountsApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private HttpClient NewCustomer()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(Guid.NewGuid().ToString()));
        return client;
    }

    private static async Task<AccountDetail> OpenAsync(HttpClient client, decimal openingDeposit = 0)
    {
        var response = await client.PostAsJsonAsync("/api/v1/accounts", new OpenAccountRequest(AccountType.Savings), Json);
        var account = (await response.Content.ReadFromJsonAsync<AccountDetail>(Json))!;
        while (openingDeposit > 0)
        {
            var part = Math.Min(openingDeposit, Money.MaxPerTransaction);
            var deposit = await client.PostAsJsonAsync(
                $"/api/v1/accounts/{account.Id}/deposits", new DepositRequest(part, null), Json);
            Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
            openingDeposit -= part;
        }

        return account;
    }

    private static Task<HttpResponseMessage> TransferAsync(
        HttpClient client, Guid from, string toNumber, decimal amount, string? key = "auto", string? description = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transfers")
        {
            Content = JsonContent.Create(new TransferRequest(from, toNumber, amount, description), options: Json)
        };
        if (key is not null)
        {
            request.Headers.Add(AccountsController.IdempotencyHeader, key == "auto" ? Guid.NewGuid().ToString("N") : key);
        }

        return client.SendAsync(request);
    }

    private static async Task<TransferView> AcceptedAsync(Task<HttpResponseMessage> pending)
    {
        var response = await pending;
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TransferView>(Json))!;
    }

    private async Task<int> DispatchOutboxAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchPendingAsync(CancellationToken.None);
    }

    private static async Task<decimal> BalanceAsync(HttpClient client, Guid accountId) =>
        (await client.GetFromJsonAsync<AccountDetail>($"/api/v1/accounts/{accountId}", Json))!.Balance;

    private static async Task<TransferView> ReadAsync(HttpClient client, Guid transferId) =>
        (await client.GetFromJsonAsync<TransferView>($"/api/v1/transfers/{transferId}", Json))!;

    [Fact]
    public async Task Transfer_is_pending_until_the_message_is_processed_then_moves_the_money()
    {
        var sender = NewCustomer();
        var receiver = NewCustomer();
        var from = await OpenAsync(sender, 1000m);
        var to = await OpenAsync(receiver);

        var transfer = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 400.25m, description: "Rent"));

        Assert.Equal(TransferStatus.Pending, transfer.Status);
        Assert.Equal("XXXXXXXX" + to.AccountNumber[^4..], transfer.ToAccountNumber);
        Assert.Equal(1000m, await BalanceAsync(sender, from.Id));

        await DispatchOutboxAsync();

        Assert.Equal(TransferStatus.Completed, (await ReadAsync(sender, transfer.Id)).Status);
        Assert.Equal(599.75m, await BalanceAsync(sender, from.Id));
        Assert.Equal(400.25m, await BalanceAsync(receiver, to.Id));

        var debit = (await sender.GetFromJsonAsync<StatementPage>($"/api/v1/accounts/{from.Id}/transactions", Json))!.Items[0];
        var credit = (await receiver.GetFromJsonAsync<StatementPage>($"/api/v1/accounts/{to.Id}/transactions", Json))!.Items[0];
        Assert.Equal((EntryType.Debit, 400.25m, 599.75m), (debit.Type, debit.Amount, debit.BalanceAfter));
        Assert.Equal((EntryType.Credit, 400.25m, 400.25m), (credit.Type, credit.Amount, credit.BalanceAfter));
        Assert.Equal(debit.Reference, credit.Reference);
        Assert.Contains("Rent", debit.Description);
    }

    [Fact]
    public async Task Repeating_a_request_with_the_same_key_creates_one_transfer()
    {
        var sender = NewCustomer();
        var from = await OpenAsync(sender, 1000m);
        var to = await OpenAsync(NewCustomer());
        var key = Guid.NewGuid().ToString("N");

        var first = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 300m, key));
        var second = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 300m, key));
        await DispatchOutboxAsync();

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(700m, await BalanceAsync(sender, from.Id));
    }

    [Fact]
    public async Task Function_processes_a_message_and_a_second_delivery_changes_nothing()
    {
        var sender = NewCustomer();
        var receiver = NewCustomer();
        var from = await OpenAsync(sender, 1000m);
        var to = await OpenAsync(receiver);
        var transfer = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 250m));

        for (var delivery = 1; delivery <= 2; delivery++)
        {
            using var scope = factory.Services.CreateScope();
            var function = new ProcessTransferFunction(
                scope.ServiceProvider.GetRequiredService<TransferProcessor>(), NullLogger<ProcessTransferFunction>.Instance);
            var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
                body: BinaryData.FromObjectAsJson(new TransferRequested(transfer.Id)),
                messageId: transfer.Id.ToString("N"),
                deliveryCount: delivery);

            await function.Run(message, CancellationToken.None);
        }

        // The outbox message is still unsent in this test, so this is a third delivery of the same transfer.
        await DispatchOutboxAsync();

        Assert.Equal(TransferStatus.Completed, (await ReadAsync(sender, transfer.Id)).Status);
        Assert.Equal(750m, await BalanceAsync(sender, from.Id));
        Assert.Equal(250m, await BalanceAsync(receiver, to.Id));

        using var check = factory.Services.CreateScope();
        var entries = await check.ServiceProvider.GetRequiredService<AccountsDbContext>().LedgerEntries
            .CountAsync(e => e.Reference == TransferProcessor.ReferenceFor(transfer.Id));
        Assert.Equal(2, entries);
    }

    [Fact]
    public async Task Second_transfer_fails_when_the_first_used_the_money()
    {
        var sender = NewCustomer();
        var receiver = NewCustomer();
        var from = await OpenAsync(sender, 500m);
        var to = await OpenAsync(receiver);

        var first = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 400m));
        var second = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 400m));
        await DispatchOutboxAsync();

        Assert.Equal(TransferStatus.Completed, (await ReadAsync(sender, first.Id)).Status);
        var failed = await ReadAsync(sender, second.Id);
        Assert.Equal(TransferStatus.Failed, failed.Status);
        Assert.Contains("Insufficient funds", failed.FailureReason);
        Assert.Equal(100m, await BalanceAsync(sender, from.Id));
        Assert.Equal(400m, await BalanceAsync(receiver, to.Id));
    }

    [Fact]
    public async Task Opposite_transfers_between_two_accounts_both_complete()
    {
        var a = NewCustomer();
        var b = NewCustomer();
        var accountA = await OpenAsync(a, 1000m);
        var accountB = await OpenAsync(b, 1000m);

        await AcceptedAsync(TransferAsync(a, accountA.Id, accountB.AccountNumber, 100m));
        await AcceptedAsync(TransferAsync(b, accountB.Id, accountA.AccountNumber, 300m));
        Assert.Equal(2, await DispatchOutboxAsync());

        Assert.Equal(1200m, await BalanceAsync(a, accountA.Id));
        Assert.Equal(800m, await BalanceAsync(b, accountB.Id));
    }

    [Fact]
    public async Task Refused_requests_return_clear_errors()
    {
        var sender = NewCustomer();
        var stranger = NewCustomer();
        var from = await OpenAsync(sender, 100m);
        var to = await OpenAsync(stranger);

        Assert.Equal(HttpStatusCode.Conflict, (await TransferAsync(sender, from.Id, to.AccountNumber, 100.01m)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TransferAsync(sender, from.Id, "000000000000", 10m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TransferAsync(sender, from.Id, from.AccountNumber, 10m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TransferAsync(sender, from.Id, "12345", 10m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TransferAsync(sender, from.Id, to.AccountNumber, 0m)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TransferAsync(sender, from.Id, to.AccountNumber, 10m, key: null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TransferAsync(stranger, from.Id, to.AccountNumber, 10m)).StatusCode);
        Assert.Equal(0, await DispatchOutboxAsync());
    }

    [Fact]
    public async Task Daily_limit_is_enforced()
    {
        var sender = NewCustomer();
        var from = await OpenAsync(sender, 300_000m);
        var to = await OpenAsync(NewCustomer());

        await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 150_000m));
        var overLimit = await TransferAsync(sender, from.Id, to.AccountNumber, 50_000.01m);
        var withinLimit = await TransferAsync(sender, from.Id, to.AccountNumber, 50_000m);

        Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
        Assert.Contains("Daily transfer limit", await overLimit.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Accepted, withinLimit.StatusCode);
    }

    [Fact]
    public async Task Another_customer_cannot_read_a_transfer()
    {
        var sender = NewCustomer();
        var from = await OpenAsync(sender, 100m);
        var to = await OpenAsync(NewCustomer());
        var transfer = await AcceptedAsync(TransferAsync(sender, from.Id, to.AccountNumber, 10m));

        var response = await NewCustomer().GetAsync($"/api/v1/transfers/{transfer.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
