using FinoraBank.Auth.Api.Data;
using FinoraBank.Auth.Api.Services;
using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Auth.Api.Controllers;

public sealed record AdminUser(
    string UserId, string Email, string FullName, bool MfaEnabled, bool LockedOut, IList<string>? Roles = null);

public sealed record AuditEntry(
    long Id, DateTime OccurredAtUtc, string Action, string Outcome, string? ActorId, string? SubjectId,
    string? Detail, string? IpAddress);

public sealed record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Back-office endpoints for the admin portal. Customers get 403 here.</summary>
[ApiController]
[Authorize(Roles = BankRoles.BackOffice)]
[Route("api/v1/admin")]
public class AdminController(UserManager<AppUser> users, AuthDbContext db, AuditLog audit, TimeProvider clock)
    : ControllerBase
{
    private const int MaxPageSize = 100;

    [HttpGet("users")]
    public async Task<Paged<AdminUser>> Users(string? search, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        (page, pageSize) = Clamp(page, pageSize);

        var query = users.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            query = query.Where(u => u.NormalizedEmail!.Contains(term) || u.FullName.ToUpper().Contains(term));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(u => u.NormalizedEmail).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        return new Paged<AdminUser>(rows.Select(u => ToAdminUser(u)).ToList(), page, pageSize, total);
    }

    [HttpGet("users/{id}")]
    public async Task<ActionResult<AdminUser>> GetUser(string id)
    {
        var user = await users.FindByIdAsync(id);
        return user is null ? NotFound() : ToAdminUser(user, await users.GetRolesAsync(user));
    }

    [HttpPost("users/{id}/unlock")]
    [Authorize(Roles = BankRoles.Admin)]
    public async Task<IActionResult> Unlock(string id)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await audit.RecordAsync(AuditActions.UserUnlocked, true, user.Id);
        return NoContent();
    }

    [HttpGet("audit")]
    public async Task<Paged<AuditEntry>> Audit(string? subjectId, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        (page, pageSize) = Clamp(page, pageSize);

        var query = db.AuditEvents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(subjectId))
        {
            query = query.Where(a => a.SubjectId == subjectId);
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new AuditEntry(
                a.Id, a.OccurredAtUtc, a.Action, a.Outcome, a.ActorId, a.SubjectId, a.Detail, a.IpAddress))
            .ToListAsync(ct);

        return new Paged<AuditEntry>(rows, page, pageSize, total);
    }

    private AdminUser ToAdminUser(AppUser user, IList<string>? roles = null) => new(
        user.Id, user.Email ?? "", user.FullName, user.TwoFactorEnabled,
        user.LockoutEnd is { } end && end > clock.GetUtcNow(), roles);

    private static (int Page, int PageSize) Clamp(int page, int pageSize) =>
        (Math.Max(page, 1), pageSize <= 0 ? 20 : Math.Min(pageSize, MaxPageSize));
}
