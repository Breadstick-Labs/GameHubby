using GameHubby.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

var builder = Host.CreateApplicationBuilder(args);
var connection = builder.Configuration.GetConnectionString("gamehubby")
    ?? throw new InvalidOperationException("ConnectionStrings:gamehubby is required.");
var options = new DbContextOptionsBuilder<GameHubbyContext>().UseNpgsql(connection).Options;
await using var database = new GameHubbyContext(options);
try
{
    var pending = (await database.Database.GetPendingMigrationsAsync()).ToArray();
    Console.WriteLine(pending.Length == 0 ? "No pending migrations." : $"Pending: {string.Join(", ", pending)}");
    await database.Database.MigrateAsync();
    Console.WriteLine("Migration complete.");
    return 0;
}
catch (Exception error)
{
    var reason = error.GetBaseException() is PostgresException pg
        ? $"PostgreSQL {pg.SqlState}: {pg.MessageText}" : error.GetType().Name;
    Console.Error.WriteLine($"Migration failed ({reason}). Check database availability, permissions and schema.");
    return 1;
}
