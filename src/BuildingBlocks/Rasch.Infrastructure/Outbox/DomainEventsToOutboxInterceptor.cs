using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Rasch.SharedKernel.Domain;

namespace Rasch.Infrastructure.Outbox;

/// <summary>
/// Converts domain events raised by tracked aggregates into outbox messages inside the same SaveChanges call,
/// so an event is persisted if and only if the state change that raised it is committed.
/// </summary>
public sealed class DomainEventsToOutboxInterceptor : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        WriteDomainEventsToOutbox(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        WriteDomainEventsToOutbox(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void WriteDomainEventsToOutbox(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        List<IHasDomainEvents> aggregates = context.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Select(entry => entry.Entity)
            .Where(entity => entity.DomainEvents.Count > 0)
            .ToList();

        foreach (IHasDomainEvents aggregate in aggregates)
        {
            foreach (IDomainEvent domainEvent in aggregate.DomainEvents)
            {
                Type eventType = domainEvent.GetType();
                context.Set<OutboxMessage>().Add(OutboxMessage.Create(
                    domainEvent.EventId,
                    eventType.FullName ?? eventType.Name,
                    JsonSerializer.Serialize(domainEvent, eventType, SerializerOptions),
                    domainEvent.OccurredAt));
            }

            aggregate.ClearDomainEvents();
        }
    }
}
