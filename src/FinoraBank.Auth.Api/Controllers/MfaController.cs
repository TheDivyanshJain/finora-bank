using System.ComponentModel.DataAnnotations;
using FinoraBank.Auth.Api.Data;
using FinoraBank.Auth.Api.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FinoraBank.Auth.Api.Controllers;

public sealed record MfaSetupResponse(string SharedKey, string OtpAuthUri);

public sealed record MfaCodeRequest([Required, StringLength(10)] string Code);

public sealed record MfaEnabledResponse(IReadOnlyList<string> RecoveryCodes);

/// <summary>Authenticator-app (TOTP) second factor: set up, switch on, switch off.</summary>
[ApiController]
[Authorize]
[Route("api/v1/auth/mfa")]
[EnableRateLimiting(AuthController.LoginRateLimitPolicy)]
public class MfaController(UserManager<AppUser> users, TokenService tokens, AuditLog audit) : ControllerBase
{
    private const string Issuer = "Finora Bank";
    private const int RecoveryCodeCount = 8;

    [HttpPost("setup")]
    public async Task<IActionResult> Setup()
    {
        var user = await users.FindByIdAsync(User.GetUserId()!);
        if (user is null)
        {
            return Unauthorized();
        }

        if (user.TwoFactorEnabled)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Two-step verification is already on");
        }

        await users.ResetAuthenticatorKeyAsync(user);
        var key = (await users.GetAuthenticatorKeyAsync(user))!;
        var uri = $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(user.Email!)}"
            + $"?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";

        return Ok(new MfaSetupResponse(key, uri));
    }

    [HttpPost("enable")]
    public async Task<IActionResult> Enable(MfaCodeRequest request, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(User.GetUserId()!);
        if (user is null)
        {
            return Unauthorized();
        }

        if (user.TwoFactorEnabled)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Two-step verification is already on");
        }

        if (!await VerifyAsync(user, request.Code))
        {
            return InvalidCode();
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);

        // Sessions opened with only a password must not outlive the switch to two steps.
        await tokens.RevokeAllAsync(user.Id, ct);
        await audit.RecordAsync(AuditActions.MfaEnabled, true, user.Id);

        return Ok(new MfaEnabledResponse(codes!.ToList()));
    }

    [HttpPost("disable")]
    public async Task<IActionResult> Disable(MfaCodeRequest request)
    {
        var user = await users.FindByIdAsync(User.GetUserId()!);
        if (user is null)
        {
            return Unauthorized();
        }

        if (!user.TwoFactorEnabled)
        {
            return NoContent();
        }

        if (!await VerifyAsync(user, request.Code))
        {
            await audit.RecordAsync(AuditActions.MfaDisabled, false, user.Id, "Wrong verification code");
            return InvalidCode();
        }

        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await audit.RecordAsync(AuditActions.MfaDisabled, true, user.Id);
        return NoContent();
    }

    private Task<bool> VerifyAsync(AppUser user, string code) =>
        users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code.Replace(" ", ""));

    private ObjectResult InvalidCode() =>
        Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid verification code");
}
