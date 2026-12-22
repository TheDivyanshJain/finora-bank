using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace FinoraBank.Common.Security;

public static class JwtAuthenticationExtensions
{
    public static IServiceCollection AddFinoraJwtAuthentication(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .Validate(
                o => Encoding.UTF8.GetByteCount(o.SigningKey) >= JwtOptions.MinimumKeyBytes,
                "Jwt:SigningKey is missing or shorter than 32 bytes. Set it with dotnet user-secrets or an environment variable.")
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Value.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Value.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = jwt.Value.GetSecurityKey(),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = FinoraClaims.Subject,
                    RoleClaimType = FinoraClaims.Role
                };
            });

        services.AddAuthorization();
        return services;
    }

    public static string? GetUserId(this ClaimsPrincipal user) => user.FindFirstValue(FinoraClaims.Subject);
}

public static class FinoraClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string TokenId = "jti";
    public const string AuthMethod = "amr";
}

public static class BankRoles
{
    public const string Customer = "Customer";
    public const string Teller = "Teller";
    public const string Admin = "Admin";

    /// <summary>Staff who may read customer data in the back office.</summary>
    public const string BackOffice = Admin + "," + Teller;
}
