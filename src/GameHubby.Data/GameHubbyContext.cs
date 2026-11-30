using Microsoft.EntityFrameworkCore;

namespace GameHubby.Data;

public sealed class GameHubbyContext(DbContextOptions<GameHubbyContext> options) : DbContext(options)
{
    public DbSet<Profile> Profiles => Set<Profile>();
}

public sealed class Profile
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
}
