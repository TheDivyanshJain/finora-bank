using System.ComponentModel.DataAnnotations;
using FinoraBank.Auth.Api.Data;
using FinoraBank.Auth.Api.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace FinoraBank.Auth.Api.Controllers;

public sealed record RegisterRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required, StringLength(100)] string Password,
    [Required, StringLength(100, MinimumLength = 2)] string FullName);

public sealed record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public sealed record MfaLoginRequest([Required] string MfaToken, [Required, StringLength(20)] string Code);

public sealed record RegisterResponse(string UserId);

public sealed record TokenResponse(string AccessToken, DateTime ExpiresAtUtc);

/// <summary>Either the tokens, or a request for the second step when the user has MFA switched on.</summary>
public sealed record LoginResponse(bool MfaRequired, string? MfaToken, string? AccessToken, DateTime? ExpiresAtUtc);

public sealed record ProfileResponse(string UserId, string Email, string FullName, IList<string> Roles, bool MfaEnabled);

[ApiController]
[Route("api/v1/auth")]
public class AuthController(
    UserManager<AppUser> users, TokenService tokens, AuditLog audit, IOptions<JwtOptions> jwt, TimeProvider clock)
    : ControllerBase
{
    public const string LoginRateLimitPolicy = "login";
    public const string RefreshCookie = "bb_refresh";
    private const string RefreshCookiePath = "/api/v1/auth";

    [HttpPost("register")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = new AppUser { UserName = request.Email, Email = request.Email, FullName = request.FullName.Trim() };

        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return IdentityProblem(created);
        }

        var inRole = await users.AddToRoleAsync(user, BankRoles.Customer);
        if (!inRole.Succeeded)
        {
            await users.DeleteAsync(user);
            return IdentityProblem(inRole);
        }

        await audit.RecordAsync(AuditActions.Registered, true, user.Id);
        return StatusCode(StatusCodes.Status201Created, new RegisterResponse(user.Id));
    }

    [HttpPost("login")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            await audit.RecordAsync(AuditActions.Login, false, null, "Unknown email");
            return InvalidCredentials();
        }

        if (await users.IsLockedOutAsync(user))
        {
            await audit.RecordAsync(AuditActions.Login, false, user.Id, "Account locked");
            return Locked();
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            await audit.RecordAsync(
                AuditActions.Login, false, user.Id,
                await users.IsLockedOutAsync(user) ? "Wrong password; account locked" : "Wrong password");
            return InvalidCredentials();
        }

        if (user.TwoFactorEnabled)
        {
            return Ok(new LoginResponse(true, tokens.CreateMfaToken(user), null, null));
        }

        return await CompleteSignInAsync(user, TokenService.PasswordOnly, AuditActions.Login, ct);
    }

    [HttpPost("login/mfa")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> LoginMfa(MfaLoginRequest request, CancellationToken ct)
    {
        var userId = await tokens.ValidateMfaTokenAsync(request.MfaToken);
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null || !user.TwoFactorEnabled)
        {
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Sign-in expired",
                detail: "Enter your email and password again.");
        }

        if (await users.IsLockedOutAsync(user))
        {
            return Locked();
        }

        var code = request.Code.Trim();
        var verified =
            await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code.Replace(" ", ""))
            || (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded;
        if (!verified)
        {
            await users.AccessFailedAsync(user);
            await audit.RecordAsync(AuditActions.LoginMfa, false, user.Id, "Wrong verification code");
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid verification code");
        }

        return await CompleteSignInAsync(user, TokenService.MultiFactor, AuditActions.LoginMfa, ct);
    }

    [HttpPost("refresh")]
    [EnableRateLimiting(LoginRateLimitPolicy)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        var presented = Request.Cookies[RefreshCookie];
        var rotated = string.IsNullOrEmpty(presented) ? null : await tokens.RotateRefreshTokenAsync(presented, ct);
        var user = rotated is null ? null : await users.FindByIdAsync(rotated.UserId);
        if (rotated is null || user is null || await users.IsLockedOutAsync(user))
        {
            ClearRefreshCookie();
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Session expired");
        }

        SetRefreshCookie(rotated.RefreshToken);

        // A refresh cookie for an MFA user exists only because an earlier sign-in passed the second step.
        return Ok(await CreateAccessTokenAsync(
            user, user.TwoFactorEnabled ? TokenService.MultiFactor : TokenService.PasswordOnly));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var presented = Request.Cookies[RefreshCookie];
        if (!string.IsNullOrEmpty(presented) && await tokens.RevokeAsync(presented, ct) is { } userId)
        {
            await audit.RecordAsync(AuditActions.Logout, true, userId);
        }

        ClearRefreshCookie();
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await users.FindByIdAsync(User.GetUserId()!);
        if (user is null)
        {
            return Unauthorized();
        }

        return Ok(new ProfileResponse(
            user.Id, user.Email!, user.FullName, await users.GetRolesAsync(user), user.TwoFactorEnabled));
    }

    private async Task<IActionResult> CompleteSignInAsync(AppUser user, string authMethod, string action, CancellationToken ct)
    {
        await users.ResetAccessFailedCountAsync(user);
        SetRefreshCookie(await tokens.IssueRefreshTokenAsync(user.Id, ct));
        await audit.RecordAsync(action, true, user.Id);

        var access = await CreateAccessTokenAsync(user, authMethod);
        return Ok(new LoginResponse(false, null, access.AccessToken, access.ExpiresAtUtc));
    }

    private async Task<TokenResponse> CreateAccessTokenAsync(AppUser user, string authMethod)
    {
        var (accessToken, expiresAtUtc) = tokens.CreateAccessToken(user, await users.GetRolesAsync(user), authMethod);
        return new TokenResponse(accessToken, expiresAtUtc);
    }

    // The refresh token only ever travels in a cookie that scripts cannot read and that is not sent cross-site.
    private void SetRefreshCookie(string refreshToken) =>
        Response.Cookies.Append(RefreshCookie, refreshToken, RefreshCookieOptions(
            clock.GetUtcNow().AddDays(jwt.Value.RefreshTokenDays)));

    private void ClearRefreshCookie() =>
        Response.Cookies.Delete(RefreshCookie, RefreshCookieOptions(expires: null));

    private CookieOptions RefreshCookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = RefreshCookiePath,
        Expires = expires
    };

    private ObjectResult InvalidCredentials() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid email or password");

    private ObjectResult Locked() => Problem(
        statusCode: StatusCodes.Status423Locked,
        title: "Account temporarily locked",
        detail: "Too many failed sign-in attempts. Try again later.");

    private ActionResult IdentityProblem(IdentityResult result)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(error.Code, error.Description);
        }

        return ValidationProblem(ModelState);
    }
}
