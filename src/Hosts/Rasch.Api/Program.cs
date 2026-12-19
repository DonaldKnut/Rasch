using Rasch.Api;
using Rasch.Identity;
using Rasch.Identity.Persistence;
using Rasch.Infrastructure;
using Rasch.Infrastructure.Health;
using Rasch.Infrastructure.Logging;
using Rasch.Infrastructure.Observability;
using Rasch.Infrastructure.Persistence;
using Rasch.Infrastructure.Web;
using Rasch.Ledger;
using Rasch.Ledger.Persistence;
using Rasch.Merchants;
using Rasch.Merchants.Persistence;
using Rasch.Transactions;
using Rasch.Transactions.Persistence;
using Scalar.AspNetCore;
using Serilog;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.AddRaschLogging();
builder.Services.AddRaschInfrastructure(builder.Configuration);
builder.Services.AddRaschObservability(builder.Configuration, builder.Environment.ApplicationName);
builder.Services.AddRaschApi(builder.Configuration);
builder.Services.AddLedgerModule();
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddMerchantsModule();
builder.Services.AddTransactionsModule(builder.Configuration);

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
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapRaschHealthChecks();
app.MapIdentityEndpoints();
app.MapMerchantsEndpoints();
app.MapTransactionsEndpoints();

if (app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
{
    await app.Services.MigrateModuleDatabaseAsync<LedgerDbContext>();
    await app.Services.MigrateModuleDatabaseAsync<IdentityDbContext>();
    await app.Services.MigrateModuleDatabaseAsync<MerchantsDbContext>();
    await app.Services.MigrateModuleDatabaseAsync<TransactionsDbContext>();
}

await app.RunAsync();

public partial class Program;
