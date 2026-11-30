using GameHubby.Data;
using GameHubby.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddDbContext<GameHubbyContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("gamehubby"), pg => pg.CommandTimeout(3)));
builder.Services.AddHealthChecks().AddCheck<SchemaHealthCheck>("database");

var app = builder.Build();
app.MapDefaultEndpoints();
app.Run();
