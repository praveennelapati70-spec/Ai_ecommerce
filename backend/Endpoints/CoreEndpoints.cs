using System.Text.Json;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Helpers;

namespace MerchantCommerceApi.Endpoints;

public static class CoreEndpoints
{
    public static void MapCoreEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/health", () => Results.Ok(new
        {
            status = "healthy",
            version = "1.0.0",
            engine = "dotnet-10-sqlite",
            services = new
            {
                database = "healthy",
                ai = "healthy (dotnet engine active)",
                payments = "healthy",
                commerce = "healthy"
            }
        }));

        // Merchants
        v1.MapGet("/merchants", (int? skip, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM merchants ORDER BY id ASC LIMIT @limit OFFSET @skip;";
            cmd.Parameters.AddWithValue("@limit", limit ?? 100);
            cmd.Parameters.AddWithValue("@skip", skip ?? 0);
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });

        v1.MapGet("/merchants/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM merchants WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Merchant not found" }) : Results.Ok(row);
        });

        v1.MapPost("/merchants", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO merchants (name, email, description, currency, is_active, created_at, updated_at)
                VALUES (@name, @email, @desc, @curr, 1, @now, @now);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@name", DbHelpers.GetString(body, "name", "New Merchant"));
            cmd.Parameters.AddWithValue("@email", DbHelpers.GetString(body, "email", $"merchant{Random.Shared.Next(100, 999)}@example.com"));
            cmd.Parameters.AddWithValue("@desc", DbHelpers.GetString(body, "description", ""));
            cmd.Parameters.AddWithValue("@curr", DbHelpers.GetString(body, "currency", "INR"));
            cmd.Parameters.AddWithValue("@now", now);
            var id = Convert.ToInt64(cmd.ExecuteScalar());

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM merchants WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            return Results.Created($"/api/v1/merchants/{id}", DbHelpers.ReadOne(getCmd));
        });

        // Products
        v1.MapGet("/products", (long? merchant_id, string? search, string? category, bool? is_active, int? skip, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (!string.IsNullOrWhiteSpace(category)) { where.Add("category = @cat"); cmd.Parameters.AddWithValue("@cat", category); }
            if (is_active.HasValue) { where.Add("is_active = @act"); cmd.Parameters.AddWithValue("@act", is_active.Value ? 1 : 0); }
            if (!string.IsNullOrWhiteSpace(search)) { where.Add("(name LIKE @q OR sku LIKE @q OR description LIKE @q)"); cmd.Parameters.AddWithValue("@q", $"%{search}%"); }

            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"SELECT * FROM products {whereSql} ORDER BY id DESC LIMIT @limit OFFSET @skip;";
            cmd.Parameters.AddWithValue("@limit", limit ?? 100);
            cmd.Parameters.AddWithValue("@skip", skip ?? 0);
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });

        v1.MapGet("/products/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM products WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Product not found" }) : Results.Ok(row);
        });

        v1.MapPost("/products", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO products (merchant_id, name, description, category, price, currency, stock_quantity, sku, is_active, created_at, updated_at)
                VALUES (@mid, @name, @desc, @cat, @price, @curr, @stock, @sku, 1, @now, @now);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@mid", DbHelpers.GetLong(body, "merchant_id", 1));
            cmd.Parameters.AddWithValue("@name", DbHelpers.GetString(body, "name"));
            cmd.Parameters.AddWithValue("@desc", DbHelpers.GetString(body, "description"));
            cmd.Parameters.AddWithValue("@cat", DbHelpers.GetString(body, "category", "General"));
            cmd.Parameters.AddWithValue("@price", DbHelpers.GetDouble(body, "price"));
            cmd.Parameters.AddWithValue("@curr", DbHelpers.GetString(body, "currency", "INR"));
            cmd.Parameters.AddWithValue("@stock", DbHelpers.GetLong(body, "stock_quantity", 10));
            cmd.Parameters.AddWithValue("@sku", DbHelpers.GetString(body, "sku", $"SKU-{Random.Shared.Next(1000, 9999)}"));
            cmd.Parameters.AddWithValue("@now", now);
            var id = Convert.ToInt64(cmd.ExecuteScalar());

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM products WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            return Results.Created($"/api/v1/products/{id}", DbHelpers.ReadOne(getCmd));
        });

        v1.MapPut("/products/{id:long}", (long id, JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE products
                SET name = COALESCE(@name, name),
                    description = COALESCE(@desc, description),
                    category = COALESCE(@cat, category),
                    price = COALESCE(@price, price),
                    stock_quantity = COALESCE(@stock, stock_quantity),
                    is_active = COALESCE(@active, is_active),
                    updated_at = @now
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@name", body.TryGetProperty("name", out var n) ? n.GetString() : DBNull.Value);
            cmd.Parameters.AddWithValue("@desc", body.TryGetProperty("description", out var d) ? d.GetString() : DBNull.Value);
            cmd.Parameters.AddWithValue("@cat", body.TryGetProperty("category", out var c) ? c.GetString() : DBNull.Value);
            cmd.Parameters.AddWithValue("@price", body.TryGetProperty("price", out var p) ? p.GetDouble() : DBNull.Value);
            cmd.Parameters.AddWithValue("@stock", body.TryGetProperty("stock_quantity", out var s) ? s.GetInt64() : DBNull.Value);
            cmd.Parameters.AddWithValue("@active", body.TryGetProperty("is_active", out var a) ? (a.GetBoolean() ? 1 : 0) : DBNull.Value);
            cmd.Parameters.AddWithValue("@now", now);
            if (cmd.ExecuteNonQuery() == 0) return Results.NotFound(new { detail = "Product not found" });

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM products WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            return Results.Ok(DbHelpers.ReadOne(getCmd));
        });

        v1.MapDelete("/products/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM products WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", id);
            return cmd.ExecuteNonQuery() == 0
                ? Results.NotFound(new { detail = "Product not found" })
                : Results.Ok(new { message = "Product deleted" });
        });

        v1.MapPost("/products/import-url", async (JsonElement body, SqliteDb db) =>
        {
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var url = DbHelpers.GetString(body, "url").Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                return Results.BadRequest(new { detail = "Website URL is required." });
            }

            var (ok, error, strategy, items) = await WebsiteProductImporter.FetchAndExtractAsync(url);
            if (!ok)
            {
                return Results.BadRequest(new { detail = error ?? "Could not import products from URL.", strategy });
            }

            using var conn = db.Open();
            var (importedCount, updatedCount, savedProducts) = WebsiteProductImporter.UpsertImportedProducts(conn, mid, url, items);
            return Results.Ok(new
            {
                success = true,
                source_url = url,
                strategy_used = strategy,
                imported_count = importedCount,
                updated_count = updatedCount,
                total_processed = savedProducts.Count,
                products = savedProducts
            });
        });

        // Customers
        v1.MapGet("/customers", (int? skip, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.*,
                       COUNT(CASE WHEN o.status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED') THEN o.id END) AS total_orders,
                       COALESCE(SUM(CASE
                           WHEN o.status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED')
                            AND (o.payment_status = 'PAID' OR o.status = 'PAID' OR EXISTS (
                                SELECT 1 FROM payment_intents pi WHERE pi.order_id = o.id AND pi.status = 'APPROVED'
                            ))
                           THEN o.total_amount ELSE 0 END), 0) AS total_spent
                FROM customers c
                LEFT JOIN orders o ON o.customer_id = c.id
                GROUP BY c.id
                ORDER BY c.id DESC
                LIMIT @limit OFFSET @skip;
                """;
            cmd.Parameters.AddWithValue("@limit", limit ?? 100);
            cmd.Parameters.AddWithValue("@skip", skip ?? 0);
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });

        v1.MapGet("/customers/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.*,
                       COUNT(CASE WHEN o.status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED') THEN o.id END) AS total_orders,
                       COALESCE(SUM(CASE
                           WHEN o.status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED')
                            AND (o.payment_status = 'PAID' OR o.status = 'PAID' OR EXISTS (
                                SELECT 1 FROM payment_intents pi WHERE pi.order_id = o.id AND pi.status = 'APPROVED'
                            ))
                           THEN o.total_amount ELSE 0 END), 0) AS total_spent
                FROM customers c
                LEFT JOIN orders o ON o.customer_id = c.id
                WHERE c.id = @id
                GROUP BY c.id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Customer not found" }) : Results.Ok(row);
        });

        v1.MapPost("/customers", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            var now = DateTime.UtcNow.ToString("O");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO customers (name, email, created_at, updated_at)
                VALUES (@name, @email, @now, @now);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@name", DbHelpers.GetString(body, "name"));
            cmd.Parameters.AddWithValue("@email", DbHelpers.GetString(body, "email"));
            cmd.Parameters.AddWithValue("@now", now);
            var id = Convert.ToInt64(cmd.ExecuteScalar());

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM customers WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            return Results.Created($"/api/v1/customers/{id}", DbHelpers.ReadOne(getCmd));
        });

        // Orders
        v1.MapGet("/orders", (long? merchant_id, long? customer_id, string? status, int? skip, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("o.merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (customer_id.HasValue) { where.Add("o.customer_id = @cid"); cmd.Parameters.AddWithValue("@cid", customer_id.Value); }
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("o.status = @st"); cmd.Parameters.AddWithValue("@st", status); }
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"""
                SELECT o.*, c.name AS customer_name, c.email AS customer_email, m.name AS merchant_name
                FROM orders o
                LEFT JOIN customers c ON c.id = o.customer_id
                LEFT JOIN merchants m ON m.id = o.merchant_id
                {whereSql}
                ORDER BY o.id DESC LIMIT @limit OFFSET @skip;
                """;
            cmd.Parameters.AddWithValue("@limit", limit ?? 100);
            cmd.Parameters.AddWithValue("@skip", skip ?? 0);
            var orders = DbHelpers.ReadAll(cmd);
            AttachOrderItems(conn, orders);
            return Results.Ok(orders);
        });

        v1.MapGet("/orders/{id:long}", (long id, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT o.*, c.name AS customer_name, c.email AS customer_email, m.name AS merchant_name
                FROM orders o
                LEFT JOIN customers c ON c.id = o.customer_id
                LEFT JOIN merchants m ON m.id = o.merchant_id
                WHERE o.id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            var order = DbHelpers.ReadOne(cmd);
            if (order is null) return Results.NotFound(new { detail = "Order not found" });
            AttachOrderItems(conn, new List<Dictionary<string, object?>> { order });
            return Results.Ok(order);
        });

        v1.MapPost("/orders", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var cid = DbHelpers.GetLong(body, "customer_id", 1);

            double total = 0;
            var items = new List<(long pid, long qty, double price)>();
            if (body.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in itemsEl.EnumerateArray())
                {
                    var pid = DbHelpers.GetLong(it, "product_id");
                    var qty = DbHelpers.GetLong(it, "quantity", 1);
                    if (qty <= 0)
                    {
                        return Results.BadRequest(new { detail = "Order item quantity must be greater than 0." });
                    }
                    var stockErr = TryDecrementProductStock(conn, tx, pid, qty, now);
                    if (stockErr is not null)
                    {
                        return Results.BadRequest(new { detail = stockErr });
                    }
                    using var pCmd = conn.CreateCommand();
                    pCmd.Transaction = tx;
                    pCmd.CommandText = "SELECT price FROM products WHERE id = @pid;";
                    pCmd.Parameters.AddWithValue("@pid", pid);
                    var priceObj = pCmd.ExecuteScalar();
                    var price = priceObj is null ? 0 : Convert.ToDouble(priceObj);
                    total += price * qty;
                    items.Add((pid, qty, price));
                }
            }

            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = """
                INSERT INTO orders (merchant_id, customer_id, status, total_amount, currency, payment_status, created_at, updated_at)
                VALUES (@mid, @cid, 'PENDING', @total, 'INR', 'UNPAID', @now, @now);
                SELECT last_insert_rowid();
                """;
            oCmd.Parameters.AddWithValue("@mid", mid);
            oCmd.Parameters.AddWithValue("@cid", cid);
            oCmd.Parameters.AddWithValue("@total", total);
            oCmd.Parameters.AddWithValue("@now", now);
            var oid = Convert.ToInt64(oCmd.ExecuteScalar());

            foreach (var (pid, qty, price) in items)
            {
                using var iCmd = conn.CreateCommand();
                iCmd.Transaction = tx;
                iCmd.CommandText = """
                    INSERT INTO order_items (order_id, product_id, quantity, unit_price, subtotal)
                    VALUES (@oid, @pid, @qty, @price, @sub);
                    """;
                iCmd.Parameters.AddWithValue("@oid", oid);
                iCmd.Parameters.AddWithValue("@pid", pid);
                iCmd.Parameters.AddWithValue("@qty", qty);
                iCmd.Parameters.AddWithValue("@price", price);
                iCmd.Parameters.AddWithValue("@sub", price * qty);
                iCmd.ExecuteNonQuery();
            }

            tx.Commit();
            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM orders WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", oid);
            var created = DbHelpers.ReadOne(getCmd)!;
            AttachOrderItems(conn, new List<Dictionary<string, object?>> { created });
            return Results.Created($"/api/v1/orders/{oid}", created);
        });

        v1.MapPatch("/orders/{id:long}/status", (long id, JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var status = DbHelpers.GetString(body, "status", "CONFIRMED");

            using var curCmd = conn.CreateCommand();
            curCmd.Transaction = tx;
            curCmd.CommandText = "SELECT status FROM orders WHERE id = @id;";
            curCmd.Parameters.AddWithValue("@id", id);
            var oldStatusObj = curCmd.ExecuteScalar();
            if (oldStatusObj is null) return Results.NotFound(new { detail = "Order not found" });
            var oldStatus = Convert.ToString(oldStatusObj);

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE orders SET status = @st, updated_at = @now WHERE id = @id;";
            cmd.Parameters.AddWithValue("@st", status);
            cmd.Parameters.AddWithValue("@now", now);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();

            if (!IsCancelledOrFailedStatus(oldStatus) && IsCancelledOrFailedStatus(status))
            {
                RestoreOrderStock(conn, tx, id, now);

                using var updPi = conn.CreateCommand();
                updPi.Transaction = tx;
                updPi.CommandText = "UPDATE payment_intents SET status = 'CANCELLED', updated_at = @now WHERE order_id = @id AND status IN ('PENDING_APPROVAL', 'APPROVED');";
                updPi.Parameters.AddWithValue("@now", now);
                updPi.Parameters.AddWithValue("@id", id);
                updPi.ExecuteNonQuery();

                using var updPay = conn.CreateCommand();
                updPay.Transaction = tx;
                updPay.CommandText = "UPDATE payments SET status = 'FAILED', failure_reason = 'Order cancelled by user', updated_at = @now WHERE order_id = @id AND status IN ('PENDING_APPROVAL', 'PENDING');";
                updPay.Parameters.AddWithValue("@now", now);
                updPay.Parameters.AddWithValue("@id", id);
                updPay.ExecuteNonQuery();
            }

            tx.Commit();

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM orders WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", id);
            var row = DbHelpers.ReadOne(getCmd)!;
            AttachOrderItems(conn, new List<Dictionary<string, object?>> { row });
            return Results.Ok(row);
        });

        // Audit Logs
        v1.MapGet("/audit/logs", (long? merchant_id, string? action, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (!string.IsNullOrWhiteSpace(action)) { where.Add("action = @act"); cmd.Parameters.AddWithValue("@act", action); }
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"SELECT * FROM audit_logs {whereSql} ORDER BY id DESC LIMIT @limit;";
            cmd.Parameters.AddWithValue("@limit", limit ?? 100);
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });
    }

    public static void AttachOrderItems(Microsoft.Data.Sqlite.SqliteConnection conn, List<Dictionary<string, object?>> orders)
    {
        if (orders.Count == 0) return;
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT oi.*, p.name AS product_name, p.name AS name
            FROM order_items oi
            LEFT JOIN products p ON p.id = oi.product_id;
            """;
        var allItems = DbHelpers.ReadAll(cmd);
        var byOrder = allItems.GroupBy(i => Convert.ToInt64(i["order_id"])).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var o in orders)
        {
            var oid = Convert.ToInt64(o["id"]);
            o["items"] = byOrder.TryGetValue(oid, out var list) ? list : new List<Dictionary<string, object?>>();
        }
    }

    public static bool IsCancelledOrFailedStatus(string? status) =>
        status is "CANCELLED" or "FAILED" or "PAYMENT_FAILED";

    /// <summary>
    /// Validates available stock and atomically decrements products.stock_quantity inside the active transaction.
    /// Returns null on success or an error message if the product is missing or stock is insufficient.
    /// </summary>
    public static string? TryDecrementProductStock(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        long productId,
        long quantity,
        string now)
    {
        if (quantity <= 0) return "Quantity must be greater than 0.";

        using var checkCmd = conn.CreateCommand();
        checkCmd.Transaction = tx;
        checkCmd.CommandText = "SELECT name, stock_quantity FROM products WHERE id = @pid;";
        checkCmd.Parameters.AddWithValue("@pid", productId);
        var prod = DbHelpers.ReadOne(checkCmd);
        if (prod is null) return "Product not found";

        var name = Convert.ToString(prod["name"]) ?? $"Product #{productId}";
        var avail = Convert.ToInt64(prod["stock_quantity"] ?? 0);
        if (avail < quantity)
        {
            return $"Insufficient stock for '{name}' (available: {avail}, requested: {quantity}).";
        }

        using var updCmd = conn.CreateCommand();
        updCmd.Transaction = tx;
        updCmd.CommandText = "UPDATE products SET stock_quantity = stock_quantity - @qty, updated_at = @now WHERE id = @pid AND stock_quantity >= @qty;";
        updCmd.Parameters.AddWithValue("@qty", quantity);
        updCmd.Parameters.AddWithValue("@now", now);
        updCmd.Parameters.AddWithValue("@pid", productId);
        if (updCmd.ExecuteNonQuery() == 0)
        {
            return $"Insufficient stock for '{name}'.";
        }

        return null;
    }

    /// <summary>
    /// Restores stock quantities for all line items of a cancelled or failed order.
    /// </summary>
    public static void RestoreOrderStock(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        Microsoft.Data.Sqlite.SqliteTransaction tx,
        long orderId,
        string now)
    {
        using var itemsCmd = conn.CreateCommand();
        itemsCmd.Transaction = tx;
        itemsCmd.CommandText = "SELECT product_id, quantity FROM order_items WHERE order_id = @oid;";
        itemsCmd.Parameters.AddWithValue("@oid", orderId);
        var items = DbHelpers.ReadAll(itemsCmd);

        foreach (var item in items)
        {
            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = "UPDATE products SET stock_quantity = stock_quantity + @qty, updated_at = @now WHERE id = @pid;";
            updCmd.Parameters.AddWithValue("@qty", Convert.ToInt64(item["quantity"] ?? 0));
            updCmd.Parameters.AddWithValue("@now", now);
            updCmd.Parameters.AddWithValue("@pid", Convert.ToInt64(item["product_id"]));
            updCmd.ExecuteNonQuery();
        }
    }
}
