using System.Threading.RateLimiting;
using FinoraBank.Auth.Api.Controllers;
using FinoraBank.Auth.Api.Data;
using FinoraBank.Auth.Api.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using FinoraBank.Common.Telemetry;

namespace FinoraBank.Auth.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddFinoraTelemetry("auth-api");

        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(TimeProvider.System);

        builder.Services.AddDbContext<AuthDbContext>(o =>
            o.UseSqlServer(builder.Configuration.GetConnectionString("AuthDb")));

        builder.Services
            .AddIdentityCore<AppUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 10;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AuthDbContext>()
            .AddTokenProvider<AuthenticatorTokenProvider<AppUser>>(TokenOptions.DefaultAuthenticatorProvider);

        builder.Services.AddFinoraJwtAuthentication();
        builder.Services.AddScoped<AuditLog>();
        builder.Services.AddScoped<TokenService>();

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(AuthController.LoginRateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = context.RequestServices.GetRequiredService<IConfiguration>()
                            .GetValue("RateLimiting:LoginPermitPerMinute", 10),
                        Window = TimeSpan.FromMinutes(1)
                    }));
        });

        builder.Services.AddHealthChecks().AddDbContextCheck<AuthDbContext>(tags: ["ready"]);

        var app = builder.Build();

        // "--migrate" updates the schema and exits: containers run it once, before the API instances start.
        var migrateOnly = args.Contains("--migrate");
        if (migrateOnly || app.Environment.IsDevelopment())
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync();
            await SeedAdminAsync(scope.ServiceProvider, app.Configuration);
        }

        if (migrateOnly)
        {
            return;
        }

        app.UseExceptionHandler();
        app.UseHttpsRedirection();
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

        await app.RunAsync();
    }

    // Creates the first back-office user when Seed:AdminEmail and Seed:AdminPassword are configured.
    private static async Task SeedAdminAsync(IServiceProvider services, IConfiguration configuration)
    {
        var email = configuration["Seed:AdminEmail"];
        var password = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(email) is not null)
        {
            return;
        }

        var admin = new AppUser { UserName = email, Email = email, FullName = "Back Office Admin" };
        var created = await users.CreateAsync(admin, password);
        if (created.Succeeded)
        {
            await users.AddToRoleAsync(admin, BankRoles.Admin);
        }
        else
        {
            services.GetRequiredService<ILogger<Program>>().LogWarning(
                "Admin seed failed: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
        }
    }
}
