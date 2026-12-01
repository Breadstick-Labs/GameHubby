using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GameHubby.Data;

public sealed class GameHubbyContext(DbContextOptions<GameHubbyContext> options) : DbContext(options)
{
    public DbSet<Profile> Profiles => Set<Profile>();
    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.UseOpenIddict();
        model.Entity<ExternalIdentity>().HasKey(i => new { i.Provider, i.Issuer, i.Subject });
    }

    public async Task<Profile> FindOrCreateProfileAsync(string provider, string issuer, string subject, CancellationToken ct)
    {
        var identities = ExternalIdentities.Where(i => i.Provider == provider && i.Issuer == issuer && i.Subject == subject);
        var existing = await identities.Select(i => i.Profile).SingleOrDefaultAsync(ct);
        if (existing is not null) return existing;

        var profile = new Profile { Id = Guid.NewGuid(), DisplayName = "Player" };
        ExternalIdentities.Add(new() { Provider = provider, Issuer = issuer, Subject = subject, Profile = profile });
        try
        {
            // The profile and its unique identity binding commit in one transaction.
            await SaveChangesAsync(ct);
            return profile;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_ExternalIdentities" })
        {
            ChangeTracker.Clear();
            return await identities.Select(i => i.Profile).SingleAsync(ct);
        }
    }
}

public sealed class ExternalIdentity
{
    public required string Provider { get; set; }
    public required string Issuer { get; set; }
    public required string Subject { get; set; }
    public Guid ProfileId { get; set; }
    public required Profile Profile { get; set; }
}

public sealed class Profile
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
}
