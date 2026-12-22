using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FinoraBank.Admin.Services;

public sealed record LoginResult(bool MfaRequired, string? MfaToken, string? AccessToken, DateTime? ExpiresAtUtc);

public sealed record StaffProfile(string UserId, string Email, string FullName, List<string> Roles);

public sealed record Customer(string UserId, string Email, string FullName, bool MfaEnabled, bool LockedOut, List<string>? Roles);

public sealed record Paged<T>(List<T> Items, int Page, int PageSize, int TotalCount, int TotalPages);

public sealed record CustomerAccount(
    Guid Id, string OwnerId, string AccountNumber, string Type, string Status, decimal Balance, DateTime CreatedAtUtc);

public sealed record AuditRow(
    long Id, DateTime OccurredAtUtc, string Action, string Outcome, string? ActorId, string? SubjectId, string? Detail,
    string? IpAddress = null, string? ResourceId = null);

public sealed class ApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

public abstract class ApiClient(HttpClient http, IHttpContextAccessor context)
{
    public const string AccessTokenName = "access_token";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    protected HttpClient Http => http;

    protected async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, string? token = null, string? cookie = null)
    {
        var request = new HttpRequestMessage(method, path);
        token ??= await context.HttpContext!.GetTokenAsync(AccessTokenName);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(response.StatusCode, await DescribeAsync(response));
        }

        return response;
    }

    protected async Task<T> ReadAsync<T>(HttpMethod method, string path, object? body = null, string? token = null)
    {
        using var response = await SendAsync(method, path, body, token);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string> DescribeAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return "Too many attempts. Please wait a minute and try again.";
        }

        try
        {
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (problem.RootElement.TryGetProperty("title", out var title))
            {
                return title.GetString() ?? "The request was refused.";
            }
        }
        catch (JsonException)
        {
        }

        return "The request was refused.";
    }
}

public sealed class AuthApiClient(HttpClient http, IHttpContextAccessor context) : ApiClient(http, context)
{
    public Task<(LoginResult Result, string? RefreshCookie)> LoginAsync(string email, string password) =>
        SignInAsync("api/v1/auth/login", new { email, password });

    public Task<(LoginResult Result, string? RefreshCookie)> LoginMfaAsync(string mfaToken, string code) =>
        SignInAsync("api/v1/auth/login/mfa", new { mfaToken, code });

    /// <summary>The portal keeps only the short-lived access token, so the refresh token is revoked straight away.</summary>
    public async Task RevokeAsync(string refreshCookie) =>
        (await SendAsync(HttpMethod.Post, "api/v1/auth/logout", cookie: refreshCookie)).Dispose();

    public Task<StaffProfile> ProfileAsync(string token) =>
        ReadAsync<StaffProfile>(HttpMethod.Get, "api/v1/auth/me", token: token);

    public Task<Paged<Customer>> CustomersAsync(string? search, int page) => ReadAsync<Paged<Customer>>(
        HttpMethod.Get, $"api/v1/admin/users?search={Uri.EscapeDataString(search ?? "")}&page={page}&pageSize=10");

    public Task<Customer> CustomerAsync(string id) =>
        ReadAsync<Customer>(HttpMethod.Get, $"api/v1/admin/users/{Uri.EscapeDataString(id)}");

    public async Task UnlockAsync(string id) =>
        (await SendAsync(HttpMethod.Post, $"api/v1/admin/users/{Uri.EscapeDataString(id)}/unlock")).Dispose();

    public Task<Paged<AuditRow>> AuditAsync(string? subjectId, int page) => ReadAsync<Paged<AuditRow>>(
        HttpMethod.Get, $"api/v1/admin/audit?subjectId={Uri.EscapeDataString(subjectId ?? "")}&page={page}&pageSize=20");

    private async Task<(LoginResult, string?)> SignInAsync(string path, object body)
    {
        using var response = await Http.PostAsJsonAsync(path, body);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(response.StatusCode, response.StatusCode switch
            {
                HttpStatusCode.Locked => "Account temporarily locked.",
                HttpStatusCode.TooManyRequests => "Too many attempts. Please wait a minute and try again.",
                _ => "Sign-in failed. Check your details and try again."
            });
        }

        var cookie = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.First().Split(';')[0] : null;
        return ((await response.Content.ReadFromJsonAsync<LoginResult>())!, cookie);
    }
}

public sealed class AccountsApiClient(HttpClient http, IHttpContextAccessor context) : ApiClient(http, context)
{
    public Task<List<CustomerAccount>> AccountsAsync(string ownerId) => ReadAsync<List<CustomerAccount>>(
        HttpMethod.Get, $"api/v1/admin/accounts?ownerId={Uri.EscapeDataString(ownerId)}");

    public async Task SetStatusAsync(Guid accountId, string status, string reason) =>
        (await SendAsync(HttpMethod.Post, $"api/v1/admin/accounts/{accountId}/status", new { status, reason })).Dispose();

    public Task<List<AuditRow>> AuditAsync(string? subjectId) => ReadAsync<List<AuditRow>>(
        HttpMethod.Get, $"api/v1/admin/accounts-audit?subjectId={Uri.EscapeDataString(subjectId ?? "")}");
}

/// <summary>An expired access token sends the staff member back to sign in.</summary>
public sealed class ApiErrorFilter : IAsyncExceptionFilter
{
    public async Task OnExceptionAsync(ExceptionContext context)
    {
        if (context.Exception is ApiException { Status: HttpStatusCode.Unauthorized })
        {
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            context.Result = new RedirectToActionResult("Login", "Account", null);
            context.ExceptionHandled = true;
        }
    }
}
