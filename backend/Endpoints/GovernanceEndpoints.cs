using System.Text.Json;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Helpers;

namespace MerchantCommerceApi.Endpoints;

public static class GovernanceEndpoints
{
    public static void MapGovernanceEndpoints(this RouteGroupBuilder v1)
    {
        // Approvals
        v1.MapGet("/approvals", (long? merchant_id, string? status, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("status = @st"); cmd.Parameters.AddWithValue("@st", status); }
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"SELECT * FROM approvals {whereSql} ORDER BY id DESC;";
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });

        v1.MapGet("/approvals/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM approvals WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Approval not found" }) : Results.Ok(row);
        });

        v1.MapPost("/approvals/{id:long}/approve", (long id, JsonElement? body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var reviewer = body.HasValue ? DbHelpers.GetString(body.Value, "reviewed_by", "Merchant Admin") : "Merchant Admin";

            using var getCmd = conn.CreateCommand();
            getCmd.Transaction = tx;
            getCmd.CommandText = "SELECT * FROM approvals WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            var approval = DbHelpers.ReadOne(getCmd);
            if (approval is null) return Results.NotFound(new { detail = "Approval not found" });

            var mid = Convert.ToInt64(approval["merchant_id"]);
            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = "UPDATE approvals SET status = 'APPROVED', reviewed_at = @now, reviewed_by = @rev WHERE id = @id;";
            updCmd.Parameters.AddWithValue("@now", now);
            updCmd.Parameters.AddWithValue("@rev", reviewer);
            updCmd.Parameters.AddWithValue("@id", id);
            updCmd.ExecuteNonQuery();

            // Activate linked campaign if present
            if (approval["action_id"] is not null)
            {
                using var cCmd = conn.CreateCommand();
                cCmd.Transaction = tx;
                cCmd.CommandText = "UPDATE campaigns SET status = 'ACTIVE', updated_at = @now WHERE id = @cid;";
                cCmd.Parameters.AddWithValue("@now", now);
                cCmd.Parameters.AddWithValue("@cid", Convert.ToInt64(approval["action_id"]));
                cCmd.ExecuteNonQuery();
            }

            DbHelpers.AddAuditLog(conn, mid, "MERCHANT", reviewer, "APPROVAL_APPROVED", "APPROVAL", id, "APPROVED",
                Convert.ToString(approval["reason"]), null, tx);
            tx.Commit();
            return Results.Ok(new { id, status = "APPROVED", reviewed_by = reviewer, reviewed_at = now });
        });

        v1.MapPost("/approvals/{id:long}/reject", (long id, JsonElement? body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var reviewer = body.HasValue ? DbHelpers.GetString(body.Value, "reviewed_by", "Merchant Admin") : "Merchant Admin";
            var reason = body.HasValue ? DbHelpers.GetString(body.Value, "reason", "Rejected by merchant") : "Rejected by merchant";

            using var getCmd = conn.CreateCommand();
            getCmd.Transaction = tx;
            getCmd.CommandText = "SELECT merchant_id FROM approvals WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            var midObj = getCmd.ExecuteScalar();
            if (midObj is null) return Results.NotFound(new { detail = "Approval not found" });

            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = "UPDATE approvals SET status = 'REJECTED', reviewed_at = @now, reviewed_by = @rev, reason = @reason WHERE id = @id;";
            updCmd.Parameters.AddWithValue("@now", now);
            updCmd.Parameters.AddWithValue("@rev", reviewer);
            updCmd.Parameters.AddWithValue("@reason", reason);
            updCmd.Parameters.AddWithValue("@id", id);
            updCmd.ExecuteNonQuery();

            DbHelpers.AddAuditLog(conn, Convert.ToInt64(midObj), "MERCHANT", reviewer, "APPROVAL_REJECTED", "APPROVAL", id, "REJECTED", reason, null, tx);
            tx.Commit();
            return Results.Ok(new { id, status = "REJECTED", reviewed_by = reviewer, reason });
        });

        v1.MapPost("/approvals/{id:long}/simulate-failure", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE approvals SET status = 'FAILED', reviewed_at = @now WHERE id = @id;";
            cmd.Parameters.AddWithValue("@now", now);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
            return Results.Ok(new { id, status = "FAILED" });
        });

        // Campaigns
        v1.MapGet("/campaigns", (long? merchant_id, string? status, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("status = @st"); cmd.Parameters.AddWithValue("@st", status); }
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"SELECT * FROM campaigns {whereSql} ORDER BY id DESC;";
            var campaigns = DbHelpers.ReadAll(cmd);

            if (campaigns.Count > 0)
            {
                using var cpCmd = conn.CreateCommand();
                cpCmd.CommandText = """
                    SELECT cp.*, p.name AS product_name
                    FROM campaign_products cp
                    LEFT JOIN products p ON p.id = cp.product_id;
                    """;
                var allCp = DbHelpers.ReadAll(cpCmd);
                var byCamp = allCp.GroupBy(r => Convert.ToInt64(r["campaign_id"])).ToDictionary(g => g.Key, g => g.ToList());
                foreach (var c in campaigns)
                {
                    var cid = Convert.ToInt64(c["id"]);
                    c["products"] = byCamp.TryGetValue(cid, out var list) ? list : new List<Dictionary<string, object?>>();
                }
            }

            return Results.Ok(campaigns);
        });

        v1.MapGet("/campaigns/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM campaigns WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Campaign not found" }) : Results.Ok(row);
        });

        v1.MapPost("/campaigns/{id:long}/pause", (long id, SqliteDb db) => UpdateCampaignStatus(id, "PAUSED", db));
        v1.MapPost("/campaigns/{id:long}/activate", (long id, SqliteDb db) => UpdateCampaignStatus(id, "ACTIVE", db));

        // Growth Actions & Policies
        v1.MapPost("/growth/actions/propose", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var actionType = DbHelpers.GetString(body, "action_type", "CREATE_BUNDLE");
            var title = DbHelpers.GetString(body, "title", "AI Growth Proposal");
            var desc = DbHelpers.GetString(body, "description", "AI-recommended campaign");
            var discountPct = DbHelpers.GetDouble(body, "discount_value", 10);
            var durationDays = body.TryGetProperty("campaign_duration_days", out var cdEl) && cdEl.TryGetInt64(out var cdVal)
                ? cdVal
                : DbHelpers.GetLong(body, "duration_days", 7);

            var targetIds = new List<long>();
            if (body.TryGetProperty("target_product_ids", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in idsEl.EnumerateArray())
                {
                    if (item.TryGetInt64(out var pid)) targetIds.Add(pid);
                }
            }
            var targetNames = new List<string>();
            foreach (var pid in targetIds)
            {
                using var pNameCmd = conn.CreateCommand();
                pNameCmd.Transaction = tx;
                pNameCmd.CommandText = "SELECT name FROM products WHERE id = @pid LIMIT 1;";
                pNameCmd.Parameters.AddWithValue("@pid", pid);
                var pName = pNameCmd.ExecuteScalar();
                if (pName is not null) targetNames.Add(Convert.ToString(pName) ?? $"Product #{pid}");
            }

            // Check policy
            using var polCmd = conn.CreateCommand();
            polCmd.Transaction = tx;
            polCmd.CommandText = "SELECT max_discount_percentage FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            polCmd.Parameters.AddWithValue("@mid", mid);
            var maxPctObj = polCmd.ExecuteScalar();
            var maxPct = maxPctObj is null ? 20.0 : Convert.ToDouble(maxPctObj);
            if (discountPct > maxPct)
            {
                return Results.BadRequest(new { detail = $"Discount {discountPct}% exceeds merchant AI safety cap of {maxPct}%." });
            }

            using var cCmd = conn.CreateCommand();
            cCmd.Transaction = tx;
            cCmd.CommandText = """
                INSERT INTO campaigns (merchant_id, name, description, campaign_type, status, start_date, end_date, created_by, created_at, updated_at)
                VALUES (@mid, @name, @desc, @ctype, 'PENDING_APPROVAL', @start, @end, 'AI_AGENT', @now, @now);
                SELECT last_insert_rowid();
                """;
            cCmd.Parameters.AddWithValue("@mid", mid);
            cCmd.Parameters.AddWithValue("@name", title);
            cCmd.Parameters.AddWithValue("@desc", desc);
            cCmd.Parameters.AddWithValue("@ctype", actionType);
            cCmd.Parameters.AddWithValue("@start", now);
            cCmd.Parameters.AddWithValue("@end", DateTime.UtcNow.AddDays(durationDays).ToString("O"));
            cCmd.Parameters.AddWithValue("@now", now);
            var cid = Convert.ToInt64(cCmd.ExecuteScalar());

            using var aCmd = conn.CreateCommand();
            aCmd.Transaction = tx;
            aCmd.CommandText = """
                INSERT INTO approvals (merchant_id, action_type, action_id, status, requested_at, reason, metadata_json)
                VALUES (@mid, @atype, @aid, 'PENDING', @now, @reason, @meta);
                SELECT last_insert_rowid();
                """;
            aCmd.Parameters.AddWithValue("@mid", mid);
            aCmd.Parameters.AddWithValue("@atype", actionType);
            aCmd.Parameters.AddWithValue("@aid", cid);
            aCmd.Parameters.AddWithValue("@now", now);
            aCmd.Parameters.AddWithValue("@reason", desc);
            var primaryPid = body.TryGetProperty("primary_product_id", out var ppEl) && ppEl.TryGetInt64(out var ppVal)
                ? ppVal
                : (targetIds.Count > 0 ? targetIds[0] : 0);
            var recPids = new List<long>();
            if (body.TryGetProperty("recommended_product_ids", out var rpEl) && rpEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in rpEl.EnumerateArray())
                {
                    if (item.TryGetInt64(out var rpid)) recPids.Add(rpid);
                }
            }
            if (recPids.Count == 0 && targetIds.Count > 1)
            {
                recPids.AddRange(targetIds.Skip(1));
            }

            aCmd.Parameters.AddWithValue("@meta", JsonSerializer.Serialize(new
            {
                title,
                discount_value = discountPct,
                duration_days = durationDays,
                primary_product_id = primaryPid,
                recommended_product_ids = recPids,
                target_product_ids = targetIds,
                target_product_names = targetNames
            }));
            var appId = Convert.ToInt64(aCmd.ExecuteScalar());

            DbHelpers.AddAuditLog(conn, mid, "AI_AGENT", "growth_agent", "ACTION_PROPOSED", "APPROVAL", appId, "PENDING", desc, null, tx);
            tx.Commit();

            return Results.Ok(new
            {
                id = appId,
                approval_id = appId,
                campaign_id = cid,
                merchant_id = mid,
                action_type = actionType,
                title,
                description = desc,
                target_product_ids = targetIds,
                target_product_names = targetNames,
                discount_type = "PERCENTAGE",
                discount_value = discountPct,
                campaign_duration_days = durationDays,
                status = "PENDING",
                message = $"Proposal '{title}' submitted to Approvals queue."
            });
        });

        v1.MapGet("/growth/policies/{merchantId:long}", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            cmd.Parameters.AddWithValue("@mid", merchantId);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Policy not found" }) : Results.Ok(row);
        });

        v1.MapPut("/growth/policies/{merchantId:long}", (long merchantId, JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE merchant_ai_policies
                SET max_discount_percentage = COALESCE(@mdp, max_discount_percentage),
                    max_ai_transaction_amount = COALESCE(@mta, max_ai_transaction_amount),
                    daily_ai_transaction_limit = COALESCE(@dl, daily_ai_transaction_limit),
                    updated_at = @now
                WHERE merchant_id = @mid;
                """;
            cmd.Parameters.AddWithValue("@mid", merchantId);
            cmd.Parameters.AddWithValue("@mdp", body.TryGetProperty("max_discount_percentage", out var v1p) ? v1p.GetDouble() : DBNull.Value);
            cmd.Parameters.AddWithValue("@mta", body.TryGetProperty("max_ai_transaction_amount", out var v2p) ? v2p.GetDouble() : DBNull.Value);
            cmd.Parameters.AddWithValue("@dl", body.TryGetProperty("daily_ai_transaction_limit", out var v3p) ? v3p.GetDouble() : DBNull.Value);
            cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            getCmd.Parameters.AddWithValue("@mid", merchantId);
            return Results.Ok(DbHelpers.ReadOne(getCmd));
        });
    }

    private static IResult UpdateCampaignStatus(long id, string status, SqliteDb db)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE campaigns SET status = @st, updated_at = @now WHERE id = @id;";
        cmd.Parameters.AddWithValue("@st", status);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@id", id);
        if (cmd.ExecuteNonQuery() == 0) return Results.NotFound(new { detail = "Campaign not found" });

        using var getCmd = conn.CreateCommand();
        getCmd.CommandText = "SELECT * FROM campaigns WHERE id = @id;";
        getCmd.Parameters.AddWithValue("@id", id);
        return Results.Ok(DbHelpers.ReadOne(getCmd));
    }
}
