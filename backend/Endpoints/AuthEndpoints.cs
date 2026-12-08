using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Helpers;

namespace MerchantCommerceApi.Endpoints;

public static class AuthEndpoints
{
    public static void EnsureAuthSchemaAndSeed(SqliteDb db)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                email TEXT NOT NULL UNIQUE,
                password_hash TEXT NOT NULL,
                role TEXT NOT NULL CHECK(role IN ('merchant', 'client')),
                merchant_id INTEGER,
                customer_id INTEGER,
                created_at TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM users;";
        var count = Convert.ToInt64(countCmd.ExecuteScalar() ?? 0);
        if (count == 0)
        {
            var now = DateTime.UtcNow.ToString("O");

            // Link demo merchant to first merchant
            using var mCmd = conn.CreateCommand();
            mCmd.CommandText = "SELECT id, name FROM merchants ORDER BY id ASC LIMIT 1;";
            var mRow = DbHelpers.ReadOne(mCmd);
            var mid = mRow is not null ? Convert.ToInt64(mRow["id"]) : 1;
            var mName = mRow is not null ? Convert.ToString(mRow["name"]) ?? "Vendex Merchant" : "Vendex Merchant";

            using var insM = conn.CreateCommand();
            insM.CommandText = """
                INSERT OR IGNORE INTO users (name, email, password_hash, role, merchant_id, customer_id, created_at)
                VALUES (@name, 'merchant@vendex.ai', @hash, 'merchant', @mid, NULL, @now);
                """;
            insM.Parameters.AddWithValue("@name", mName);
            insM.Parameters.AddWithValue("@hash", HashPassword("merchant123"));
            insM.Parameters.AddWithValue("@mid", mid);
            insM.Parameters.AddWithValue("@now", now);
            insM.ExecuteNonQuery();

            // Link demo client to first customer
            using var cCmd = conn.CreateCommand();
            cCmd.CommandText = "SELECT id, name FROM customers ORDER BY id ASC LIMIT 1;";
            var cRow = DbHelpers.ReadOne(cCmd);
            var cid = cRow is not null ? Convert.ToInt64(cRow["id"]) : 1;
            var cName = cRow is not null ? Convert.ToString(cRow["name"]) ?? "Demo Client" : "Demo Client";

            using var insC = conn.CreateCommand();
            insC.CommandText = """
                INSERT OR IGNORE INTO users (name, email, password_hash, role, merchant_id, customer_id, created_at)
                VALUES (@name, 'client@vendex.ai', @hash, 'client', NULL, @cid, @now);
                """;
            insC.Parameters.AddWithValue("@name", cName);
            insC.Parameters.AddWithValue("@hash", HashPassword("client123"));
            insC.Parameters.AddWithValue("@cid", cid);
            insC.Parameters.AddWithValue("@now", now);
            insC.ExecuteNonQuery();
        }

