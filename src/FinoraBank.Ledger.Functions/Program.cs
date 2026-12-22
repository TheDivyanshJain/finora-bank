using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Services;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using OpenTelemetry.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices((context, services) =>
    {
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AccountsDbContext>(o =>
            o.UseSqlServer(context.Configuration.GetConnectionString("AccountsDb")));
        services.AddScoped<TransferProcessor>();
        if (!string.IsNullOrWhiteSpace(context.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
        {
            services.AddOpenTelemetry()
                .WithMetrics(metrics => metrics.AddMeter(LedgerMetrics.MeterName))
                .UseFunctionsWorkerDefaults()
                .UseAzureMonitorExporter();
        }
    })
    .Build();

await host.RunAsync();
