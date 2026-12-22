using System.ComponentModel.DataAnnotations;
using FinoraBank.Common.Security;
using FinoraBank.Ledger.Data;
using FinoraBank.Ledger.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Accounts.Api.Controllers;

public sealed record AdminAccount(
    Guid Id, string OwnerId, string AccountNumber, AccountType Type, AccountStatus Status, decimal Balance,
    DateTime CreatedAtUtc);

public sealed record AccountStatusRequest([Required] AccountStatus? Status, [Required, StringLength(200)] string Reason);

public sealed record AccountAuditEntry(
    long Id, DateTime OccurredAtUtc, string Action, string Outcome, string? ActorId, string? SubjectId,
    string? ResourceId, string? Detail);

/// <summary>Back-office endpoints for the admin portal. Customers get 403 here.</summary>
[ApiController]
[Authorize(Roles = BankRoles.BackOffice)]
[Route("api/v1/admin")]
public class AdminAccountsController(AccountsDbContext db, TimeProvider clock) : ControllerBase
{
    private const int MaxRows = 100;

    [HttpGet("accounts")]
    public async Task<IReadOnlyList<AdminAccount>> List([Required] string ownerId, CancellationToken ct) =>
        (await db.Accounts.AsNoTracking()
            .Where(a => a.OwnerId == ownerId)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync(ct))
        .Select(ToView)
        .ToList();

    /// <summary>Freeze or unfreeze an account. Admins only, and a reason is always recorded.</summary>
    [HttpPost("accounts/{id:guid}/status")]
    [Authorize(Roles = BankRoles.Admin)]
    public async Task<ActionResult<AdminAccount>> SetStatus(Guid id, AccountStatusRequest request, CancellationToken ct)
    {
        var account = await db.Accounts.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
        {
            return NotFound();
        }

        var status = request.Status!.Value;
        if (account.Status == AccountStatus.Closed || status == AccountStatus.Closed)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Closed accounts cannot be changed here");
        }

        if (account.Status != status)
        {
            db.AuditEvents.Add(AuditEvent.Create(
                clock.GetUtcNow().UtcDateTime, AuditActions.AccountStatusChanged, true, User.GetUserId(), account.OwnerId,
                account.Id, $"{account.Status} -> {status}: {request.Reason.Trim()}"));
            account.Status = status;
            await db.SaveChangesAsync(ct);
        }

        return ToView(account);
    }

    [HttpGet("accounts-audit")]
    public async Task<IReadOnlyList<AccountAuditEntry>> Audit(string? subjectId, CancellationToken ct)
    {
        var query = db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(subjectId))
        {
            query = query.Where(a => a.SubjectId == subjectId);
        }

        return await query.OrderByDescending(a => a.Id).Take(MaxRows)
            .Select(a => new AccountAuditEntry(
                a.Id, a.OccurredAtUtc, a.Action, a.Outcome, a.ActorId, a.SubjectId, a.ResourceId, a.Detail))
            .ToListAsync(ct);
    }

    private static AdminAccount ToView(Account a) => new(
        a.Id, a.OwnerId, a.AccountNumber, a.Type, a.Status, Money.FromPaise(a.BalancePaise), a.CreatedAtUtc);
}
