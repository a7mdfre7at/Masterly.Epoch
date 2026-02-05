using System.Text.Json;
using Epoch.Core;
using Npgsql;

namespace Epoch.PostgreSQL;

public sealed class PostgresRequestTraceStore(EpochOptions options) : IRequestTraceStore
{
    public async Task StoreAsync(RequestTrace trace, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        await using NpgsqlCommand cmd = new("""
            INSERT INTO request_traces
                (id, request_id, http_method, path, request_body, status_code,
                 response_body, duration_ms, user_id, headers, occurred_at)
            VALUES
                (@id, @requestId, @httpMethod, @path, @requestBody, @statusCode,
                 @responseBody, @durationMs, @userId, @headers::jsonb, @occurredAt)
            """, connection);

        cmd.Parameters.AddWithValue("id", trace.Id);
        cmd.Parameters.AddWithValue("requestId", trace.RequestId);
        cmd.Parameters.AddWithValue("httpMethod", trace.HttpMethod);
        cmd.Parameters.AddWithValue("path", trace.Path);
        cmd.Parameters.AddWithValue("requestBody", (object?)trace.RequestBody ?? DBNull.Value);
        cmd.Parameters.AddWithValue("statusCode", trace.StatusCode);
        cmd.Parameters.AddWithValue("responseBody", (object?)trace.ResponseBody ?? DBNull.Value);
        cmd.Parameters.AddWithValue("durationMs", (int)trace.Duration.TotalMilliseconds);
        cmd.Parameters.AddWithValue("userId", (object?)trace.UserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("headers", JsonSerializer.Serialize(trace.Headers));
        cmd.Parameters.AddWithValue("occurredAt", trace.OccurredAt);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<RequestTrace?> GetByRequestIdAsync(string requestId, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        await using NpgsqlCommand cmd = new("""
            SELECT id, request_id, http_method, path, request_body, status_code,
                   response_body, duration_ms, user_id, headers, occurred_at
            FROM request_traces
            WHERE request_id = @requestId
            """, connection);

        cmd.Parameters.AddWithValue("requestId", requestId);

        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        return ReadTrace(reader);
    }

    public async Task<IReadOnlyList<RequestTrace>> GetByTimeRangeAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
    {
        await using NpgsqlConnection connection = new(options.ConnectionString);
        await connection.OpenAsync(ct);

        await using NpgsqlCommand cmd = new("""
            SELECT id, request_id, http_method, path, request_body, status_code,
                   response_body, duration_ms, user_id, headers, occurred_at
            FROM request_traces
            WHERE occurred_at >= @from AND occurred_at <= @to
            ORDER BY occurred_at ASC
            """, connection);

        cmd.Parameters.AddWithValue("from", from);
        cmd.Parameters.AddWithValue("to", to);

        List<RequestTrace> traces = [];
        await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            traces.Add(ReadTrace(reader));
        }

        return traces;
    }

    private static RequestTrace ReadTrace(NpgsqlDataReader reader)
    {
        return new RequestTrace
        {
            Id = reader.GetGuid(0),
            RequestId = reader.GetString(1),
            HttpMethod = reader.GetString(2),
            Path = reader.GetString(3),
            RequestBody = reader.IsDBNull(4) ? null : reader.GetString(4),
            StatusCode = reader.GetInt32(5),
            ResponseBody = reader.IsDBNull(6) ? null : reader.GetString(6),
            Duration = TimeSpan.FromMilliseconds(reader.GetInt32(7)),
            UserId = reader.IsDBNull(8) ? null : reader.GetString(8),
            Headers = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(9)) ?? [],
            OccurredAt = reader.GetDateTime(10)
        };
    }
}
