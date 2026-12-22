using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using FinoraBank.Admin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinoraBank.Admin.Controllers;

public sealed class LoginModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

public sealed class CodeModel
{
    [Required]
    public string MfaToken { get; set; } = "";

    [Required, Display(Name = "Verification code")]
    public string Code { get; set; } = "";
}

[AllowAnonymous]
public class AccountController(AuthApiClient auth) : Controller
{
    private static readonly string[] StaffRoles = ["Admin", "Teller"];

    [HttpGet]
    public IActionResult Login() => View(new LoginModel());

    [HttpPost]
    public async Task<IActionResult> Login(LoginModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var (result, cookie) = await auth.LoginAsync(model.Email, model.Password);
            return result.MfaRequired
                ? View("Code", new CodeModel { MfaToken = result.MfaToken! })
                : await SignInStaffAsync(result, cookie);
        }
        catch (ApiException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View(model);
        }
    }

    [HttpPost]
    public async Task<IActionResult> Code(CodeModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            var (result, cookie) = await auth.LoginMfaAsync(model.MfaToken, model.Code);
            return await SignInStaffAsync(result, cookie);
        }
        catch (ApiException ex)
        {
            ModelState.AddModelError("", ex.Message);
            return View(model);
        }
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    public IActionResult Denied() => View();

    public IActionResult Error() => View();

    private async Task<IActionResult> SignInStaffAsync(LoginResult result, string? refreshCookie)
    {
        if (refreshCookie is not null)
        {
            await auth.RevokeAsync(refreshCookie);
        }

        var profile = await auth.ProfileAsync(result.AccessToken!);
        if (!profile.Roles.Intersect(StaffRoles).Any())
        {
            ModelState.AddModelError("", "This portal is for bank staff only.");
            return View("Login", new LoginModel());
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, profile.UserId), new(ClaimTypes.Name, profile.FullName) };
        claims.AddRange(profile.Roles.Select(role => new Claim(ClaimTypes.Role, role)));

        // The access token is stored inside the encrypted, HttpOnly cookie and expires with it.
        var properties = new AuthenticationProperties { ExpiresUtc = DateTime.SpecifyKind(result.ExpiresAtUtc!.Value, DateTimeKind.Utc) };
        properties.StoreTokens([new AuthenticationToken { Name = ApiClient.AccessTokenName, Value = result.AccessToken! }]);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            properties);

        return RedirectToAction("Index", "Customers");
    }
}
