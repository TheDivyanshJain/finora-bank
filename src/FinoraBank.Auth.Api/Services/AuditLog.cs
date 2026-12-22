using FinoraBank.Auth.Api.Data;
using FinoraBank.Common.Security;

namespace FinoraBank.Auth.Api.Services;

public static class AuditActions
{
    public const string Registered = "auth.registered";
    public const string Login = "auth.login";
    public const string LoginMfa = "auth.login.mfa";
    public const string Logout = "auth.logout";
    public const string RefreshReuse = "auth.refresh.reuse";
    public const string MfaEnabled = "auth.mfa.enabled";
    public const string MfaDisabled = "auth.mfa.disabled";
    public const string UserUnlocked = "admin.user.unlocked";
}

public sealed class AuditLog(AuthDbContext db, TimeProvider clock, IHttpContextAccessor http)
{
    public const string Success = "Success";
    public const string Failure = "Failure";

    /// <param name="subjectId">The user the event is about. The actor defaults to the signed-in caller, else the subject.</param>
    public async Task RecordAsync(string action, bool succeeded, string? subjectId, string? detail = null)
    {
        var context = http.HttpContext;
        db.AuditEvents.Add(new AuditEvent
        {
            OccurredAtUtc = clock.GetUtcNow().UtcDateTime,
            Action = action,
            Outcome = succeeded ? Success : Failure,
            ActorId = context?.User.GetUserId() ?? subjectId,
            SubjectId = subjectId,
            Detail = detail is { Length: > 300 } ? detail[..300] : detail,
            IpAddress = context?.Connection.RemoteIpAddress?.ToString()
        });
        await db.SaveChangesAsync();
    }
}
