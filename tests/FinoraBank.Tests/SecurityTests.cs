using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuthActions = FinoraBank.Auth.Api.Services.AuditActions;
using BankActions = FinoraBank.Ledger.Data.AuditActions;
using FinoraBank.Accounts.Api.Controllers;
using FinoraBank.Auth.Api.Controllers;
using FinoraBank.Auth.Api.Services;
using FinoraBank.Common.Security;
using FinoraBank.Ledger.Data;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinoraBank.Tests;

/// <summary>The same calculation an authenticator app does (RFC 6238).</summary>
internal static class Totp
{
    public static string Code(string base32Key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in base32Key.TrimEnd('=').ToUpperInvariant())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(bytes.ToArray(), counter);
        var offset = hash[^1] & 0x0F;
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, 4)) & 0x7FFFFFFF;
        return (value % 1_000_000).ToString("D6");
    }
}

public class MfaAndAdminAuthTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string Password = "Str0ng!Passw0rd";

    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private async Task<(string Email, string UserId)> RegisterAsync()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Test User"));
        return (email, (await response.Content.ReadFromJsonAsync<RegisterResponse>())!.UserId);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password = Password) =>
        _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(request);
    }

    private async Task<(string Email, string Key, IReadOnlyList<string> RecoveryCodes, string OldCookie)> EnrolAsync()
    {
        var (email, _) = await RegisterAsync();
        var login = await LoginAsync(email);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken!;

        var setup = await (await SendAsync(HttpMethod.Post, "/api/v1/auth/mfa/setup", token))
            .Content.ReadFromJsonAsync<MfaSetupResponse>();
        var enabled = await SendAsync(HttpMethod.Post, "/api/v1/auth/mfa/enable", token, new MfaCodeRequest(Totp.Code(setup!.SharedKey)));
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        var codes = (await enabled.Content.ReadFromJsonAsync<MfaEnabledResponse>())!.RecoveryCodes;

        return (email, setup.SharedKey, codes, cookie);
    }

    private async Task<LoginResponse> PasswordStepAsync(string email) =>
        (await (await LoginAsync(email)).Content.ReadFromJsonAsync<LoginResponse>())!;

    private Task<HttpResponseMessage> CodeStepAsync(string mfaToken, string code) =>
        _client.PostAsJsonAsync("/api/v1/auth/login/mfa", new MfaLoginRequest(mfaToken, code));

    [Fact]
    public async Task With_mfa_on_the_password_alone_gives_no_session()
    {
        var (email, key, _, _) = await EnrolAsync();

        var response = await LoginAsync(email);
        var first = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;

        Assert.True(first.MfaRequired);
        Assert.Null(first.AccessToken);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var asAccessToken = await SendAsync(HttpMethod.Get, "/api/v1/auth/me", first.MfaToken!);
        Assert.Equal(HttpStatusCode.Unauthorized, asAccessToken.StatusCode);

        var second = await CodeStepAsync(first.MfaToken!, Totp.Code(key));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(second.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Enabling_mfa_ends_sessions_opened_with_only_a_password()
    {
        var (_, _, _, oldCookie) = await EnrolAsync();

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("Cookie", oldCookie);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var (email, _, codes, _) = await EnrolAsync();

        var first = await CodeStepAsync((await PasswordStepAsync(email)).MfaToken!, codes[0]);
        var again = await CodeStepAsync((await PasswordStepAsync(email)).MfaToken!, codes[0]);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task Guessing_codes_locks_the_account()
    {
        var (email, key, _, _) = await EnrolAsync();
        var mfaToken = (await PasswordStepAsync(email)).MfaToken!;
        var right = Totp.Code(key);
        var wrong = right == "000000" ? "111111" : "000000";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await CodeStepAsync(mfaToken, wrong)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Locked, (await CodeStepAsync(mfaToken, Totp.Code(key))).StatusCode);
    }

    [Fact]
    public async Task Customers_cannot_use_admin_endpoints_and_tellers_cannot_change_anything()
    {
        var (_, userId) = await RegisterAsync();
        var customer = TestJwt.CreateToken(userId);
        var teller = TestJwt.CreateToken("teller-1", role: BankRoles.Teller);

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, "/api/v1/admin/users", customer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, "/api/v1/admin/audit", customer)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/v1/admin/users", teller)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{userId}/unlock", teller)).StatusCode);
    }

    [Fact]
    public async Task Admin_sees_the_audit_trail_and_unlocks_a_customer()
    {
        var (email, userId) = await RegisterAsync();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await LoginAsync(email, "Wrong!Passw0rd");
        }

        var admin = TestJwt.CreateToken("admin-1", role: BankRoles.Admin);
        var locked = await (await SendAsync(HttpMethod.Get, $"/api/v1/admin/users/{userId}", admin))
            .Content.ReadFromJsonAsync<AdminUser>();
        Assert.True(locked!.LockedOut);

        var unlock = await SendAsync(HttpMethod.Post, $"/api/v1/admin/users/{userId}/unlock", admin);
        Assert.Equal(HttpStatusCode.NoContent, unlock.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email)).StatusCode);

        var trail = await (await SendAsync(HttpMethod.Get, $"/api/v1/admin/audit?subjectId={userId}&pageSize=50", admin))
            .Content.ReadFromJsonAsync<Paged<AuditEntry>>();
        Assert.Equal(5, trail!.Items.Count(a => a.Action == AuthActions.Login && a.Outcome == AuditLog.Failure));
        Assert.Contains(trail.Items, a => a.Detail == "Wrong password; account locked");
        var unlocked = Assert.Single(trail.Items, a => a.Action == AuthActions.UserUnlocked);
        Assert.Equal("admin-1", unlocked.ActorId);
        Assert.DoesNotContain(trail.Items, a => a.Detail?.Contains("Passw0rd") == true);
    }
}

