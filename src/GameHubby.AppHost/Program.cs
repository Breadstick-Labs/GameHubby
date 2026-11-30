var builder = DistributedApplication.CreateBuilder(args);
var password = builder.AddParameter("postgres-password", secret: true);
var database = builder.AddPostgres("postgres", password: password)
    .WithDataVolume(builder.Configuration["PostgresVolume"] ?? "gamehubby-dev-postgres")
    .AddDatabase("gamehubby");

builder.AddDotnetProject("migrations", "../GameHubby.Migrations/GameHubby.Migrations.csproj")
    .WithReference(database)
    .WaitFor(database);

builder.AddDotnetProject("api", "../GameHubby.Api/GameHubby.Api.csproj")
    .WithReference(database)
    .WithHttpHealthCheck("/health");

builder.Build().Run();

public partial class Program;
