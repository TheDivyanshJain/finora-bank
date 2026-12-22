using FinoraBank.Ledger.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinoraBank.Ledger.Services;

/// <summary>
/// Moves the money for one transfer. Safe to call more than once for the same transfer,
/// because a message queue delivers at least once.
/// </summary>
public sealed class TransferProcessor(AccountsDbContext db, TimeProvider clock, ILogger<TransferProcessor> logger)
{
    public static string ReferenceFor(Guid transferId) => $"TRF-{transferId:N}";

    public async Task ProcessAsync(Guid transferId, CancellationToken ct)
    {
        var transfer = await db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == transferId, ct);
        if (transfer is null)
        {
            logger.LogWarning("Transfer {TransferId} does not exist", transferId);
            return;
        }

        if (transfer.Status != TransferStatus.Pending)
        {
            return;
        }

        var amount = transfer.AmountPaise;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        async Task<bool> DebitAsync() => await db.Accounts
            .Where(a => a.Id == transfer.FromAccountId && a.Status == AccountStatus.Active && a.BalancePaise >= amount)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.BalancePaise, a => a.BalancePaise - amount), ct) == 1;

        async Task<bool> CreditAsync() => await db.Accounts
            .Where(a => a.Id == transfer.ToAccountId && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.BalancePaise, a => a.BalancePaise + amount), ct) == 1;

        // Both accounts are always locked in the same order, so two opposite transfers cannot deadlock.
        var debitFirst = transfer.FromAccountId.CompareTo(transfer.ToAccountId) < 0;
        bool debited, credited;
        if (debitFirst)
        {
            debited = await DebitAsync();
            credited = debited && await CreditAsync();
        }
        else
        {
            credited = await CreditAsync();
            debited = credited && await DebitAsync();
        }

        if (!debited || !credited)
        {
            await transaction.RollbackAsync(ct);
            var sourceRefused = debitFirst ? !debited : credited;
            await FailAsync(
                transfer,
                sourceRefused ? "Insufficient funds or the source account is not active" : "Beneficiary account is not available",
                ct);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        DateTime? completedAt = now;
        var claimed = await db.Transfers
            .Where(t => t.Id == transferId && t.Status == TransferStatus.Pending)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.Status, TransferStatus.Completed).SetProperty(t => t.CompletedAtUtc, completedAt),
                ct);
        if (claimed == 0)
        {
            // Another delivery of the same message finished first.
            await transaction.RollbackAsync(ct);
            return;
        }

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == transfer.FromAccountId || a.Id == transfer.ToAccountId)
            .ToDictionaryAsync(a => a.Id, ct);
        var source = accounts[transfer.FromAccountId];
        var beneficiary = accounts[transfer.ToAccountId];
        var note = transfer.Description.Length > 0 ? $" · {transfer.Description}" : "";

        // Double entry: every transfer writes one debit and one credit of the same amount.
        db.LedgerEntries.Add(new LedgerEntry
        {
            AccountId = source.Id,
            Type = EntryType.Debit,
            AmountPaise = amount,
            BalanceAfterPaise = source.BalancePaise,
            Description = $"Transfer to {Money.Mask(beneficiary.AccountNumber)}{note}",
            Reference = ReferenceFor(transferId),
            CreatedAtUtc = now
        });
        db.LedgerEntries.Add(new LedgerEntry
        {
            AccountId = beneficiary.Id,
            Type = EntryType.Credit,
            AmountPaise = amount,
            BalanceAfterPaise = beneficiary.BalancePaise,
            Description = $"Transfer from {Money.Mask(source.AccountNumber)}{note}",
            Reference = ReferenceFor(transferId),
            CreatedAtUtc = now
        });

        db.AuditEvents.Add(AuditEvent.Create(
            now, AuditActions.TransferCompleted, true, AuditEvent.System, transfer.OwnerId, transferId,
            $"{Money.FromPaise(amount):0.00}"));

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        LedgerMetrics.Transfers.Add(1, new KeyValuePair<string, object?>("status", "completed"));
        LedgerMetrics.SettlementSeconds.Record((now - transfer.CreatedAtUtc).TotalSeconds);
    }

    private async Task FailAsync(Transfer transfer, string reason, CancellationToken ct)
    {
        DateTime? now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var failed = await db.Transfers
            .Where(t => t.Id == transfer.Id && t.Status == TransferStatus.Pending)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.Status, TransferStatus.Failed)
                    .SetProperty(t => t.FailureReason, reason)
                    .SetProperty(t => t.CompletedAtUtc, now),
                ct);
        if (failed == 0)
        {
            return;
        }

        db.AuditEvents.Add(AuditEvent.Create(
            now.Value, AuditActions.TransferFailed, false, AuditEvent.System, transfer.OwnerId, transfer.Id, reason));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        LedgerMetrics.Transfers.Add(1, new KeyValuePair<string, object?>("status", "failed"));
    }
}
