using GameHubby.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GameHubby.Migrations;

public sealed class DesignTimeContextFactory : IDesignTimeDbContextFactory<GameHubbyContext>
{
    public GameHubbyContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<GameHubbyContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__gamehubby"))
            .Options;
        return new GameHubbyContext(options);
    }
}
