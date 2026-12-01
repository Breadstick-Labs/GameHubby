using System.Diagnostics;
using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace GameHubby.Tests;

public sealed class StackTests(ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string volume = $"gamehubby-test-{Guid.NewGuid():N}";
    private readonly string password = Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource deadline = new(TimeSpan.FromMinutes(4));
    private CancellationToken Token => deadline.Token;

    [Fact]
    public async Task Clean_start_and_restart_preserve_profile_and_migration_history()
    {
        var id = Guid.NewGuid();
        const string historyQuery = """SELECT string_agg("MigrationId" || '/' || "ProductVersion", ',' ORDER BY "MigrationId") FROM "__EFMigrationsHistory" """;
        string history;
        await using (var first = await StartAsync())
        {
            await AssertMigrator(first, 0, "Migration complete.");
            await AssertStatus(first, "/health", HttpStatusCode.OK);
            var connection = await Connection(first);
            await Sql(connection, $"""INSERT INTO "Profiles" ("Id", "DisplayName") VALUES ('{id}', 'Restart proof')""");
            history = await Sql(connection, historyQuery);
            Assert.Contains("InitialProfiles", history);
            output.WriteLine($"Initial profile {id}, history {history}");
        }

        await using var second = await StartAsync();
        await AssertMigrator(second, 0, "No pending migrations.");
        await AssertStatus(second, "/health", HttpStatusCode.OK);
        var restarted = await Connection(second);
        Assert.Equal("Restart proof", await Sql(restarted, $"""SELECT "DisplayName" FROM "Profiles" WHERE "Id" = '{id}'"""));
        Assert.Equal(history, await Sql(restarted, historyQuery));
        output.WriteLine($"Restart preserved profile {id}, history {history}");
    }

    [Fact]
    public async Task Database_unavailable_then_recovered()
    {
        await using var app = await StartAsync();
        await AssertMigrator(app, 0, "Migration complete.");
        await AssertStatus(app, "/health", HttpStatusCode.OK);
        var admin = new NpgsqlConnectionStringBuilder(await Connection(app)) { Database = "postgres" }.ConnectionString;
        await Sql(admin, "ALTER DATABASE gamehubby ALLOW_CONNECTIONS false");
        await Sql(admin, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'gamehubby'");
        await AssertStatus(app, "/health", HttpStatusCode.ServiceUnavailable);
        await AssertStatus(app, "/alive", HttpStatusCode.OK);
        await AssertLog(app, "api", "Cannot connect to PostgreSQL.");
        await Sql(admin, "ALTER DATABASE gamehubby ALLOW_CONNECTIONS true");
        await AssertStatus(app, "/health", HttpStatusCode.OK);
    }

    [Fact]
    public async Task Conflicting_schema_keeps_api_unready()
    {
        await using (var prepare = await StartAsync())
        {
            await AssertMigrator(prepare, 0, "Migration complete.");
            // Leave Profiles in place while making its creation migration pending again.
            await Sql(await Connection(prepare), """DROP TABLE "__EFMigrationsHistory" """);
        }

        await using var app = await StartAsync();
        await AssertMigrator(app, 1, "PostgreSQL 42P07");
        await AssertStatus(app, "/alive", HttpStatusCode.OK);
        await AssertStatus(app, "/health", HttpStatusCode.ServiceUnavailable);
        await AssertLog(app, "api", "Pending migrations:");
    }

    private async Task<DistributedApplication> StartAsync()
    {
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<global::Program>(
            [$"--PostgresVolume={volume}", $"--Parameters:postgres-password={password}"], Token);
        var app = await builder.BuildAsync(Token);
        try
        {
            await app.StartAsync(Token);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private async Task<string> Connection(DistributedApplication app) =>
        await app.GetConnectionStringAsync("gamehubby", Token) ?? throw new InvalidOperationException("Missing database endpoint.");

    private async Task<string> Sql(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync(Token)) ?? "";
    }

    private async Task AssertStatus(DistributedApplication app, string path, HttpStatusCode expected)
    {
        using var client = app.CreateHttpClient("api", "http");
        while (true)
        {
            try
            {
                using var response = await client.GetAsync(path, Token);
                if (response.StatusCode == expected)
                {
                    output.WriteLine($"GET {path} = {(int)expected}");
                    return;
                }
            }
            catch (HttpRequestException) when (!Token.IsCancellationRequested)
            {
                // The project process may still be binding its endpoint.
            }
            await Task.Delay(250, Token);
        }
    }

    private async Task AssertMigrator(DistributedApplication app, int expected, string message)
    {
        int? exitCode = null;
        await app.ResourceNotifications.WaitForResourceAsync("migrations", update =>
        {
            exitCode = update.Snapshot.ExitCode;
            return exitCode.HasValue;
        }, Token);
        Assert.Equal(expected, exitCode);
        output.WriteLine($"Migrator exit {exitCode}");
        await AssertLog(app, "migrations", message);
    }

    private async Task AssertLog(DistributedApplication app, string resource, string expected)
    {
        string? instance = null;
        await app.ResourceNotifications.WaitForResourceAsync(resource, update =>
        {
            instance = update.ResourceId;
            return instance != resource;
        }, Token);
        var logs = app.Services.GetRequiredService<ResourceLoggerService>();
        await foreach (var batch in logs.WatchAsync(instance!).WithCancellation(Token))
        {
            if (batch.Any(line => line.Content.Contains(expected, StringComparison.Ordinal)))
            {
                output.WriteLine($"{resource} logged '{expected}'");
                return;
            }
        }
        Assert.Fail($"No '{expected}' diagnostic for {resource}.");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        deadline.Dispose();
        // Each test owns exactly one randomly named volume.
        using var process = Process.Start(new ProcessStartInfo("docker")
        {
            ArgumentList = { "volume", "rm", volume },
            UseShellExecute = false
        })!;
        await process.WaitForExitAsync();
    }
}
