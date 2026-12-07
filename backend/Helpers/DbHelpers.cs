using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MerchantCommerceApi.Helpers;

public static class DbHelpers
{
    public static List<Dictionary<string, object?>> ReadAll(SqliteCommand cmd)
    {
        var list = new List<Dictionary<string, object?>>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadRow(reader));
        }
        return list;
    }

    public static Dictionary<string, object?>? ReadOne(SqliteCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadRow(reader) : null;
    }

    public static Dictionary<string, object?> ReadRow(SqliteDataReader reader)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < reader.FieldCount; i++)
        {
            var name = reader.GetName(i);
            if (reader.IsDBNull(i))
            {
                row[name] = null;
            }
            else
            {
                var val = reader.GetValue(i);
                if (name.StartsWith("is_") || name.StartsWith("allow_") || name.StartsWith("require_") || name.StartsWith("auto_"))
                {
                    row[name] = Convert.ToInt64(val) == 1;
                }
                else
                {
                    row[name] = val;
                }
            }
        }
        return row;
    }

    public static void AddAuditLog(
        SqliteConnection conn,
        long merchantId,
        string actorType,
        string? actorId,
        string action,
        string entityType,
        long? entityId,
        string status,
        string? reason,
        object? metadata = null,
        SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO audit_logs (merchant_id, actor_type, actor_id, action, entity_type, entity_id, status, reason, metadata_json, created_at)
            VALUES (@mid, @atype, @aid, @act, @etype, @eid, @status, @reason, @meta, @now);
            """;
        cmd.Parameters.AddWithValue("@mid", merchantId);
        cmd.Parameters.AddWithValue("@atype", actorType);
        cmd.Parameters.AddWithValue("@aid", (object?)actorId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@act", action);
        cmd.Parameters.AddWithValue("@etype", entityType);
        cmd.Parameters.AddWithValue("@eid", (object?)entityId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@reason", (object?)reason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@meta", metadata is null ? DBNull.Value : JsonSerializer.Serialize(metadata));
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public static string GetString(JsonElement el, string prop, string fallback = "") =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? fallback) : fallback;

    public static long GetLong(JsonElement el, string prop, long fallback = 0) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : fallback;

    public static double GetDouble(JsonElement el, string prop, double fallback = 0) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    public static bool GetBool(JsonElement el, string prop, bool fallback = false) =>
        el.TryGetProperty(prop, out var v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : fallback;
}
