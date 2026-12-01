using GameHubby.Api;
using GameHubby.Data;
using GameHubby.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddDbContext<GameHubbyContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("gamehubby"), pg => pg.CommandTimeout(3)));
builder.Services.AddHealthChecks().AddCheck<SchemaHealthCheck>("database");
var issuer = builder.Configuration["Auth:Issuer"] is { } value ? new Uri(value) : null;
if (issuer is not null) builder.AddFederation(issuer);

var app = builder.Build();
if (issuer is not null)
{
    await app.RegisterNativeClientsAsync(issuer);
    app.UseAuthentication();
    app.MapSignIn();
}
app.MapDefaultEndpoints();
app.Run();
