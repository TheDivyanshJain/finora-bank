using FinoraBank.Common.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FinoraBank.Auth.Api.Data;

public class AppUser : IdentityUser
{
    public string FullName { get; set; } = "";
}

public class RefreshToken
{
    public long Id { get; set; }
    public string UserId { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

/// <summary>One security-relevant event. Rows are only ever inserted, never changed or deleted.</summary>
public class AuditEvent
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string Action { get; set; } = "";
    public string Outcome { get; set; } = "";
    public string? ActorId { get; set; }
    public string? SubjectId { get; set; }
    public string? Detail { get; set; }
    public string? IpAddress { get; set; }
}

public class AuthDbContext(DbContextOptions<AuthDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>().Property(u => u.FullName).HasMaxLength(100);

        builder.Entity<RefreshToken>(e =>
        {
            e.Property(t => t.UserId).HasMaxLength(450);
            e.Property(t => t.TokenHash).HasMaxLength(64);
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AuditEvent>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(60);
            e.Property(a => a.Outcome).HasMaxLength(10);
            e.Property(a => a.ActorId).HasMaxLength(450);
            e.Property(a => a.SubjectId).HasMaxLength(450);
            e.Property(a => a.Detail).HasMaxLength(300);
            e.Property(a => a.IpAddress).HasMaxLength(45);
            e.HasIndex(a => a.SubjectId);
        });

        builder.Entity<IdentityRole>().HasData(
            Role("7b0c5a4e-1f0d-4c57-9a55-0c8f3c1f0001", BankRoles.Customer),
            Role("7b0c5a4e-1f0d-4c57-9a55-0c8f3c1f0002", BankRoles.Teller),
            Role("7b0c5a4e-1f0d-4c57-9a55-0c8f3c1f0003", BankRoles.Admin));
    }

    private static IdentityRole Role(string id, string name) => new()
    {
        Id = id,
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id
    };
}
