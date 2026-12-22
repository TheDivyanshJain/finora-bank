using System.Diagnostics.Metrics;

namespace FinoraBank.Ledger.Services;

public static class LedgerMetrics
{
    public const string MeterName = "FinoraBank.Ledger";

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> Transfers = Meter.CreateCounter<long>("finorabank.transfers");

    /// <summary>Time from the customer's request until the money moved, queueing included.</summary>
    public static readonly Histogram<double> SettlementSeconds =
        Meter.CreateHistogram<double>("finorabank.transfer.settlement", "s");
}
