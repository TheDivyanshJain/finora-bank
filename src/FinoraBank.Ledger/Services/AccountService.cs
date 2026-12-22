using System.Security.Cryptography;
using FinoraBank.Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Ledger.Services;

public enum DepositStatus { Completed, AccountNotFound, AccountNotActive, InvalidAmount }

public sealed record DepositResult(DepositStatus Status, LedgerEntry? Entry = null);

public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed class AccountService(AccountsDbContext db, TimeProvider clock)
{
    public const int MaxAccountsPerCustomer = 5;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<IReadOnlyList<Account>> ListAsync(string ownerId, CancellationToken ct) =>
        await db.Accounts.AsNoTracking()
            .Where(a => a.OwnerId == ownerId)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync(ct);

    public Task<Account?> FindAsync(string ownerId, Guid accountId, CancellationToken ct) =>
        db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == accountId && a.OwnerId == ownerId, ct);

    public async Task<Account?> OpenAsync(string ownerId, AccountType type, CancellationToken ct)
    {
        if (await db.Accounts.CountAsync(a => a.OwnerId == ownerId, ct) >= MaxAccountsPerCustomer)
        {
            return null;
        }

        string number;
        do
        {
            number = RandomNumberGenerator.GetInt32(1000, 10000).ToString() + RandomNumberGenerator.GetInt32(0, 100_000_000).ToString("D8");
        }
        while (await db.Accounts.AnyAsync(a => a.AccountNumber == number, ct));

        var account = new Account
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            AccountNumber = number,
            Type = type,
            Status = AccountStatus.Active,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        db.Accounts.Add(account);
        db.AuditEvents.Add(AuditEvent.Create(
            account.CreatedAtUtc, AuditActions.AccountOpened, true, ownerId, ownerId, account.Id, type.ToString()));
        await db.SaveChangesAsync(ct);
        return account;
    }

    public async Task<DepositResult> DepositAsync(
        string ownerId, Guid accountId, decimal amount, string? description, string reference, CancellationToken ct)
    {
        if (!Money.TryToPaise(amount, out var paise))
        {
            return new DepositResult(DepositStatus.InvalidAmount);
        }

        var account = await FindAsync(ownerId, accountId, ct);
        if (account is null)
        {
            return new DepositResult(DepositStatus.AccountNotFound);
        }

        var repeated = await db.LedgerEntries.AsNoTracking()
            .SingleOrDefaultAsync(e => e.AccountId == accountId && e.Reference == reference, ct);
        if (repeated is not null)
        {
            return new DepositResult(DepositStatus.Completed, repeated);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // One atomic UPDATE, so two deposits at the same moment can never overwrite each other.
        var updated = await db.Accounts
            .Where(a => a.Id == accountId && a.Status == AccountStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.BalancePaise, a => a.BalancePaise + paise), ct);
        if (updated == 0)
        {
            return new DepositResult(DepositStatus.AccountNotActive);
        }

        var balance = await db.Accounts.Where(a => a.Id == accountId).Select(a => a.BalancePaise).SingleAsync(ct);

        var entry = new LedgerEntry
        {
            AccountId = accountId,
            Type = EntryType.Credit,
            AmountPaise = paise,
            BalanceAfterPaise = balance,
            Description = string.IsNullOrWhiteSpace(description) ? "Cash deposit" : description.Trim(),
            Reference = reference,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        db.LedgerEntries.Add(entry);
        db.AuditEvents.Add(AuditEvent.Create(
            entry.CreatedAtUtc, AuditActions.AccountDeposit, true, ownerId, ownerId, accountId, $"{Money.FromPaise(paise):0.00}"));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new DepositResult(DepositStatus.Completed, entry);
    }

    public async Task<Page<LedgerEntry>?> GetStatementAsync(
        string ownerId, Guid accountId, int page, int pageSize, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct)
    {
        if (await FindAsync(ownerId, accountId, ct) is null)
        {
            return null;
        }

        page = Math.Max(page, 1);
        pageSize = pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var query = db.LedgerEntries.AsNoTracking().Where(e => e.AccountId == accountId);
        if (fromUtc is not null)
        {
            query = query.Where(e => e.CreatedAtUtc >= fromUtc);
        }

        if (toUtc is not null)
        {
            query = query.Where(e => e.CreatedAtUtc < toUtc);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new Page<LedgerEntry>(items, page, pageSize, total);
    }
}
