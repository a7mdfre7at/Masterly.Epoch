using System.Text.Json;
using Epoch.Core;
using Npgsql;

namespace Epoch.PostgreSQL;

public sealed class PostgresStateChangeStore(EpochOptions options) : IStateChangeStore
{
    public async Task StoreAsync(IReadOnlyList<StateChangeEvent> events, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        foreach (StateChangeEvent evt in events)
        {
            await using NpgsqlCommand cmd = new("""
                INSERT INTO state_change_events
                    (id, entity_type, entity_id, change_type, previous_state, current_state,
                     changed_properties, occurred_at, correlation_id, causation_id, user_id, request_id)
                VALUES
                    (@id, @entityType, @entityId, @changeType, @previousState::jsonb, @currentState::jsonb,
                     @changedProperties::jsonb, @occurredAt, @correlationId, @causationId, @userId, @requestId)
                """, connection);

            cmd.Parameters.AddWithValue("id", evt.Id);
            cmd.Parameters.AddWithValue("entityType", evt.EntityType);
            cmd.Parameters.AddWithValue("entityId", evt.EntityId);
            cmd.Parameters.AddWithValue("changeType", evt.ChangeType.ToString());
            cmd.Parameters.AddWithValue("previousState", (object?)evt.PreviousState ?? DBNull.Value);
            cmd.Parameters.AddWithValue("currentState", evt.CurrentState);
            cmd.Parameters.AddWithValue("changedProperties", evt.ChangedProperties);
            cmd.Parameters.AddWithValue("occurredAt", evt.OccurredAt);
            cmd.Parameters.AddWithValue("correlationId", (object?)evt.CorrelationId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("causationId", (object?)evt.CausationId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("userId", (object?)evt.UserId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("requestId", (object?)evt.RequestId ?? DBNull.Value);

            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    public async Task<IReadOnlyList<StateChangeEvent>> GetByEntityAsync(
        string entityType, string entityId, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        await using NpgsqlCommand cmd = new("""
            SELECT id, entity_type, entity_id, change_type, previous_state, current_state,
                   changed_properties, occurred_at, correlation_id, causation_id, user_id, request_id
            FROM state_change_events
            WHERE entity_type = @entityType AND entity_id = @entityId
            ORDER BY occurred_at DESC
            """, connection);

        cmd.Parameters.AddWithValue("entityType", entityType);
        cmd.Parameters.AddWithValue("entityId", entityId);

        return await ReadEventsAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<StateChangeEvent>> GetByCorrelationAsync(
        string correlationId, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        await using NpgsqlCommand cmd = new("""
            SELECT id, entity_type, entity_id, change_type, previous_state, current_state,
                   changed_properties, occurred_at, correlation_id, causation_id, user_id, request_id
            FROM state_change_events
            WHERE correlation_id = @correlationId
            ORDER BY occurred_at ASC
            """, connection);

        cmd.Parameters.AddWithValue("correlationId", correlationId);

        return await ReadEventsAsync(cmd, ct);
    }

    private static async Task<IReadOnlyList<StateChangeEvent>> ReadEventsAsync(
        NpgsqlCommand cmd, CancellationToken ct)
    {
        List<StateChangeEvent> events = [];

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            events.Add(new StateChangeEvent
            {
                Id = reader.GetGuid(0),
                EntityType = reader.GetString(1),
                EntityId = reader.GetString(2),
                ChangeType = Enum.Parse<ChangeType>(reader.GetString(3)),
                PreviousState = reader.IsDBNull(4) ? null : reader.GetString(4),
                CurrentState = reader.GetString(5),
                ChangedProperties = reader.GetString(6),
                OccurredAt = reader.GetDateTime(7),
                CorrelationId = reader.IsDBNull(8) ? null : reader.GetString(8),
                CausationId = reader.IsDBNull(9) ? null : reader.GetString(9),
                UserId = reader.IsDBNull(10) ? null : reader.GetString(10),
                RequestId = reader.IsDBNull(11) ? null : reader.GetString(11)
            });
        }

        return events;
    }
}