public class AdminAccountsTests(AccountsApiFactory factory) : IClassFixture<AccountsApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private HttpClient ClientFor(string userId, string role = BankRoles.Customer)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestJwt.CreateToken(userId, role: role));
        return client;
    }

    private static async Task<AccountDetail> OpenAsync(HttpClient client) =>
        (await (await client.PostAsJsonAsync("/api/v1/accounts", new OpenAccountRequest(AccountType.Savings), Json))
            .Content.ReadFromJsonAsync<AccountDetail>(Json))!;

    [Fact]
    public async Task A_frozen_account_refuses_money_and_the_change_is_audited()
    {
        var ownerId = Guid.NewGuid().ToString();
        var customer = ClientFor(ownerId);
        var admin = ClientFor("admin-1", BankRoles.Admin);
        var account = await OpenAsync(customer);

        var freeze = await admin.PostAsJsonAsync(
            $"/api/v1/admin/accounts/{account.Id}/status", new AccountStatusRequest(AccountStatus.Frozen, "Suspicious activity"), Json);
        Assert.Equal(HttpStatusCode.OK, freeze.StatusCode);

        var deposit = await customer.PostAsJsonAsync($"/api/v1/accounts/{account.Id}/deposits", new DepositRequest(100m, null), Json);
        Assert.Equal(HttpStatusCode.Conflict, deposit.StatusCode);

        var trail = await admin.GetFromJsonAsync<List<AccountAuditEntry>>($"/api/v1/admin/accounts-audit?subjectId={ownerId}", Json);
        var change = Assert.Single(trail!, a => a.Action == BankActions.AccountStatusChanged);
        Assert.Equal("admin-1", change.ActorId);
        Assert.Equal("Active -> Frozen: Suspicious activity", change.Detail);
        Assert.Contains(trail!, a => a.Action == BankActions.AccountOpened);
    }

    [Fact]
    public async Task Customers_and_tellers_cannot_freeze_accounts()
    {
        var ownerId = Guid.NewGuid().ToString();
        var customer = ClientFor(ownerId);
        var account = await OpenAsync(customer);
        var body = new AccountStatusRequest(AccountStatus.Frozen, "test");
        var path = $"/api/v1/admin/accounts/{account.Id}/status";

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsJsonAsync(path, body, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ClientFor("t", BankRoles.Teller).PostAsJsonAsync(path, body, Json)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync($"/api/v1/admin/accounts?ownerId={ownerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ClientFor("t", BankRoles.Teller).GetAsync($"/api/v1/admin/accounts?ownerId={ownerId}")).StatusCode);
    }
}