        // Keep customers.name in sync with registered client users.name
        using var syncCmd = conn.CreateCommand();
        syncCmd.CommandText = """
            UPDATE customers
            SET name = (SELECT u.name FROM users u WHERE u.role = 'client' AND u.customer_id = customers.id LIMIT 1)
            WHERE EXISTS (SELECT 1 FROM users u WHERE u.role = 'client' AND u.customer_id = customers.id AND u.name != customers.name);
            """;
        syncCmd.ExecuteNonQuery();
    }

    public static void MapAuthEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapPost("/auth/register", (JsonElement body, SqliteDb db) =>
        {
            var name = DbHelpers.GetString(body, "name").Trim();
            var email = DbHelpers.GetString(body, "email").Trim().ToLowerInvariant();
            var password = DbHelpers.GetString(body, "password");
            var role = DbHelpers.GetString(body, "role", "client").Trim().ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return Results.BadRequest(new { detail = "Name, email, and password are required." });

            if (role is not ("client" or "merchant"))
                return Results.BadRequest(new { detail = "Role must be either 'client' or 'merchant'." });

            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");

            using var existsCmd = conn.CreateCommand();
            existsCmd.Transaction = tx;
            existsCmd.CommandText = "SELECT id FROM users WHERE LOWER(email) = @email LIMIT 1;";
            existsCmd.Parameters.AddWithValue("@email", email);
            if (existsCmd.ExecuteScalar() is not null)
            {
                return Results.BadRequest(new { detail = "An account with this email already exists. Please sign in." });
            }

            long? merchantId = null;
            long? customerId = null;

            if (role == "client")
            {
                // Reuse customer row if email already exists in customers, otherwise create a new customer
                using var findCust = conn.CreateCommand();
                findCust.Transaction = tx;
                findCust.CommandText = "SELECT id FROM customers WHERE LOWER(email) = @email LIMIT 1;";
                findCust.Parameters.AddWithValue("@email", email);
                var existingCust = findCust.ExecuteScalar();
                if (existingCust is not null)
                {
                    customerId = Convert.ToInt64(existingCust);
                    using var syncCust = conn.CreateCommand();
                    syncCust.Transaction = tx;
                    syncCust.CommandText = "UPDATE customers SET name = @name, updated_at = @now WHERE id = @cid;";
                    syncCust.Parameters.AddWithValue("@name", name);
                    syncCust.Parameters.AddWithValue("@now", now);
                    syncCust.Parameters.AddWithValue("@cid", customerId.Value);
                    syncCust.ExecuteNonQuery();
                }
                else
                {
                    using var custCmd = conn.CreateCommand();
                    custCmd.Transaction = tx;
                    custCmd.CommandText = """
                        INSERT INTO customers (name, email, created_at, updated_at)
                        VALUES (@name, @email, @now, @now);
                        SELECT last_insert_rowid();
                        """;
                    custCmd.Parameters.AddWithValue("@name", name);
                    custCmd.Parameters.AddWithValue("@email", email);
                    custCmd.Parameters.AddWithValue("@now", now);
                    customerId = Convert.ToInt64(custCmd.ExecuteScalar());
                }
            }
            else
            {
                var desc = DbHelpers.GetString(body, "description", "Registered AI Commerce Merchant Store");
                using var merchCmd = conn.CreateCommand();
                merchCmd.Transaction = tx;
                merchCmd.CommandText = """
                    INSERT INTO merchants (name, email, description, currency, is_active, created_at, updated_at)
                    VALUES (@name, @email, @desc, 'INR', 1, @now, @now);
                    SELECT last_insert_rowid();
                    """;
                merchCmd.Parameters.AddWithValue("@name", name);
                merchCmd.Parameters.AddWithValue("@email", email);
                merchCmd.Parameters.AddWithValue("@desc", desc);
                merchCmd.Parameters.AddWithValue("@now", now);
                merchantId = Convert.ToInt64(merchCmd.ExecuteScalar());

                // Seed default AI policy & starter products for newly registered merchants
                using var pragmaCmd = conn.CreateCommand();
                pragmaCmd.Transaction = tx;
                pragmaCmd.CommandText = "PRAGMA table_info(merchant_ai_policies);";
                var cols = DbHelpers.ReadAll(pragmaCmd)
                    .Select(r => Convert.ToString(r["name"]) ?? "")
                    .Where(c => !string.IsNullOrWhiteSpace(c) && !string.Equals(c, "id", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (cols.Count > 0)
                {
                    var insertCols = string.Join(", ", cols);
                    var selectCols = string.Join(", ", cols.Select(c =>
                        c == "merchant_id" ? "@mid" :
                        (c == "created_at" || c == "updated_at") ? "@now" : c));
                    using var polCmd = conn.CreateCommand();
                    polCmd.Transaction = tx;
                    polCmd.CommandText = $"""
                        INSERT INTO merchant_ai_policies ({insertCols})
                        SELECT {selectCols}
                        FROM merchant_ai_policies
                        WHERE merchant_id = 1
                        LIMIT 1;
                        """;
                    polCmd.Parameters.AddWithValue("@mid", merchantId.Value);
                    polCmd.Parameters.AddWithValue("@now", now);
                    polCmd.ExecuteNonQuery();
                }

                using var cloneCmd = conn.CreateCommand();
                cloneCmd.Transaction = tx;
                cloneCmd.CommandText = """
                    INSERT INTO products (merchant_id, name, description, category, price, currency, stock_quantity, sku, is_active, created_at, updated_at)
                    SELECT @mid, name, description, category, price, currency, stock_quantity, 'M' || @mid || '-' || sku, is_active, @now, @now
                    FROM products
                    WHERE merchant_id = 1 AND is_active = 1
                    LIMIT 20;
                    """;
                cloneCmd.Parameters.AddWithValue("@mid", merchantId.Value);
                cloneCmd.Parameters.AddWithValue("@now", now);
                cloneCmd.ExecuteNonQuery();
            }

            using var userCmd = conn.CreateCommand();
            userCmd.Transaction = tx;
            userCmd.CommandText = """
                INSERT INTO users (name, email, password_hash, role, merchant_id, customer_id, created_at)
                VALUES (@name, @email, @hash, @role, @mid, @cid, @now);
                SELECT last_insert_rowid();
                """;
            userCmd.Parameters.AddWithValue("@name", name);
            userCmd.Parameters.AddWithValue("@email", email);
            userCmd.Parameters.AddWithValue("@hash", HashPassword(password));
            userCmd.Parameters.AddWithValue("@role", role);
            userCmd.Parameters.AddWithValue("@mid", (object?)merchantId ?? DBNull.Value);
            userCmd.Parameters.AddWithValue("@cid", (object?)customerId ?? DBNull.Value);
            userCmd.Parameters.AddWithValue("@now", now);
            var userId = Convert.ToInt64(userCmd.ExecuteScalar());

            tx.Commit();

            return Results.Created($"/api/v1/auth/users/{userId}", new
            {
                user = new
                {
                    id = userId,
                    name,
                    email,
                    role,
                    merchant_id = merchantId,
                    customer_id = customerId
                }
            });
        });

        v1.MapPost("/auth/login", (JsonElement body, SqliteDb db) =>
        {
            var email = DbHelpers.GetString(body, "email").Trim().ToLowerInvariant();
            var password = DbHelpers.GetString(body, "password");
            var requestedRole = DbHelpers.GetString(body, "role", "").Trim().ToLowerInvariant();

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return Results.BadRequest(new { detail = "Email and password are required." });

            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, email, password_hash, role, merchant_id, customer_id FROM users WHERE LOWER(email) = @email LIMIT 1;";
            cmd.Parameters.AddWithValue("@email", email);
            var user = DbHelpers.ReadOne(cmd);

            if (user is null || Convert.ToString(user["password_hash"]) != HashPassword(password))
                return Results.Json(new { detail = "Invalid email or password. Please click 'Create Account' to register if you are new." }, statusCode: 401);

            var actualRole = Convert.ToString(user["role"]) ?? "client";
            if (!string.IsNullOrEmpty(requestedRole) && actualRole != requestedRole)
                return Results.BadRequest(new { detail = $"This account is registered as a '{actualRole}'. Please switch to the {actualRole} tab to sign in." });

            return Results.Ok(new
            {
                user = new
                {
                    id = Convert.ToInt64(user["id"]),
                    name = Convert.ToString(user["name"]),
                    email = Convert.ToString(user["email"]),
                    role = actualRole,
                    merchant_id = user["merchant_id"] is null ? (long?)null : Convert.ToInt64(user["merchant_id"]),
                    customer_id = user["customer_id"] is null ? (long?)null : Convert.ToInt64(user["customer_id"])
                }
            });
        });
    }

    private static string HashPassword(string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"vendex_ai_salt::{password}"));
        return Convert.ToHexStringLower(bytes);
    }
}
