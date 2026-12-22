using System.Text.Json.Serialization;
using FinoraBank.Accounts.Api.Messaging;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Messaging;
using FinoraBank.Ledger.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using FinoraBank.Common.Telemetry;

namespace FinoraBank.Accounts.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddFinoraTelemetry("accounts-api", LedgerMetrics.MeterName);

        builder.Services.AddControllers()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(TimeProvider.System);

        builder.Services.AddDbContext<AccountsDbContext>(o =>
            o.UseSqlServer(builder.Configuration.GetConnectionString("AccountsDb")));

        builder.Services.AddFinoraJwtAuthentication();
        builder.Services.AddScoped<AccountService>();
        builder.Services.AddScoped<TransferService>();
        builder.Services.AddScoped<TransferProcessor>();
        builder.Services.AddScoped<OutboxDispatcher>();
        builder.Services.AddSingleton<ITransferPublisher>(services =>
        {
            var serviceBus = services.GetRequiredService<IConfiguration>()["ServiceBus:ConnectionString"];
            return string.IsNullOrWhiteSpace(serviceBus)
                ? new InProcessTransferPublisher(services.GetRequiredService<IServiceScopeFactory>())
                : new ServiceBusTransferPublisher(serviceBus);
        });
        builder.Services.AddHostedService<OutboxWorker>();

        builder.Services.AddHealthChecks().AddDbContextCheck<AccountsDbContext>(tags: ["ready"]);

        var app = builder.Build();

        // "--migrate" updates the schema and exits: containers run it once, before the API instances start.
        var migrateOnly = args.Contains("--migrate");
        if (migrateOnly || app.Environment.IsDevelopment())
        {
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().Database.MigrateAsync();
        }

        if (migrateOnly)
        {
            return;
        }

        app.UseExceptionHandler();
        app.UseHttpsRedirection();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

        await app.RunAsync();
    }
}
