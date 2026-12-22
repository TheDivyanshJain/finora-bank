using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FinoraBank.Auth.Api.Data;
using FinoraBank.Common.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FinoraBank.Auth.Api.Services;

public sealed record RotatedToken(string UserId, string RefreshToken);

public sealed class TokenService(IOptions<JwtOptions> options, AuthDbContext db, TimeProvider clock, AuditLog audit)
{
    public const string PasswordOnly = "pwd";
    public const string MultiFactor = "mfa";
    private const int MfaTokenMinutes = 5;

    private readonly JwtOptions _jwt = options.Value;

    // A different audience means this token is refused everywhere an access token is expected.
    private string MfaAudience => _jwt.Audience + ":mfa";

    public (string Token, DateTime ExpiresAtUtc) CreateAccessToken(AppUser user, IEnumerable<string> roles, string authMethod)
    {
        var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(_jwt.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(FinoraClaims.Subject, user.Id),
            new(FinoraClaims.Email, user.Email ?? ""),
            new(FinoraClaims.Name, user.FullName),
            new(FinoraClaims.TokenId, Guid.NewGuid().ToString("N")),
            new(FinoraClaims.AuthMethod, authMethod)
        };
        claims.AddRange(roles.Select(r => new Claim(FinoraClaims.Role, r)));

        return (Sign(claims, _jwt.Audience, expires), expires);
    }

    /// <summary>Proof that the password step passed. It only lets the holder attempt the second step.</summary>
    public string CreateMfaToken(AppUser user) => Sign(
        [new Claim(FinoraClaims.Subject, user.Id)],
        MfaAudience,
        clock.GetUtcNow().UtcDateTime.AddMinutes(MfaTokenMinutes));

    public async Task<string?> ValidateMfaTokenAsync(string token)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = _jwt.Issuer,
            ValidAudience = MfaAudience,
            IssuerSigningKey = _jwt.GetSecurityKey(),
            ClockSkew = TimeSpan.FromSeconds(30)
        });
        return result.IsValid ? ((JsonWebToken)result.SecurityToken).Subject : null;
    }

    public async Task<string> IssueRefreshTokenAsync(string userId, CancellationToken ct)
    {
        var raw = AddRefreshToken(userId);
        await db.SaveChangesAsync(ct);
        return raw;
    }

    public async Task<RotatedToken?> RotateRefreshTokenAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var existing = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (existing is null)
        {
            return null;
        }

        var now = clock.GetUtcNow().UtcDateTime;

        if (existing.RevokedAtUtc is not null)
        {
            // A revoked token came back: treat it as stolen and end every session of this user.
            await RevokeAllAsync(existing.UserId, ct);
            await audit.RecordAsync(AuditActions.RefreshReuse, false, existing.UserId, "Revoked refresh token presented; all sessions ended");
            return null;
        }

        if (existing.ExpiresAtUtc <= now)
        {
            return null;
        }

        existing.RevokedAtUtc = now;
        var raw = AddRefreshToken(existing.UserId);
        await db.SaveChangesAsync(ct);
        return new RotatedToken(existing.UserId, raw);
    }

    /// <returns>The user whose token was revoked, if the token was live.</returns>
    public async Task<string?> RevokeAsync(string rawToken, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        var existing = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAtUtc == null, ct);
        if (existing is null)
        {
            return null;
        }

        existing.RevokedAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return existing.UserId;
    }

    public async Task RevokeAllAsync(string userId, CancellationToken ct)
    {
        DateTime? now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), ct);
    }

    private string Sign(IEnumerable<Claim> claims, string audience, DateTime expires)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(_jwt.GetSecurityKey(), SecurityAlgorithms.HmacSha256)
        });
    }

    private string AddRefreshToken(string userId)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var now = clock.GetUtcNow().UtcDateTime;
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = userId,
            TokenHash = Hash(raw),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(_jwt.RefreshTokenDays)
        });
        return raw;
    }

    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
