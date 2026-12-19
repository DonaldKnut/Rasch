using Rasch.Identity.Persistence;
using Rasch.Infrastructure;
using Rasch.Infrastructure.Logging;
using Rasch.Infrastructure.Observability;
using Rasch.Infrastructure.Outbox;
using Rasch.Infrastructure.Persistence;
using Rasch.Ledger;
using Rasch.Ledger.Persistence;
using Rasch.Merchants.Persistence;
using Rasch.Transactions;
using Rasch.Transactions.Persistence;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.AddRaschLogging();
builder.Services.AddRaschInfrastructure(builder.Configuration);
builder.Services.AddRaschObservability(builder.Configuration, builder.Environment.ApplicationName);
builder.Services.AddLedgerModule();
builder.Services.AddLedgerBackgroundJobs(builder.Configuration);
builder.Services.AddOutboxDispatcher<LedgerDbContext>();

// The worker only relays these modules' outbox events; it hosts none of their request handling.
builder.Services.AddModuleDbContext<IdentityDbContext>(IdentityDbContext.SchemaName);
builder.Services.AddOutboxDispatcher<IdentityDbContext>();
builder.Services.AddModuleDbContext<MerchantsDbContext>(MerchantsDbContext.SchemaName);
builder.Services.AddOutboxDispatcher<MerchantsDbContext>();

builder.Services.AddTransactionProcessing(builder.Configuration);
builder.Services.AddOutboxDispatcher<TransactionsDbContext>();

await builder.Build().RunAsync();
