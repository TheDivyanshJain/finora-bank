using System.Text.Json;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Messaging;
using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Ledger.Services;

public enum TransferRequestStatus
{
    Accepted,
    InvalidAmount,
    SourceNotFound,
    SourceNotActive,
    BeneficiaryNotFound,
    SameAccount,
    InsufficientFunds,
    DailyLimitExceeded
}

public sealed record TransferRequestResult(TransferRequestStatus Status, Transfer? Transfer = null);

public sealed class TransferService(AccountsDbContext db, TimeProvider clock)
{
    public const long DailyLimitPaise = 200_000_00;

    public Task<Transfer?> FindAsync(string ownerId, Guid transferId, CancellationToken ct) =>
        db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == transferId && t.OwnerId == ownerId, ct);

    public async Task<TransferRequestResult> RequestAsync(
        string ownerId,
        Guid fromAccountId,
        string toAccountNumber,
        decimal amount,
        string? description,
        string idempotencyKey,
        CancellationToken ct)
    {
        var repeated = await db.Transfers.AsNoTracking()
            .SingleOrDefaultAsync(t => t.OwnerId == ownerId && t.IdempotencyKey == idempotencyKey, ct);
        if (repeated is not null)
        {
            return new TransferRequestResult(TransferRequestStatus.Accepted, repeated);
        }

        if (!Money.TryToPaise(amount, out var paise))
        {
            return new TransferRequestResult(TransferRequestStatus.InvalidAmount);
        }

        var source = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == fromAccountId && a.OwnerId == ownerId, ct);
        if (source is null)
        {
            return new TransferRequestResult(TransferRequestStatus.SourceNotFound);
        }

        if (source.Status != AccountStatus.Active)
        {
            return new TransferRequestResult(TransferRequestStatus.SourceNotActive);
        }

        var beneficiary = await db.Accounts.AsNoTracking()
            .SingleOrDefaultAsync(a => a.AccountNumber == toAccountNumber && a.Status == AccountStatus.Active, ct);
        if (beneficiary is null)
        {
            return new TransferRequestResult(TransferRequestStatus.BeneficiaryNotFound);
        }

        if (beneficiary.Id == source.Id)
        {
            return new TransferRequestResult(TransferRequestStatus.SameAccount);
        }

        // An early answer for the customer. The processor checks the balance again when it moves the money.
        if (source.BalancePaise < paise)
        {
            return new TransferRequestResult(TransferRequestStatus.InsufficientFunds);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var usedToday = await db.Transfers
            .Where(t => t.OwnerId == ownerId && t.CreatedAtUtc >= now.Date && t.Status != TransferStatus.Failed)
            .SumAsync(t => t.AmountPaise, ct);
        if (usedToday + paise > DailyLimitPaise)
        {
            return new TransferRequestResult(TransferRequestStatus.DailyLimitExceeded);
        }

        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            FromAccountId = source.Id,
            ToAccountId = beneficiary.Id,
            ToAccountNumber = beneficiary.AccountNumber,
            AmountPaise = paise,
            Description = description?.Trim() ?? "",
            IdempotencyKey = idempotencyKey,
            Status = TransferStatus.Pending,
            CreatedAtUtc = now
        };

        // Outbox pattern: the transfer and the message that announces it are saved in one database transaction,
        // so a crash can never leave a transfer that nobody was told about.
        db.Transfers.Add(transfer);
        db.OutboxMessages.Add(new OutboxMessage
        {
            Type = TransferRequested.MessageType,
            Payload = JsonSerializer.Serialize(new TransferRequested(transfer.Id)),
            CreatedAtUtc = now
        });
        db.AuditEvents.Add(AuditEvent.Create(
            now, AuditActions.TransferRequested, true, ownerId, ownerId, transfer.Id, $"{Money.FromPaise(paise):0.00}"));
        await db.SaveChangesAsync(ct);

        return new TransferRequestResult(TransferRequestStatus.Accepted, transfer);
    }
}
