using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FinoraBank.Ledger.Data;
using FinoraBank.Auth.Api.Data;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FinoraBank.Tests;

internal static class TestJwt
{
    public static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public static string CreateToken(string userId, string? signingKey = null, string role = BankRoles.Customer)
    {
        var defaults = new JwtOptions();
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = defaults.Issuer,
            Audience = defaults.Audience,
            Subject = new ClaimsIdentity([new Claim(FinoraClaims.Subject, userId), new Claim(FinoraClaims.Role, role)]),
            NotBefore = now,
            Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? Key)), SecurityAlgorithms.HmacSha256)
        });
    }
}

public abstract class SqliteApiFactory<TProgram, TContext> : WebApplicationFactory<TProgram>
    where TProgram : class
    where TContext : DbContext
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        _connection.Open();

        builder.UseEnvironment("Testing");
        builder.UseSetting("Jwt:SigningKey", TestJwt.Key);
        builder.UseSetting("RateLimiting:LoginPermitPerMinute", "1000");
        builder.UseSetting("Outbox:WorkerEnabled", "false");

        builder.ConfigureServices(services =>
        {
            var sqlServer = services
                .Where(d => d.ServiceType == typeof(DbContextOptions<TContext>)
                    || d.ServiceType == typeof(IDbContextOptionsConfiguration<TContext>))
                .ToList();
            foreach (var descriptor in sqlServer)
            {
                services.Remove(descriptor);
            }

            services.AddDbContext<TContext>(o => o.UseSqlite(_connection));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreated();
        return host;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

public sealed class AuthApiFactory : SqliteApiFactory<FinoraBank.Auth.Api.Program, AuthDbContext>;

public sealed class AccountsApiFactory : SqliteApiFactory<FinoraBank.Accounts.Api.Program, AccountsDbContext>;
