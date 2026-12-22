using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace FinoraBank.Common.Telemetry;

public static class TelemetryExtensions
{
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    /// <summary>
    /// Sends requests, dependencies (HTTP and SQL), logs and metrics to Application Insights.
    /// Does nothing when no connection string is configured, so local runs and tests stay offline.
    /// </summary>
    public static IHostApplicationBuilder AddFinoraTelemetry(
        this IHostApplicationBuilder builder, string serviceName, params string[] meters)
    {
        var connectionString = builder.Configuration[ConnectionStringKey];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return builder;
        }

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithMetrics(metrics => metrics.AddMeter(meters))
            .UseAzureMonitor(options => options.ConnectionString = connectionString);
        return builder;
    }
}
