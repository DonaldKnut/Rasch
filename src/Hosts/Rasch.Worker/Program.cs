using Rasch.Infrastructure;
using Rasch.Infrastructure.Logging;
using Rasch.Infrastructure.Observability;
using Rasch.Infrastructure.Outbox;
using Rasch.Ledger;
using Rasch.Ledger.Persistence;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.AddRaschLogging();
builder.Services.AddRaschInfrastructure(builder.Configuration);
builder.Services.AddRaschObservability(builder.Configuration, builder.Environment.ApplicationName);
builder.Services.AddLedgerModule();
builder.Services.AddLedgerBackgroundJobs(builder.Configuration);
builder.Services.AddOutboxDispatcher<LedgerDbContext>();

await builder.Build().RunAsync();
