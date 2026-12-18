using Rasch.Api;
using Rasch.Infrastructure;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Logging;
using Rasch.Infrastructure.Observability;
using Rasch.Infrastructure.Persistence;
using Rasch.Infrastructure.Web;
using Rasch.Ledger;
using Rasch.Ledger.Persistence;
using Scalar.AspNetCore;
using Serilog;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.AddRaschLogging();
builder.Services.AddRaschInfrastructure(builder.Configuration);
builder.Services.AddRaschObservability(builder.Configuration, builder.Environment.ApplicationName);
builder.Services.AddRaschApi(builder.Configuration);
builder.Services.AddLedgerModule();

WebApplication app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<SecurityHeadersMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseSerilogRequestLogging();
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapRaschHealthChecks();

if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    await app.Services.MigrateModuleDatabaseAsync<LedgerDbContext>();
}

await app.RunAsync();

public partial class Program;
