using System.Text.Json;
using Epoch.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epoch.EntityFramework;

/// <summary>
/// Intercepts SaveChanges to capture before/after state for all tracked entities.
/// </summary>
public sealed class EpochSaveChangesInterceptor(
    IStateChangeStore store,
    IEpochContext epochContext) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken ct = default)
    {
        if (eventData.Context is null) return result;

        List<StateChangeEvent> events = [];

        foreach (EntityEntry entry in eventData.Context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            string entityType = entry.Entity.GetType().Name;
            string entityId = entry.Properties
                .FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString() ?? "";

            string? previousState = entry.State != EntityState.Added
                ? JsonSerializer.Serialize(entry.OriginalValues.Properties
                    .ToDictionary(p => p.Name, p => entry.OriginalValues[p]))
                : null;

            string currentState = entry.State != EntityState.Deleted
                ? JsonSerializer.Serialize(entry.CurrentValues.Properties
                    .ToDictionary(p => p.Name, p => entry.CurrentValues[p]))
                : "{}";

            List<string> changed = entry.State == EntityState.Modified
                ? entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).ToList()
                : [];

            events.Add(new StateChangeEvent
            {
                Id = Guid.NewGuid(),
                EntityType = entityType,
                EntityId = entityId,
                ChangeType = entry.State switch
                {
                    EntityState.Added => ChangeType.Created,
                    EntityState.Modified => ChangeType.Updated,
                    EntityState.Deleted => ChangeType.Deleted,
                    _ => ChangeType.Updated
                },
                PreviousState = previousState,
                CurrentState = currentState,
                ChangedProperties = JsonSerializer.Serialize(changed),
                OccurredAt = DateTime.UtcNow,
                CorrelationId = epochContext.CorrelationId,
                CausationId = epochContext.CausationId,
                UserId = epochContext.UserId,
                RequestId = epochContext.RequestId
            });
        }

        if (events.Count > 0)
            await store.StoreAsync(events, ct);

        return result;
    }
}
