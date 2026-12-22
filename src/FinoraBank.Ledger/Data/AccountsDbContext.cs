using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Ledger.Data;

public enum AccountType { Savings, Current }

public enum AccountStatus { Active, Frozen, Closed }

public enum EntryType { Credit, Debit }

public enum TransferStatus { Pending, Completed, Failed }

public class Account
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public AccountType Type { get; set; }
    public AccountStatus Status { get; set; }
    public long BalancePaise { get; set; }
    public string Currency { get; set; } = "INR";
    public DateTime CreatedAtUtc { get; set; }
}

public class LedgerEntry
{
    public long Id { get; set; }
    public Guid AccountId { get; set; }
    public EntryType Type { get; set; }
    public long AmountPaise { get; set; }
    public long BalanceAfterPaise { get; set; }
    public string Description { get; set; } = "";
    public string Reference { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}

public class Transfer
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public Guid FromAccountId { get; set; }
    public Guid ToAccountId { get; set; }
    public string ToAccountNumber { get; set; } = "";
    public long AmountPaise { get; set; }
    public string Description { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public TransferStatus Status { get; set; }
    public string? FailureReason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public class OutboxMessage
{
    public long Id { get; set; }
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public int Attempts { get; set; }
}

/// <summary>One money-relevant event. Rows are only ever inserted, never changed or deleted.</summary>
public class AuditEvent
{
    public const string Success = "Success";
    public const string Failure = "Failure";
    public const string System = "system";

    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string Action { get; set; } = "";
    public string Outcome { get; set; } = "";
    public string? ActorId { get; set; }

    /// <summary>The customer the event is about.</summary>
    public string? SubjectId { get; set; }

    /// <summary>The account or transfer the event is about.</summary>
    public string? ResourceId { get; set; }
    public string? Detail { get; set; }

    public static AuditEvent Create(
        DateTime nowUtc, string action, bool succeeded, string? actorId, string? subjectId, Guid resourceId, string? detail = null) =>
        new()
        {
            OccurredAtUtc = nowUtc,
            Action = action,
            Outcome = succeeded ? Success : Failure,
            ActorId = actorId,
            SubjectId = subjectId,
            ResourceId = resourceId.ToString(),
            Detail = detail is { Length: > 300 } ? detail[..300] : detail
        };
}

public static class AuditActions
{
    public const string AccountOpened = "account.opened";
    public const string AccountDeposit = "account.deposit";
    public const string AccountStatusChanged = "account.status.changed";
    public const string TransferRequested = "transfer.requested";
    public const string TransferCompleted = "transfer.completed";
    public const string TransferFailed = "transfer.failed";
}

public class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Transfer> Transfers => Set<Transfer>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Account>(e =>
        {
            e.Property(a => a.OwnerId).HasMaxLength(450);
            e.Property(a => a.AccountNumber).HasMaxLength(12);
            e.Property(a => a.Currency).HasMaxLength(3);
            e.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(a => a.AccountNumber).IsUnique();
            e.HasIndex(a => a.OwnerId);
        });

        builder.Entity<LedgerEntry>(e =>
        {
            e.Property(t => t.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.Description).HasMaxLength(200);
            e.Property(t => t.Reference).HasMaxLength(64);
            e.HasIndex(t => new { t.AccountId, t.Reference }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Transfer>(e =>
        {
            e.Property(t => t.OwnerId).HasMaxLength(450);
            e.Property(t => t.ToAccountNumber).HasMaxLength(12);
            e.Property(t => t.Description).HasMaxLength(100);
            e.Property(t => t.IdempotencyKey).HasMaxLength(64);
            e.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.FailureReason).HasMaxLength(200);
            e.HasIndex(t => new { t.OwnerId, t.IdempotencyKey }).IsUnique();
            e.HasIndex(t => new { t.OwnerId, t.CreatedAtUtc });
            e.HasOne<Account>().WithMany().HasForeignKey(t => t.FromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(t => t.ToAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<AuditEvent>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(60);
            e.Property(a => a.Outcome).HasMaxLength(10);
            e.Property(a => a.ActorId).HasMaxLength(450);
            e.Property(a => a.SubjectId).HasMaxLength(450);
            e.Property(a => a.ResourceId).HasMaxLength(36);
            e.Property(a => a.Detail).HasMaxLength(300);
            e.HasIndex(a => a.SubjectId);
        });

        builder.Entity<OutboxMessage>(e =>
        {
            e.Property(m => m.Type).HasMaxLength(100);
            e.HasIndex(m => m.SentAtUtc);
        });
    }
}
