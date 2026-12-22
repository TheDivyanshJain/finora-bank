using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinoraBank.Auth.Api.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FinoraBank.Tests;

public class AuthApiTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string Password = "Str0ng!Passw0rd";

    // Cookies are handled by hand so a test can replay an old refresh cookie.
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private sealed record Session(TokenResponse Tokens, string RefreshCookie, string SetCookieHeader);

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private async Task<string> RegisterAsync()
    {
        var email = NewEmail();
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Test User"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return email;
    }

    private static async Task<Session> ReadSessionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(AuthController.RefreshCookie + "=", setCookie);
        return new Session((await response.Content.ReadFromJsonAsync<TokenResponse>())!, setCookie.Split(';')[0], setCookie);
    }

    private async Task<Session> LoginAsync(string email) =>
        await ReadSessionAsync(await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)));

    private Task<HttpResponseMessage> PostWithCookieAsync(string path, string? cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Register_login_and_read_profile()
    {
        var email = await RegisterAsync();
        var session = await LoginAsync(email);

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Tokens.AccessToken);
        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await response.Content.ReadFromJsonAsync<ProfileResponse>();
        Assert.Equal(email, profile!.Email);
        Assert.Equal(["Customer"], profile.Roles);
    }

    [Fact]
    public async Task Refresh_token_is_only_in_a_script_proof_same_site_cookie()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(await RegisterAsync(), Password));
        var body = await response.Content.ReadAsStringAsync();
        var session = await ReadSessionAsync(response);

        Assert.Contains("httponly", session.SetCookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", session.SetCookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", session.SetCookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refresh", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Profile_without_token_is_unauthorized()
    {
        var response = await _client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("short1!A")]
    [InlineData("alllowercase123!")]
    [InlineData("NoSpecialChar123")]
    public async Task Weak_password_is_rejected(string password)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/register", new RegisterRequest(NewEmail(), password, "Test User"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_email_is_rejected()
    {
        var email = await RegisterAsync();
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Test User"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_look_the_same()
    {
        var email = await RegisterAsync();

        var wrongPassword = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Wrong!Passw0rd"));
        var unknownEmail = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(NewEmail(), Password));

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        var email = await RegisterAsync();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var failed = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Wrong!Passw0rd"));
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        var locked = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password));
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
    }

    [Fact]
    public async Task Refresh_without_cookie_is_unauthorized()
    {
        var response = await PostWithCookieAsync("/api/v1/auth/refresh", cookie: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reuse_ends_every_session()
    {
        var first = await LoginAsync(await RegisterAsync());

        var second = await ReadSessionAsync(await PostWithCookieAsync("/api/v1/auth/refresh", first.RefreshCookie));
        Assert.NotEqual(first.RefreshCookie, second.RefreshCookie);

        var reused = await PostWithCookieAsync("/api/v1/auth/refresh", first.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, reused.StatusCode);

        var afterReuse = await PostWithCookieAsync("/api/v1/auth/refresh", second.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var session = await LoginAsync(await RegisterAsync());

        var logout = await PostWithCookieAsync("/api/v1/auth/logout", session.RefreshCookie);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var refresh = await PostWithCookieAsync("/api/v1/auth/refresh", session.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
