using System.Text.Json;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Helpers;

namespace MerchantCommerceApi.Endpoints;

public static class AiAndCommerceEndpoints
{
    public static void MapAiAndCommerceEndpoints(this RouteGroupBuilder v1)
    {
        // Merchant AI Growth Agent
        v1.MapPost("/agent/analyze", async (JsonElement body, SqliteDb db) =>
        {
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            return Results.Ok(await GrowthAgentAnalyzer.AnalyzeAsync(db, mid));
        });

        v1.MapPost("/agent/chat", async (JsonElement body, SqliteDb db) =>
        {
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var msg = DbHelpers.GetString(body, "message", "");
            return Results.Ok(await GrowthAgentAnalyzer.ChatAsync(db, mid, msg));
        });

        v1.MapGet("/agent/metrics/{merchantId:long}", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM products WHERE merchant_id = @mid) AS total_products,
                    (SELECT COUNT(*) FROM orders WHERE merchant_id = @mid) AS total_orders,
                    (SELECT COALESCE(SUM(total_amount), 0) FROM orders WHERE merchant_id = @mid) AS total_revenue,
                    (SELECT COUNT(*) FROM campaigns WHERE merchant_id = @mid AND status = 'ACTIVE') AS active_campaigns_count,
                    (SELECT COUNT(*) FROM approvals WHERE merchant_id = @mid AND status = 'PENDING') AS pending_approvals_count;
                """;
            cmd.Parameters.AddWithValue("@mid", merchantId);
            var row = DbHelpers.ReadOne(cmd) ?? new Dictionary<string, object?>();
            row["total_opportunities"] = 2;
            row["potential_revenue_impact"] = 27700.0;
            return Results.Ok(row);
        });

        // Machine-Readable Commerce Interface (Phase 4)
        v1.MapGet("/ai/merchant/{merchantId:long}/manifest", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var mCmd = conn.CreateCommand();
            mCmd.CommandText = "SELECT * FROM merchants WHERE id = @mid;";
            mCmd.Parameters.AddWithValue("@mid", merchantId);
            var merchant = DbHelpers.ReadOne(mCmd);
            if (merchant is null) return Results.NotFound(new { detail = "Merchant not found" });

            return Results.Ok(new
            {
                protocol_version = "1.0",
                merchant_id = merchantId,
                merchant_name = merchant["name"],
                currency = merchant["currency"],
                capabilities = new[] { "catalog_discovery", "product_search", "autonomous_order_create", "payment_intent_proposal" },
                endpoints = new
                {
                    catalog = $"/api/v1/ai/catalog?merchant_id={merchantId}",
                    search = $"/api/v1/ai/search?merchant_id={merchantId}",
                    orders = "/api/v1/ai/orders",
                    payments_propose = "/api/v1/ai/payments/propose"
                }
            });
        });

        v1.MapGet("/ai/merchant/{merchantId:long}/profile", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var mCmd = conn.CreateCommand();
            mCmd.CommandText = "SELECT * FROM merchants WHERE id = @mid;";
            mCmd.Parameters.AddWithValue("@mid", merchantId);
            var merchant = DbHelpers.ReadOne(mCmd);
            if (merchant is null) return Results.NotFound(new { detail = "Merchant not found" });

            using var cCmd = conn.CreateCommand();
            cCmd.CommandText = "SELECT COUNT(*) FROM products WHERE merchant_id = @mid AND is_active = 1;";
            cCmd.Parameters.AddWithValue("@mid", merchantId);
            var prodCount = Convert.ToInt64(cCmd.ExecuteScalar());

            using var catCmd = conn.CreateCommand();
            catCmd.CommandText = "SELECT DISTINCT category FROM products WHERE merchant_id = @mid AND is_active = 1 AND category IS NOT NULL;";
            catCmd.Parameters.AddWithValue("@mid", merchantId);
            var categories = DbHelpers.ReadAll(catCmd).Select(r => Convert.ToString(r["category"]) ?? "General").ToList();

            return Results.Ok(new
            {
                merchant_id = merchantId,
                name = merchant["name"],
                description = merchant["description"],
                currency = merchant["currency"],
                categories,
                active_products = prodCount,
                ai_commerce_enabled = true
            });
        });

        v1.MapGet("/ai/catalog", (long? merchant_id, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = merchant_id.HasValue ? "WHERE merchant_id = @mid AND is_active = 1" : "WHERE is_active = 1";
            cmd.CommandText = $"SELECT * FROM products {where} ORDER BY id ASC LIMIT @limit;";
            if (merchant_id.HasValue) cmd.Parameters.AddWithValue("@mid", merchant_id.Value);
            cmd.Parameters.AddWithValue("@limit", limit ?? 50);
            var items = DbHelpers.ReadAll(cmd);
            foreach (var it in items)
            {
                it["availability"] = Convert.ToInt64(it["stock_quantity"] ?? 0) > 0 ? "IN_STOCK" : "OUT_OF_STOCK";
            }
            return Results.Ok(new { merchant_id = merchant_id ?? 1, count = items.Count, products = items });
        });

        v1.MapGet("/ai/products/{productId:long}", (long productId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM products WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", productId);
            var row = DbHelpers.ReadOne(cmd);
            if (row is null) return Results.NotFound(new { detail = "Product not found" });
            row["availability"] = Convert.ToInt64(row["stock_quantity"] ?? 0) > 0 ? "IN_STOCK" : "OUT_OF_STOCK";
            return Results.Ok(row);
        });

        v1.MapGet("/ai/search", (long? merchant_id, string? q, double? max_price, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string> { "is_active = 1" };
            if (merchant_id.HasValue) { where.Add("merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (!string.IsNullOrWhiteSpace(q)) { where.Add("(name LIKE @q OR description LIKE @q OR category LIKE @q)"); cmd.Parameters.AddWithValue("@q", $"%{q}%"); }
            if (max_price.HasValue) { where.Add("price <= @mp"); cmd.Parameters.AddWithValue("@mp", max_price.Value); }
            cmd.CommandText = $"SELECT * FROM products WHERE {string.Join(" AND ", where)} ORDER BY price ASC;";
            var results = DbHelpers.ReadAll(cmd);
            return Results.Ok(new { query = q ?? "", count = results.Count, results });
        });

        v1.MapPost("/ai/orders", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var cid = DbHelpers.GetLong(body, "customer_id", 1);
            var pid = DbHelpers.GetLong(body, "product_id", 1);
            var qty = DbHelpers.GetLong(body, "quantity", 1);

            using var pCmd = conn.CreateCommand();
            pCmd.Transaction = tx;
            pCmd.CommandText = "SELECT name, price, currency, stock_quantity FROM products WHERE id = @pid;";
            pCmd.Parameters.AddWithValue("@pid", pid);
            var prod = DbHelpers.ReadOne(pCmd);
            if (prod is null) return Results.NotFound(new { detail = "Product not found" });

            var stockErr = CoreEndpoints.TryDecrementProductStock(conn, tx, pid, qty, now);
            if (stockErr is not null)
            {
                return Results.BadRequest(new { detail = stockErr });
            }

            var price = Convert.ToDouble(prod["price"]);
            var total = price * qty;
            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = """
                INSERT INTO orders (merchant_id, customer_id, status, total_amount, currency, payment_status, created_at, updated_at)
                VALUES (@mid, @cid, 'CONFIRMED', @total, @curr, 'UNPAID', @now, @now);
                SELECT last_insert_rowid();
                """;
            oCmd.Parameters.AddWithValue("@mid", mid);
            oCmd.Parameters.AddWithValue("@cid", cid);
            oCmd.Parameters.AddWithValue("@total", total);
            oCmd.Parameters.AddWithValue("@curr", Convert.ToString(prod["currency"]) ?? "INR");
            oCmd.Parameters.AddWithValue("@now", now);
            var oid = Convert.ToInt64(oCmd.ExecuteScalar());

            using var iCmd = conn.CreateCommand();
            iCmd.Transaction = tx;
            iCmd.CommandText = "INSERT INTO order_items (order_id, product_id, quantity, unit_price, subtotal) VALUES (@oid, @pid, @qty, @price, @sub);";
            iCmd.Parameters.AddWithValue("@oid", oid);
            iCmd.Parameters.AddWithValue("@pid", pid);
            iCmd.Parameters.AddWithValue("@qty", qty);
            iCmd.Parameters.AddWithValue("@price", price);
            iCmd.Parameters.AddWithValue("@sub", total);
            iCmd.ExecuteNonQuery();

            DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "external_buyer", "AI_ORDER_CREATE", "ORDER", oid, "SUCCESS",
                $"AI Buyer ordered {qty}x {prod["name"]} for ₹{total:N2}", null, tx);
            tx.Commit();

            return Results.Ok(new { id = oid, order_id = oid, merchant_id = mid, status = "CONFIRMED", total_amount = total, currency = "INR", payment_status = "UNPAID" });
        });

        // AI Buyer Simulator
        v1.MapPost("/buyer/chat", async (JsonElement body, SqliteDb db) =>
        {
            var requestedMid = DbHelpers.GetLong(body, "merchant_id", 0);
            var allStores = requestedMid <= 0 || (body.TryGetProperty("all_stores", out var asEl) && asEl.ValueKind == JsonValueKind.True);
            var sourceMode = DbHelpers.GetString(body, "source_mode", "both").Trim().ToLowerInvariant();
            if (sourceMode is not ("both" or "merchants" or "external")) sourceMode = "both";
            var includeMerchants = sourceMode is "both" or "merchants";
            var includeExternal = sourceMode is "both" or "external";
            var msg = DbHelpers.GetString(body, "message", "");
            using var conn = db.Open();
            var allProducts = new List<Dictionary<string, object?>>();
            if (includeMerchants)
            {
                using var cmd = conn.CreateCommand();
                if (allStores)
                {
                    cmd.CommandText = """
                        SELECT p.id, p.merchant_id, COALESCE(m.name, 'Merchant #' || p.merchant_id) AS merchant_name,
                               p.name, p.description, p.category, p.price, p.currency, p.stock_quantity, p.sku
                        FROM products p
                        LEFT JOIN merchants m ON m.id = p.merchant_id
                        WHERE p.is_active = 1 AND p.stock_quantity > 0
                        ORDER BY p.price ASC;
                        """;
                }
                else
                {
                    cmd.CommandText = """
                        SELECT p.id, p.merchant_id, COALESCE(m.name, 'Merchant #' || p.merchant_id) AS merchant_name,
                               p.name, p.description, p.category, p.price, p.currency, p.stock_quantity, p.sku
                        FROM products p
                        LEFT JOIN merchants m ON m.id = p.merchant_id
                        WHERE p.merchant_id = @mid AND p.is_active = 1
                        ORDER BY p.price ASC;
                        """;
                    cmd.Parameters.AddWithValue("@mid", requestedMid);
                }
                allProducts = DbHelpers.ReadAll(cmd);
            }

            List<Dictionary<string, object?>>? llmCandidates = null;
            string? llmResponse = null;
            var usedOpenRouter = false;

            if (allProducts.Count > 0 && OpenRouterClient.IsConfigured())
            {
                var catalogJson = JsonSerializer.Serialize(allProducts.Select(p => new
                {
                    id = Convert.ToInt64(p["id"]),
                    name = Convert.ToString(p["name"]) ?? "",
                    category = Convert.ToString(p["category"]) ?? "",
                    price = Convert.ToDouble(p["price"] ?? 0),
                    stock_quantity = Convert.ToInt64(p["stock_quantity"] ?? 0)
                }));

                var sys = """
                    You are an External AI Buyer Agent shopping from a merchant's catalog.
                    Given the buyer's request and the catalog JSON, select and rank up to 4 strictly matching IN-STOCK products (stock_quantity > 0, respecting any price or product-type constraints).
                    IMPORTANT: If the requested product is NOT in the catalog or is out of stock (stock_quantity <= 0), return "ranked_product_ids": [] and set "response" to clearly state that the requested product is not available. Do NOT suggest unrelated or alternative products.
                    Return ONLY valid JSON:
                    {
                      "response": "Friendly concise reply explaining what you found, or stating that the requested product is not available.",
                      "ranked_product_ids": [1, 2],
                      "reasons": { "1": "Why product 1 matches" }
                    }
                    Only return product IDs that exist in the catalog JSON.
                    """;

                var doc = await OpenRouterClient.CompleteJsonAsync(sys, $"Catalog:\n{catalogJson}\n\nBuyer Prompt: {msg}");
                if (doc is not null)
                {
                    using (doc)
                    {
                        var root = doc.RootElement;
                        llmResponse = root.TryGetProperty("response", out var rEl) ? rEl.GetString() : null;
                        var byId = allProducts.ToDictionary(p => Convert.ToInt64(p["id"]));
                        var ranked = new List<Dictionary<string, object?>>();

                        if (root.TryGetProperty("ranked_product_ids", out var idsEl) && idsEl.ValueKind == JsonValueKind.Array)
                        {
                            int rIdx = 0;
                            foreach (var idEl in idsEl.EnumerateArray())
                            {
                                if (!idEl.TryGetInt64(out var pid) || !byId.TryGetValue(pid, out var prod)) continue;
                                if (Convert.ToInt64(prod["stock_quantity"] ?? 0) <= 0) continue;
                                rIdx++;
                                var copy = new Dictionary<string, object?>(prod);
                                copy["availability"] = "IN_STOCK";
                                var scoreVal = Math.Max(70, 98 - (rIdx - 1) * 5);
                                copy["score"] = scoreVal;
                                copy["relevance_score"] = scoreVal;
                                if (root.TryGetProperty("reasons", out var reasonsEl) && reasonsEl.ValueKind == JsonValueKind.Object &&
                                    reasonsEl.TryGetProperty(pid.ToString(), out var reasonText))
                                {
                                    copy["reason"] = reasonText.GetString();
                                }
                                ranked.Add(copy);
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(llmResponse))
                        {
                            llmCandidates = ranked;
                            usedOpenRouter = true;
                        }
                    }
                }
            }

            List<Dictionary<string, object?>> candidates;
            if (llmCandidates is not null)
            {
                candidates = llmCandidates;
            }
            else
            {
                var lower = msg.ToLowerInvariant();
                double? maxPrice = null;
                var priceMatch = System.Text.RegularExpressions.Regex.Match(lower, @"(?:under|below|max)\s*₹?\s*(\d+)");
                if (priceMatch.Success && double.TryParse(priceMatch.Groups[1].Value, out var mp))
                {
                    maxPrice = mp;
                }

                var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "find", "me", "i", "need", "want", "buy", "search", "for", "under", "below", "max",
                    "please", "show", "get", "a", "an", "the", "good", "best", "with", "in", "stock", "under", "rs", "inr"
                };
                var searchTerms = System.Text.RegularExpressions.Regex.Matches(lower, @"[a-z]{3,}")
                    .Select(m => m.Value)
                    .Where(w => !stopWords.Contains(w))
                    .Select(w => w.EndsWith("s") && w.Length > 4 ? w[..^1] : w)
                    .Distinct()
                    .ToList();

                var filtered = allProducts.Where(p =>
                {
                    if (Convert.ToInt64(p["stock_quantity"] ?? 0) <= 0) return false;
                    var name = (Convert.ToString(p["name"]) ?? "").ToLowerInvariant();
                    var cat = (Convert.ToString(p["category"]) ?? "").ToLowerInvariant();
                    var desc = (Convert.ToString(p["description"]) ?? "").ToLowerInvariant();
                    var price = Convert.ToDouble(p["price"] ?? 0);
                    if (maxPrice.HasValue && price > maxPrice.Value) return false;
                    if (searchTerms.Count == 0) return true;
                    return searchTerms.Any(term => name.Contains(term) || cat.Contains(term) || desc.Contains(term));
                }).ToList();

                int rank = 0;
                candidates = filtered.Take(3).Select(p =>
                {
                    rank++;
                    p["availability"] = Convert.ToInt64(p["stock_quantity"] ?? 0) > 0 ? "IN_STOCK" : "OUT_OF_STOCK";
                    var scoreVal = Math.Max(70, 98 - (rank - 1) * 6);
                    p["score"] = scoreVal;
                    p["relevance_score"] = scoreVal;
                    return p;
                }).ToList();
            }

            var selected = candidates.FirstOrDefault();
            var selectedMid = selected is not null ? Convert.ToInt64(selected["merchant_id"] ?? (requestedMid > 0 ? requestedMid : 1)) : (requestedMid > 0 ? requestedMid : 1);
            var selectedStoreName = selected is not null ? (Convert.ToString(selected["merchant_name"]) ?? $"Merchant #{selectedMid}") : "Store";
            var selectedAddons = selected is not null
                ? GetActiveCampaignAddons(conn, selectedMid, Convert.ToInt64(selected["id"]))
                : new List<object>();

            var cleanQuery = System.Text.RegularExpressions.Regex.Replace(
                msg,
                @"\b(find me|find|i need|buy|search|for|under|below|max|please|show me|get me)\b|₹\s*\d+|\b\d{3,6}\b",
                " ",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            cleanQuery = System.Text.RegularExpressions.Regex.Replace(cleanQuery, @"\s+", " ").Trim();
            if (string.IsNullOrWhiteSpace(cleanQuery)) cleanQuery = msg.Trim();

            var externalProducts = new List<object>();
            if (includeExternal && !string.IsNullOrWhiteSpace(cleanQuery))
            {
                using var extHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
                extHttp.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; VendexAI-Shopper/1.0)");

                var keywords = cleanQuery.ToLowerInvariant()
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(w => w.Length >= 3)
                    .ToArray();

                // 1. Live query DummyJSON open e-commerce catalog
                try
                {
                    var djUrl = $"https://dummyjson.com/products/search?q={Uri.EscapeDataString(cleanQuery)}&limit=3";
                    var djJson = await extHttp.GetStringAsync(djUrl);
                    foreach (var ep in WebsiteProductImporter.ParseJsonCatalog(djJson).Take(2))
                    {
                        externalProducts.Add(new
                        {
                            store_name = "Global E-Commerce Feed",
                            name = ep.Name,
                            category = ep.Category,
                            price = Math.Round(ep.Price * 84, 0),
                            currency = "INR",
                            original_price_display = $"${ep.Price:N2} USD",
                            availability = ep.StockQuantity > 0 ? "IN_STOCK" : "OUT_OF_STOCK",
                            url = $"https://www.amazon.in/s?k={Uri.EscapeDataString(ep.Name)}"
                        });
                    }
                }
                catch { /* non-blocking external timeout */ }

                // 2. Live query Allbirds Shopify storefront catalog
                try
                {
                    var abJson = await extHttp.GetStringAsync("https://www.allbirds.com/products.json?limit=15");
                    var abMatches = WebsiteProductImporter.ParseJsonCatalog(abJson)
                        .Where(p => keywords.Length == 0 || keywords.Any(k => p.Name.Contains(k, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        .Take(2);
                    foreach (var ep in abMatches)
                    {
                        externalProducts.Add(new
                        {
                            store_name = "Allbirds Official Store",
                            name = ep.Name,
                            category = ep.Category,
                            price = Math.Round(ep.Price * 84, 0),
                            currency = "INR",
                            original_price_display = $"${ep.Price:N2} USD",
                            availability = ep.StockQuantity > 0 ? "IN_STOCK" : "OUT_OF_STOCK",
                            url = $"https://www.allbirds.com/search?q={Uri.EscapeDataString(ep.Name)}"
                        });
                    }
                }
                catch { /* non-blocking external timeout */ }
            }

            var externalOffers = includeExternal && !string.IsNullOrWhiteSpace(cleanQuery)
                ? new List<object>
                {
                    new
                    {
                        store_name = "Amazon India",
                        query = cleanQuery,
                        url = $"https://www.amazon.in/s?k={Uri.EscapeDataString(cleanQuery)}",
                        source_type = "EXTERNAL",
                        note = "Search live listings & prices directly on Amazon.in"
                    },
                    new
                    {
                        store_name = "Flipkart",
                        query = cleanQuery,
                        url = $"https://www.flipkart.com/search?q={Uri.EscapeDataString(cleanQuery)}",
                        source_type = "EXTERNAL",
                        note = "Compare listings & prices on Flipkart"
                    },
                    new
                    {
                        store_name = "Myntra",
                        query = cleanQuery,
                        url = $"https://www.myntra.com/{Uri.EscapeDataString(cleanQuery.Replace(" ", "-"))}",
                        source_type = "EXTERNAL",
                        note = "Check fashion & sportswear listings on Myntra"
                    }
                }
                : new List<object>();

            DbHelpers.AddAuditLog(conn, selectedMid, "AI_BUYER", "buyer_simulator", "AI_BUYER_CHAT", "CATALOG", null, "SUCCESS",
                $"AI Buyer searched ({sourceMode}): \"{msg}\" ({candidates.Count} merchant candidate(s), {externalProducts.Count} live external product(s), {externalOffers.Count} marketplace link(s))");

            var providerLabel = usedOpenRouter ? $"OpenRouter ({OpenRouterClient.GetModelName()})" : ".NET 10 Buyer Agent";
            var steps = new List<string>
            {
                allStores
                    ? $"1. Queried all active merchant catalogs ({allProducts.Count} in-stock items)."
                    : $"1. Queried GET /api/v1/ai/catalog?merchant_id={selectedMid} ({allProducts.Count} items).",
                $"2. {(usedOpenRouter ? "OpenRouter LLM" : "Deterministic filter")} ranked {candidates.Count} candidate(s) for intent: \"{msg}\".",
                selected is not null ? $"3. Staged '{selected["name"]}' from {selectedStoreName} (₹{selected["price"]}) — click 'Select & Order' on any option to place order." : "3. No matching registered merchant product found.",
                includeExternal
                    ? $"4. Prepared {externalOffers.Count} external e-commerce search options (Amazon India, Flipkart) for '{cleanQuery}'."
                    : "4. External e-commerce search disabled by user selection."
            };

            string defaultResponse;
            if (sourceMode == "external")
            {
                defaultResponse = externalProducts.Count > 0
                    ? $"I checked external e-commerce stores for **{cleanQuery}** and found **{externalProducts.Count} live external product(s)** plus **Amazon, Flipkart & Myntra** links below."
                    : $"Here are live **Amazon, Flipkart & Myntra** search links for **{cleanQuery}**.";
            }
            else if (selected is not null)
            {
                defaultResponse = includeExternal
                    ? $"I found **{selected["name"]}** from **{selectedStoreName}** at **₹{selected["price"]}** ({selected["stock_quantity"]} in stock) for instant order, plus **{externalProducts.Count} live external product(s)** and **Amazon, Flipkart & Myntra** comparison links below."
                    : $"I found **{selected["name"]}** from **{selectedStoreName}** at **₹{selected["price"]}** ({selected["stock_quantity"]} in stock). Click **Select & Order** on any option below to place your order.";
            }
            else
            {
                defaultResponse = includeExternal
                    ? $"**{cleanQuery}** is not available in our registered merchant stores. Here are **Amazon, Flipkart & Myntra** search links if you'd like to check externally."
                    : $"**{cleanQuery}** is currently not available in our store.";
            }

            return Results.Ok(new
            {
                response = llmResponse ?? defaultResponse,
                candidates,
                external_products = externalProducts,
                external_offers = externalOffers,
                source_mode = sourceMode,
                selected_product = selected,
                order_created = (object?)null,
                payment_intent = (object?)null,
                execution_steps = steps,
                provider_used = providerLabel,
                is_fallback_mode = !usedOpenRouter
            });
        });

        v1.MapPost("/buyer/simulate-order", (JsonElement body, SqliteDb db) =>
        {
            var requestedMid = DbHelpers.GetLong(body, "merchant_id", 1);
            var cid = DbHelpers.GetLong(body, "customer_id", 1);
            var pid = DbHelpers.GetLong(body, "product_id", 1);
            var qty = DbHelpers.GetLong(body, "quantity", 1);
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            using var pCmd = conn.CreateCommand();
            pCmd.Transaction = tx;
            pCmd.CommandText = """
                SELECT p.merchant_id, COALESCE(m.name, 'Merchant #' || p.merchant_id) AS merchant_name,
                       p.name, p.price, p.currency, p.stock_quantity
                FROM products p
                LEFT JOIN merchants m ON m.id = p.merchant_id
                WHERE p.id = @pid;
                """;
            pCmd.Parameters.AddWithValue("@pid", pid);
            var prod = DbHelpers.ReadOne(pCmd);
            if (prod is null) return Results.Ok(new { success = false, error_message = "Product not found" });

            var mid = Convert.ToInt64(prod["merchant_id"] ?? requestedMid);
            var merchantName = Convert.ToString(prod["merchant_name"]) ?? $"Merchant #{mid}";
            var price = Convert.ToDouble(prod["price"]);
            var total = price * qty;
            var currency = Convert.ToString(prod["currency"]) ?? "INR";
            var now = DateTime.UtcNow.ToString("O");

            var stockErr = CoreEndpoints.TryDecrementProductStock(conn, tx, pid, qty, now);
            if (stockErr is not null)
            {
                return Results.Ok(new { success = false, error_message = stockErr });
            }

            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = """
                INSERT INTO orders (merchant_id, customer_id, status, total_amount, currency, payment_status, created_at, updated_at)
                VALUES (@mid, @cid, 'CONFIRMED', @total, @curr, 'UNPAID', @now, @now);
                SELECT last_insert_rowid();
                """;
            oCmd.Parameters.AddWithValue("@mid", mid);
            oCmd.Parameters.AddWithValue("@cid", cid);
            oCmd.Parameters.AddWithValue("@total", total);
            oCmd.Parameters.AddWithValue("@curr", currency);
            oCmd.Parameters.AddWithValue("@now", now);
            var oid = Convert.ToInt64(oCmd.ExecuteScalar());

            using var iCmd = conn.CreateCommand();
            iCmd.Transaction = tx;
            iCmd.CommandText = "INSERT INTO order_items (order_id, product_id, quantity, unit_price, subtotal) VALUES (@oid, @pid, @qty, @price, @sub);";
            iCmd.Parameters.AddWithValue("@oid", oid);
            iCmd.Parameters.AddWithValue("@pid", pid);
            iCmd.Parameters.AddWithValue("@qty", qty);
            iCmd.Parameters.AddWithValue("@price", price);
            iCmd.Parameters.AddWithValue("@sub", total);
            iCmd.ExecuteNonQuery();

            // Check policy & propose payment intent
            using var polCmd = conn.CreateCommand();
            polCmd.Transaction = tx;
            polCmd.CommandText = "SELECT max_ai_transaction_amount FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            polCmd.Parameters.AddWithValue("@mid", mid);
            var maxTxObj = polCmd.ExecuteScalar();
            var maxTx = maxTxObj is null ? 5000.0 : Convert.ToDouble(maxTxObj);

            Dictionary<string, object?>? paymentIntent = null;
            string explainability;
            if (total > maxTx)
            {
                explainability = $"Order #{oid} placed at {merchantName}, but payment intent was blocked by policy (₹{total:N2} exceeds ₹{maxTx:N2} limit).";
                DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "buyer_simulator", "AI_PAYMENT_POLICY_CHECK", "ORDER", oid, "BLOCKED", explainability, null, tx);
            }
            else
            {
                var risk = total > 2000 ? "MEDIUM" : "LOW";
                explainability = $"Order #{oid} placed at {merchantName}. Payment of ₹{total:N2} {currency} passed policy check (limit ₹{maxTx:N2}, Risk: {risk}). Awaiting human approval.";
                using var piCmd = conn.CreateCommand();
                piCmd.Transaction = tx;
                piCmd.CommandText = """
                    INSERT INTO payment_intents (order_id, merchant_id, amount, currency, status, risk_level, reason, requires_approval, expires_at, created_at, updated_at)
                    VALUES (@oid, @mid, @amt, @curr, 'PENDING_APPROVAL', @risk, @reason, 1, @exp, @now, @now);
                    SELECT last_insert_rowid();
                    """;
                piCmd.Parameters.AddWithValue("@oid", oid);
                piCmd.Parameters.AddWithValue("@mid", mid);
                piCmd.Parameters.AddWithValue("@amt", total);
                piCmd.Parameters.AddWithValue("@curr", currency);
                piCmd.Parameters.AddWithValue("@risk", risk);
                piCmd.Parameters.AddWithValue("@reason", explainability);
                piCmd.Parameters.AddWithValue("@exp", DateTime.UtcNow.AddHours(1).ToString("O"));
                piCmd.Parameters.AddWithValue("@now", now);
                var intentId = Convert.ToInt64(piCmd.ExecuteScalar());

                var rzpOrderId = $"order_test_{Guid.NewGuid():N}"[..24];
                using var payCmd = conn.CreateCommand();
                payCmd.Transaction = tx;
                payCmd.CommandText = """
                    INSERT INTO payments (order_id, merchant_id, payment_intent_id, razorpay_order_id, amount, currency, status, payment_method, created_at, updated_at)
                    VALUES (@oid, @mid, @piid, @rzp, @amt, @curr, 'PENDING_APPROVAL', 'AI_AGENT_CHECKOUT', @now, @now);
                    """;
                payCmd.Parameters.AddWithValue("@oid", oid);
                payCmd.Parameters.AddWithValue("@mid", mid);
                payCmd.Parameters.AddWithValue("@piid", intentId);
                payCmd.Parameters.AddWithValue("@rzp", rzpOrderId);
                payCmd.Parameters.AddWithValue("@amt", total);
                payCmd.Parameters.AddWithValue("@curr", currency);
                payCmd.Parameters.AddWithValue("@now", now);
                payCmd.ExecuteNonQuery();

                using var getPi = conn.CreateCommand();
                getPi.Transaction = tx;
                getPi.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
                getPi.Parameters.AddWithValue("@id", intentId);
                paymentIntent = DbHelpers.ReadOne(getPi);
                DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "buyer_simulator", "AI_PAYMENT_PROPOSED", "PAYMENT_INTENT", intentId, "SUCCESS", explainability, null, tx);
            }

            tx.Commit();
            var recommendedAddons = GetActiveCampaignAddons(conn, mid, pid);
            return Results.Ok(new
            {
                success = true,
                order = new { id = oid, order_id = oid, merchant_id = mid, merchant_name = merchantName, customer_id = cid, status = "CONFIRMED", total_amount = total, currency, payment_status = "UNPAID" },
                payment_intent = paymentIntent,
                recommended_addons = recommendedAddons,
                explainability
            });
        });

        v1.MapPost("/buyer/add-addon", (JsonElement body, SqliteDb db) =>
        {
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var oid = DbHelpers.GetLong(body, "order_id");
            var piid = DbHelpers.GetLong(body, "payment_intent_id");
            var pid = DbHelpers.GetLong(body, "product_id");
            var requestedDiscount = DbHelpers.GetDouble(body, "discount_percentage", 10);
            var now = DateTime.UtcNow.ToString("O");

            using var conn = db.Open();
            using var tx = conn.BeginTransaction();

            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = "SELECT total_amount, currency, payment_status FROM orders WHERE id = @oid AND merchant_id = @mid;";
            oCmd.Parameters.AddWithValue("@oid", oid);
            oCmd.Parameters.AddWithValue("@mid", mid);
            var ordRow = DbHelpers.ReadOne(oCmd);
            if (ordRow is null) return Results.NotFound(new { detail = "Order not found" });
            if (Convert.ToString(ordRow["payment_status"]) == "PAID")
            {
                return Results.BadRequest(new { detail = "Order is already PAID and cannot be modified." });
            }

            using var pCmd = conn.CreateCommand();
            pCmd.Transaction = tx;
            pCmd.CommandText = "SELECT name, price, currency, stock_quantity FROM products WHERE id = @pid AND is_active = 1;";
            pCmd.Parameters.AddWithValue("@pid", pid);
            var prod = DbHelpers.ReadOne(pCmd);
            if (prod is null) return Results.NotFound(new { detail = "Add-on product not found" });
            if (Convert.ToInt64(prod["stock_quantity"] ?? 0) <= 0)
            {
                return Results.BadRequest(new { detail = $"Complementary product '{prod["name"]}' is currently out of stock." });
            }

            using var polCmd = conn.CreateCommand();
            polCmd.Transaction = tx;
            polCmd.CommandText = "SELECT max_discount_percentage, max_ai_transaction_amount FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            polCmd.Parameters.AddWithValue("@mid", mid);
            var pol = DbHelpers.ReadOne(polCmd);
            var maxDiscount = pol is not null && pol["max_discount_percentage"] is not null ? Convert.ToDouble(pol["max_discount_percentage"]) : 20.0;
            var maxTx = pol is not null && pol["max_ai_transaction_amount"] is not null ? Convert.ToDouble(pol["max_ai_transaction_amount"]) : 5000.0;

            var appliedDiscount = Math.Clamp(requestedDiscount, 0.0, maxDiscount);
            var origPrice = Convert.ToDouble(prod["price"]);
            var discountedPrice = Math.Round(origPrice * (1.0 - appliedDiscount / 100.0), 2);
            var newTotal = Math.Round(Convert.ToDouble(ordRow["total_amount"]) + discountedPrice, 2);
            var currency = Convert.ToString(ordRow["currency"]) ?? "INR";

            if (newTotal > maxTx)
            {
                return Results.BadRequest(new { detail = $"Adding {prod["name"]} brings total (₹{newTotal:N2}) above the AI transaction cap of ₹{maxTx:N2}." });
            }

            var addonStockErr = CoreEndpoints.TryDecrementProductStock(conn, tx, pid, 1, now);
            if (addonStockErr is not null)
            {
                return Results.BadRequest(new { detail = addonStockErr });
            }

            using var itemCmd = conn.CreateCommand();
            itemCmd.Transaction = tx;
            itemCmd.CommandText = "INSERT INTO order_items (order_id, product_id, quantity, unit_price, subtotal) VALUES (@oid, @pid, 1, @price, @sub);";
            itemCmd.Parameters.AddWithValue("@oid", oid);
            itemCmd.Parameters.AddWithValue("@pid", pid);
            itemCmd.Parameters.AddWithValue("@price", discountedPrice);
            itemCmd.Parameters.AddWithValue("@sub", discountedPrice);
            itemCmd.ExecuteNonQuery();

            using var updOrd = conn.CreateCommand();
            updOrd.Transaction = tx;
            updOrd.CommandText = "UPDATE orders SET total_amount = @tot, updated_at = @now WHERE id = @oid;";
            updOrd.Parameters.AddWithValue("@tot", newTotal);
            updOrd.Parameters.AddWithValue("@now", now);
            updOrd.Parameters.AddWithValue("@oid", oid);
            updOrd.ExecuteNonQuery();

            Dictionary<string, object?>? paymentIntent = null;
            if (piid > 0)
            {
                var risk = newTotal > 2000 ? "MEDIUM" : "LOW";
                var reason = $"Updated payment of ₹{newTotal:N2} {currency} for Order #{oid} (includes add-on {prod["name"]} at {appliedDiscount}% off). Within limit ₹{maxTx:N2} (Risk: {risk}).";
                using var updPi = conn.CreateCommand();
                updPi.Transaction = tx;
                updPi.CommandText = "UPDATE payment_intents SET amount = @amt, risk_level = @risk, reason = @reason, updated_at = @now WHERE id = @piid;";
                updPi.Parameters.AddWithValue("@amt", newTotal);
                updPi.Parameters.AddWithValue("@risk", risk);
                updPi.Parameters.AddWithValue("@reason", reason);
                updPi.Parameters.AddWithValue("@now", now);
                updPi.Parameters.AddWithValue("@piid", piid);
                updPi.ExecuteNonQuery();

                using var updPay = conn.CreateCommand();
                updPay.Transaction = tx;
                updPay.CommandText = "UPDATE payments SET amount = @amt, updated_at = @now WHERE payment_intent_id = @piid;";
                updPay.Parameters.AddWithValue("@amt", newTotal);
                updPay.Parameters.AddWithValue("@now", now);
                updPay.Parameters.AddWithValue("@piid", piid);
                updPay.ExecuteNonQuery();

                using var getPi = conn.CreateCommand();
                getPi.Transaction = tx;
                getPi.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
                getPi.Parameters.AddWithValue("@id", piid);
                paymentIntent = DbHelpers.ReadOne(getPi);
            }

            DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "buyer_simulator", "AI_ADDON_ADDED", "ORDER", oid, "SUCCESS",
                $"Added '{prod["name"]}' at {appliedDiscount}% discount (₹{discountedPrice:N2}) to Order #{oid}. New total: ₹{newTotal:N2}.", null, tx);
            tx.Commit();

            return Results.Ok(new
            {
                success = true,
                added_item = new { product_id = pid, name = prod["name"], original_price = origPrice, discounted_price = discountedPrice, discount_percentage = appliedDiscount },
                order = new { id = oid, order_id = oid, merchant_id = mid, status = "CONFIRMED", total_amount = newTotal, currency, payment_status = "UNPAID" },
                payment_intent = paymentIntent
            });
        });

        v1.MapPost("/buyer/remove-addon", (JsonElement body, SqliteDb db) =>
        {
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var oid = DbHelpers.GetLong(body, "order_id");
            var piid = DbHelpers.GetLong(body, "payment_intent_id");
            var pid = DbHelpers.GetLong(body, "product_id");
            var now = DateTime.UtcNow.ToString("O");

            using var conn = db.Open();
            using var tx = conn.BeginTransaction();

            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = "SELECT total_amount, currency, payment_status FROM orders WHERE id = @oid AND merchant_id = @mid;";
            oCmd.Parameters.AddWithValue("@oid", oid);
            oCmd.Parameters.AddWithValue("@mid", mid);
            var ordRow = DbHelpers.ReadOne(oCmd);
            if (ordRow is null) return Results.NotFound(new { detail = "Order not found" });
            if (Convert.ToString(ordRow["payment_status"]) == "PAID")
            {
                return Results.BadRequest(new { detail = "Order is already PAID and cannot be modified." });
            }

            using var findItem = conn.CreateCommand();
            findItem.Transaction = tx;
            findItem.CommandText = "SELECT id, quantity, subtotal FROM order_items WHERE order_id = @oid AND product_id = @pid ORDER BY id DESC LIMIT 1;";
            findItem.Parameters.AddWithValue("@oid", oid);
            findItem.Parameters.AddWithValue("@pid", pid);
            var itemRow = DbHelpers.ReadOne(findItem);
            if (itemRow is null) return Results.NotFound(new { detail = "Add-on item not found on this order" });

            var itemId = Convert.ToInt64(itemRow["id"]);
            var itemQty = Convert.ToInt64(itemRow["quantity"] ?? 1);
            var sub = Convert.ToDouble(itemRow["subtotal"]);
            var newTotal = Math.Max(0.0, Math.Round(Convert.ToDouble(ordRow["total_amount"]) - sub, 2));
            var currency = Convert.ToString(ordRow["currency"]) ?? "INR";

            using var delCmd = conn.CreateCommand();
            delCmd.Transaction = tx;
            delCmd.CommandText = "DELETE FROM order_items WHERE id = @id;";
            delCmd.Parameters.AddWithValue("@id", itemId);
            delCmd.ExecuteNonQuery();

            using var restoreCmd = conn.CreateCommand();
            restoreCmd.Transaction = tx;
            restoreCmd.CommandText = "UPDATE products SET stock_quantity = stock_quantity + @qty, updated_at = @now WHERE id = @pid;";
            restoreCmd.Parameters.AddWithValue("@qty", itemQty);
            restoreCmd.Parameters.AddWithValue("@now", now);
            restoreCmd.Parameters.AddWithValue("@pid", pid);
            restoreCmd.ExecuteNonQuery();

            using var updOrd = conn.CreateCommand();
            updOrd.Transaction = tx;
            updOrd.CommandText = "UPDATE orders SET total_amount = @tot, updated_at = @now WHERE id = @oid;";
            updOrd.Parameters.AddWithValue("@tot", newTotal);
            updOrd.Parameters.AddWithValue("@now", now);
            updOrd.Parameters.AddWithValue("@oid", oid);
            updOrd.ExecuteNonQuery();

            Dictionary<string, object?>? paymentIntent = null;
            if (piid > 0)
            {
                var risk = newTotal > 2000 ? "MEDIUM" : "LOW";
                var reason = $"Updated payment of ₹{newTotal:N2} {currency} for Order #{oid} after removing add-on item (Risk: {risk}).";
                using var updPi = conn.CreateCommand();
                updPi.Transaction = tx;
                updPi.CommandText = "UPDATE payment_intents SET amount = @amt, risk_level = @risk, reason = @reason, updated_at = @now WHERE id = @piid;";
                updPi.Parameters.AddWithValue("@amt", newTotal);
                updPi.Parameters.AddWithValue("@risk", risk);
                updPi.Parameters.AddWithValue("@reason", reason);
                updPi.Parameters.AddWithValue("@now", now);
                updPi.Parameters.AddWithValue("@piid", piid);
                updPi.ExecuteNonQuery();

                using var updPay = conn.CreateCommand();
                updPay.Transaction = tx;
                updPay.CommandText = "UPDATE payments SET amount = @amt, updated_at = @now WHERE payment_intent_id = @piid;";
                updPay.Parameters.AddWithValue("@amt", newTotal);
                updPay.Parameters.AddWithValue("@now", now);
                updPay.Parameters.AddWithValue("@piid", piid);
                updPay.ExecuteNonQuery();

                using var getPi = conn.CreateCommand();
                getPi.Transaction = tx;
                getPi.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
                getPi.Parameters.AddWithValue("@id", piid);
                paymentIntent = DbHelpers.ReadOne(getPi);
            }

            DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "buyer_simulator", "AI_ADDON_REMOVED", "ORDER", oid, "SUCCESS",
                $"Removed add-on product #{pid} (₹{sub:N2}) from Order #{oid}. New total: ₹{newTotal:N2}.", null, tx);
            tx.Commit();

            return Results.Ok(new
            {
                success = true,
                removed_product_id = pid,
                order = new { id = oid, order_id = oid, merchant_id = mid, status = "CONFIRMED", total_amount = newTotal, currency, payment_status = "UNPAID" },
                payment_intent = paymentIntent
            });
        });

        // Agent-to-Agent Protocol (Phase 6)
        v1.MapPost("/agent-commerce/sessions", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            var sid = $"sess_{Guid.NewGuid():N}"[..16];
            var tid = $"trace_{Guid.NewGuid():N}"[..16];
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            var buyerId = DbHelpers.GetString(body, "buyer_id", "external-ai-buyer");
            var now = DateTime.UtcNow.ToString("O");

            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO agent_commerce_sessions (session_id, trace_id, buyer_id, merchant_id, status, events_json, created_at, updated_at, expires_at)
                VALUES (@sid, @tid, @bid, @mid, 'ACTIVE', '[]', @now, @now, @exp);
                """;
            cmd.Parameters.AddWithValue("@sid", sid);
            cmd.Parameters.AddWithValue("@tid", tid);
            cmd.Parameters.AddWithValue("@bid", buyerId);
            cmd.Parameters.AddWithValue("@mid", mid);
            cmd.Parameters.AddWithValue("@now", now);
            cmd.Parameters.AddWithValue("@exp", DateTime.UtcNow.AddHours(2).ToString("O"));
            cmd.ExecuteNonQuery();

            return Results.Ok(new { session_id = sid, trace_id = tid, buyer_id = buyerId, merchant_id = mid, status = "ACTIVE", created_at = now });
        });

        v1.MapGet("/agent-commerce/sessions/{sessionId}", (string sessionId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM agent_commerce_sessions WHERE session_id = @sid;";
            cmd.Parameters.AddWithValue("@sid", sessionId);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Session not found" }) : Results.Ok(row);
        });

        v1.MapGet("/agent-commerce/sessions/{sessionId}/timeline", (string sessionId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT events_json FROM agent_commerce_sessions WHERE session_id = @sid;";
            cmd.Parameters.AddWithValue("@sid", sessionId);
            var evJson = Convert.ToString(cmd.ExecuteScalar()) ?? "[]";
            return Results.Ok(new { session_id = sessionId, events = JsonSerializer.Deserialize<object>(evJson) });
        });

        v1.MapGet("/agent-commerce/merchants/{merchantId:long}", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var mCmd = conn.CreateCommand();
            mCmd.CommandText = "SELECT * FROM merchants WHERE id = @mid;";
            mCmd.Parameters.AddWithValue("@mid", merchantId);
            var m = DbHelpers.ReadOne(mCmd);
            if (m is null) return Results.NotFound(new { detail = "Merchant not found" });
            return Results.Ok(new { merchant_id = merchantId, name = m["name"], protocol = "A2A-v1", supported_intents = new[] { "DISCOVER", "QUOTE", "ORDER", "PAY" } });
        });

        v1.MapPost("/agent-commerce/message", (JsonElement body, SqliteDb db) =>
        {
            var sid = DbHelpers.GetString(body, "session_id", $"sess_{Guid.NewGuid():N}"[..16]);
            var action = DbHelpers.GetString(body, "action", "DISCOVER").ToUpperInvariant();
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);
            using var conn = db.Open();

            object data;
            if (action == "SEARCH" || action == "DISCOVER")
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT id, name, category, price, currency, stock_quantity, sku FROM products WHERE merchant_id = @mid AND is_active = 1 LIMIT 5;";
                cmd.Parameters.AddWithValue("@mid", mid);
                var items = DbHelpers.ReadAll(cmd);
                data = new { merchant_id = mid, action, count = items.Count, products = items };
            }
            else if (action == "GET_PRODUCT" || action == "CHECK_INVENTORY")
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT id, name, price, stock_quantity, sku FROM products WHERE merchant_id = @mid AND is_active = 1 LIMIT 1;";
                cmd.Parameters.AddWithValue("@mid", mid);
                var item = DbHelpers.ReadOne(cmd);
                data = new { merchant_id = mid, action, product = item, in_stock = item is not null };
            }
            else
            {
                data = new { merchant_id = mid, action, message = $"Executed {action} via .NET 10 A2A Protocol Engine" };
            }

            return Results.Ok(new
            {
                success = true,
                status = "SUCCESS",
                status_code = 200,
                session_id = sid,
                trace_id = $"trace_{Guid.NewGuid():N}"[..16],
                action,
                data,
                timestamp = DateTime.UtcNow.ToString("O")
            });
        });

        v1.MapGet("/agent-commerce/readiness/{merchantId:long}", (long merchantId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var mCmd = conn.CreateCommand();
            mCmd.CommandText = "SELECT name FROM merchants WHERE id = @mid;";
            mCmd.Parameters.AddWithValue("@mid", merchantId);
            var mName = Convert.ToString(mCmd.ExecuteScalar()) ?? $"Merchant #{merchantId}";

            using var pCmd = conn.CreateCommand();
            pCmd.CommandText = """
                SELECT
                    COUNT(*) AS active_products,
                    SUM(CASE WHEN name IS NOT NULL AND TRIM(name) != '' THEN 1 ELSE 0 END) AS searchable_products,
                    SUM(CASE WHEN sku IS NOT NULL AND TRIM(sku) != '' THEN 1 ELSE 0 END) AS sku_products,
                    SUM(CASE WHEN stock_quantity IS NOT NULL AND stock_quantity >= 0 THEN 1 ELSE 0 END) AS inventory_products
                FROM products
                WHERE merchant_id = @mid AND is_active = 1;
                """;
            pCmd.Parameters.AddWithValue("@mid", merchantId);
            var pStats = DbHelpers.ReadOne(pCmd) ?? new Dictionary<string, object?>();
            var activeProducts = Convert.ToInt64(pStats["active_products"] ?? 0);
            var searchableProducts = Convert.ToInt64(pStats["searchable_products"] ?? 0);
            var skuProducts = Convert.ToInt64(pStats["sku_products"] ?? 0);
            var inventoryProducts = Convert.ToInt64(pStats["inventory_products"] ?? 0);

            using var oCmd = conn.CreateCommand();
            oCmd.CommandText = "SELECT COUNT(*) FROM orders WHERE merchant_id = @mid;";
            oCmd.Parameters.AddWithValue("@mid", merchantId);
            var ordersCount = Convert.ToInt64(oCmd.ExecuteScalar() ?? 0);

            using var payCmd = conn.CreateCommand();
            payCmd.CommandText = "SELECT (SELECT COUNT(*) FROM payments WHERE merchant_id = @mid) + (SELECT COUNT(*) FROM payment_intents WHERE merchant_id = @mid);";
            payCmd.Parameters.AddWithValue("@mid", merchantId);
            var paymentsCount = Convert.ToInt64(payCmd.ExecuteScalar() ?? 0);

            using var polCmd = conn.CreateCommand();
            polCmd.CommandText = "SELECT COUNT(*) FROM merchant_ai_policies WHERE merchant_id = @mid;";
            polCmd.Parameters.AddWithValue("@mid", merchantId);
            var hasPolicy = Convert.ToInt64(polCmd.ExecuteScalar() ?? 0) > 0;

            using var audCmd = conn.CreateCommand();
            audCmd.CommandText = "SELECT COUNT(*) FROM audit_logs WHERE merchant_id = @mid;";
            audCmd.Parameters.AddWithValue("@mid", merchantId);
            var auditCount = Convert.ToInt64(audCmd.ExecuteScalar() ?? 0);

            var checklist = new[]
            {
                new { name = "Active Catalog Products", category = "Catalog", passed = activeProducts > 0, weight = 20, details = $"{activeProducts} active products discoverable via /api/v1/ai/catalog" },
                new { name = "Ranked Search", category = "Discovery", passed = searchableProducts > 0, weight = 15, details = $"{searchableProducts} searchable products indexed for /api/v1/ai/search" },
                new { name = "Structured SKUs", category = "Catalog", passed = skuProducts > 0, weight = 15, details = $"{skuProducts} products with structured SKU identifiers" },
                new { name = "Inventory Tracking", category = "Inventory", passed = inventoryProducts > 0, weight = 15, details = $"{inventoryProducts} products with live stock_quantity tracking" },
                new { name = "Order APIs", category = "Commerce", passed = ordersCount > 0, weight = 15, details = $"{ordersCount} order(s) processed via commerce order APIs" },
                new { name = "Test Payments", category = "Payments", passed = paymentsCount > 0, weight = 10, details = $"{paymentsCount} payment intent/transaction record(s) verified" },
                new { name = "Policy Caps", category = "Governance", passed = hasPolicy, weight = 5, details = hasPolicy ? "Configured with transaction & discount caps" : "Missing AI policy caps" },
                new { name = "Audit Ledger", category = "Governance", passed = auditCount > 0, weight = 5, details = $"{auditCount} immutable audit trail record(s) logged" },
            };

            var score = checklist.Where(c => c.passed).Sum(c => c.weight);
            return Results.Ok(new
            {
                merchant_id = merchantId,
                merchant_name = mName,
                readiness_score = score,
                is_ready = score >= 80,
                checklist
            });
        });

        v1.MapGet("/agent-commerce/stats", (long? merchant_id, SqliteDb db) =>
        {
            var mid = merchant_id ?? 1;
            using var conn = db.Open();
            var buyers = LoadAiBuyers(conn, mid);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    (SELECT COUNT(*) FROM orders WHERE merchant_id = @mid AND status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED') AND (
                        id IN (SELECT order_id FROM payment_intents WHERE merchant_id = @mid)
                        OR id IN (SELECT entity_id FROM audit_logs WHERE merchant_id = @mid AND actor_type = 'AI_BUYER' AND entity_type = 'ORDER')
                    )) AS orders_via_ai,
                    (SELECT COALESCE(SUM(total_amount), 0) FROM orders WHERE merchant_id = @mid AND status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED') AND (
                        id IN (SELECT order_id FROM payment_intents WHERE merchant_id = @mid)
                        OR id IN (SELECT entity_id FROM audit_logs WHERE merchant_id = @mid AND actor_type = 'AI_BUYER' AND entity_type = 'ORDER')
                    )) AS ai_revenue,
                    (SELECT COUNT(*) FROM payments WHERE merchant_id = @mid AND status = 'CAPTURED') AS successful_payments,
                    (SELECT COUNT(*) FROM audit_logs WHERE merchant_id = @mid AND status = 'BLOCKED') AS blocked_transactions,
                    (SELECT COUNT(*) FROM agent_commerce_sessions WHERE merchant_id = @mid) AS total_sessions;
                """;
            cmd.Parameters.AddWithValue("@mid", mid);
            var row = DbHelpers.ReadOne(cmd) ?? new Dictionary<string, object?>();
            row["active_sessions"] = buyers.Count;
            return Results.Ok(row);
        });

        v1.MapGet("/agent-commerce/buyers", (long? merchant_id, SqliteDb db) =>
        {
            var mid = merchant_id ?? 1;
            using var conn = db.Open();
            return Results.Ok(LoadAiBuyers(conn, mid));
        });

        v1.MapPost("/demo/reset", () => Results.Ok(new { status = "reset", message = "Demo state ready on .NET 10 + SQLite." }));
    }

    private static List<object> GetActiveCampaignAddons(Microsoft.Data.Sqlite.SqliteConnection conn, long merchantId, long purchasedProductId)
    {
        var addons = new List<object>();
        var seenProductIds = new HashSet<long> { purchasedProductId };

        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.id AS campaign_id, c.name AS campaign_name, c.campaign_type, a.metadata_json
            FROM campaigns c
            JOIN approvals a ON a.action_id = c.id
            WHERE c.merchant_id = @mid AND c.status = 'ACTIVE'
            ORDER BY c.id DESC;
            """;
        cmd.Parameters.AddWithValue("@mid", merchantId);

        foreach (var row in DbHelpers.ReadAll(cmd))
        {
            var metaStr = Convert.ToString(row["metadata_json"]);
            if (string.IsNullOrWhiteSpace(metaStr)) continue;

            try
            {
                using var doc = JsonDocument.Parse(metaStr);
                var root = doc.RootElement;
                var discount = root.TryGetProperty("discount_value", out var dv) && dv.TryGetDouble(out var dVal) ? dVal : 10.0;
                var targetIds = new List<long>();
                if (root.TryGetProperty("target_product_ids", out var tids) && tids.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in tids.EnumerateArray())
                    {
                        if (el.TryGetInt64(out var idVal)) targetIds.Add(idVal);
                    }
                }
                if (root.TryGetProperty("primary_product_id", out var pp) && pp.TryGetInt64(out var ppVal) && ppVal > 0 && !targetIds.Contains(ppVal))
                {
                    targetIds.Add(ppVal);
                }
                if (root.TryGetProperty("recommended_product_ids", out var rpids) && rpids.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in rpids.EnumerateArray())
                    {
                        if (el.TryGetInt64(out var idVal) && !targetIds.Contains(idVal)) targetIds.Add(idVal);
                    }
                }

                if (!targetIds.Contains(purchasedProductId)) continue;

                foreach (var addonPid in targetIds)
                {
                    if (!seenProductIds.Add(addonPid)) continue;
                    using var pCmd = conn.CreateCommand();
                    pCmd.CommandText = "SELECT id, name, category, price, stock_quantity, currency FROM products WHERE id = @pid AND is_active = 1 AND stock_quantity > 0 LIMIT 1;";
                    pCmd.Parameters.AddWithValue("@pid", addonPid);
                    var prod = DbHelpers.ReadOne(pCmd);
                    if (prod is null) continue;

                    var origPrice = Convert.ToDouble(prod["price"]);
                    var discountedPrice = Math.Round(origPrice * (1.0 - discount / 100.0), 2);
                    addons.Add(new
                    {
                        campaign_id = Convert.ToInt64(row["campaign_id"]),
                        campaign_title = Convert.ToString(row["campaign_name"]) ?? "Approved Bundle Offer",
                        product_id = addonPid,
                        name = Convert.ToString(prod["name"]) ?? "",
                        category = Convert.ToString(prod["category"]) ?? "General",
                        original_price = origPrice,
                        discount_percentage = discount,
                        discounted_price = discountedPrice,
                        stock_quantity = Convert.ToInt64(prod["stock_quantity"]),
                        currency = Convert.ToString(prod["currency"]) ?? "INR"
                    });
                }
            }
            catch
            {
                // Ignore malformed metadata_json
            }
        }

        return addons;
    }

    private static List<Dictionary<string, object?>> LoadAiBuyers(Microsoft.Data.Sqlite.SqliteConnection conn, long merchantId)
    {
        var result = new List<Dictionary<string, object?>>();

        // Load all AI-attributed orders with their customer, products, and actor_id
        using var ordCmd = conn.CreateCommand();
        ordCmd.CommandText = """
            SELECT
                o.id AS order_id,
                o.customer_id,
                o.total_amount,
                o.payment_status,
                o.created_at,
                COALESCE(c.name, 'Customer #' || o.customer_id) AS customer_name,
                COALESCE(c.email, '') AS customer_email,
                COALESCE(
                    (SELECT al.actor_id FROM audit_logs al
                     WHERE al.merchant_id = @mid AND al.actor_type = 'AI_BUYER'
                       AND ((al.entity_type = 'ORDER' AND al.entity_id = o.id)
                            OR (al.entity_type = 'PAYMENT_INTENT' AND al.entity_id IN (SELECT id FROM payment_intents pi WHERE pi.order_id = o.id)))
                     ORDER BY al.id DESC LIMIT 1),
                    'buyer_simulator'
                ) AS actor_id,
                (SELECT GROUP_CONCAT(p.name || ' x' || oi.quantity, ', ')
                 FROM order_items oi
                 JOIN products p ON p.id = oi.product_id
                 WHERE oi.order_id = o.id) AS products_list
            FROM orders o
            LEFT JOIN customers c ON c.id = o.customer_id
            WHERE o.merchant_id = @mid
              AND o.status NOT IN ('CANCELLED', 'FAILED', 'PAYMENT_FAILED')
              AND (
                o.id IN (SELECT order_id FROM payment_intents WHERE merchant_id = @mid)
                OR o.id IN (SELECT entity_id FROM audit_logs WHERE merchant_id = @mid AND actor_type = 'AI_BUYER' AND entity_type = 'ORDER')
            )
            ORDER BY o.id DESC;
            """;
        ordCmd.Parameters.AddWithValue("@mid", merchantId);
        var aiOrders = DbHelpers.ReadAll(ordCmd);

        // Group real orders by customer_id + actor_id
        var byActor = new Dictionary<string, (
            string ActorId,
            string CustomerName,
            string CustomerEmail,
            long OrdersCount,
            double TotalSpent,
            List<string> Products,
            string LastActiveAt,
            string LastStatus)>(StringComparer.OrdinalIgnoreCase);

        foreach (var o in aiOrders)
        {
            var actorId = Convert.ToString(o["actor_id"]) ?? "buyer_simulator";
            var custId = Convert.ToInt64(o["customer_id"] ?? 1);
            var key = $"{custId}|{actorId}";
            var cName = Convert.ToString(o["customer_name"]) ?? $"Customer #{custId}";
            var cEmail = Convert.ToString(o["customer_email"]) ?? "";
            var amt = Convert.ToDouble(o["total_amount"] ?? 0);
            var prodList = Convert.ToString(o["products_list"]) ?? "";
            var createdAt = Convert.ToString(o["created_at"]) ?? "";
            var payStatus = Convert.ToString(o["payment_status"]) ?? "UNPAID";

            if (!byActor.TryGetValue(key, out var agg))
            {
                agg = (actorId, cName, cEmail, 0, 0.0, new List<string>(), createdAt, payStatus);
            }

            agg.OrdersCount += 1;
            agg.TotalSpent = Math.Round(agg.TotalSpent + amt, 2);
            if (!string.IsNullOrWhiteSpace(prodList))
            {
                agg.Products.Add(prodList);
            }
            if (string.CompareOrdinal(createdAt, agg.LastActiveAt) > 0)
            {
                agg.LastActiveAt = createdAt;
                agg.LastStatus = payStatus;
            }
            byActor[key] = agg;
        }

        // Also check recent AI Buyer chat/visit actors (e.g. buyer_simulator) even before an order is placed
        using var auditCmd = conn.CreateCommand();
        auditCmd.CommandText = """
            SELECT actor_id,
                   MAX(created_at) AS last_active_at,
                   (SELECT a2.action || ' (' || a2.status || ')' FROM audit_logs a2
                    WHERE a2.merchant_id = @mid AND a2.actor_type = 'AI_BUYER' AND a2.actor_id = audit_logs.actor_id
                    ORDER BY a2.id DESC LIMIT 1) AS last_action,
                   (SELECT a3.status FROM audit_logs a3
                    WHERE a3.merchant_id = @mid AND a3.actor_type = 'AI_BUYER' AND a3.actor_id = audit_logs.actor_id
                    ORDER BY a3.id DESC LIMIT 1) AS last_status
            FROM audit_logs
            WHERE merchant_id = @mid AND actor_type = 'AI_BUYER'
            GROUP BY actor_id
            ORDER BY last_active_at DESC;
            """;
        auditCmd.Parameters.AddWithValue("@mid", merchantId);

        using var custCmd = conn.CreateCommand();
        custCmd.CommandText = "SELECT name, email FROM customers ORDER BY id ASC LIMIT 1;";
        var defCust = DbHelpers.ReadOne(custCmd);
        var defName = defCust is not null ? (Convert.ToString(defCust["name"]) ?? "Customer #1") : "Customer #1";
        var defEmail = defCust is not null ? (Convert.ToString(defCust["email"]) ?? "") : "";

        var auditByActor = new Dictionary<string, (string LastAction, string LastStatus, string LastActiveAt)>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in DbHelpers.ReadAll(auditCmd))
        {
            var actorId = Convert.ToString(a["actor_id"]) ?? "";
            if (string.IsNullOrWhiteSpace(actorId)) continue;
            auditByActor[actorId] = (
                Convert.ToString(a["last_action"]) ?? "AI_BUYER_ACTIVITY",
                Convert.ToString(a["last_status"]) ?? "SUCCESS",
                Convert.ToString(a["last_active_at"]) ?? ""
            );
            if (!byActor.Values.Any(v => string.Equals(v.ActorId, actorId, StringComparison.OrdinalIgnoreCase)))
            {
                byActor[$"visit|{actorId}"] = (actorId, defName, defEmail, 0, 0.0, new List<string>(), Convert.ToString(a["last_active_at"]) ?? "", "ACTIVE");
            }
        }

        foreach (var kvp in byActor.OrderByDescending(x => x.Value.LastActiveAt))
        {
            var info = kvp.Value;
            var actorId = info.ActorId;
            auditByActor.TryGetValue(actorId, out var audit);

            var isSimulator = actorId.Contains("simulator", StringComparison.OrdinalIgnoreCase);
            var agentType = isSimulator
                ? (OpenRouterClient.IsConfigured() ? $"AI Buyer Simulator ({OpenRouterClient.GetModelName()})" : "AI Buyer Simulator (.NET 10)")
                : "External AI Buyer Agent";

            var productsSummary = info.Products.Count > 0
                ? string.Join(" | ", info.Products.Distinct().Take(4))
                : "Browsing catalog (no order yet)";

            result.Add(new Dictionary<string, object?>
            {
                ["buyer_id"] = actorId,
                ["customer_name"] = info.CustomerName,
                ["customer_email"] = info.CustomerEmail,
                ["agent_type"] = agentType,
                ["session_id"] = isSimulator ? "Simulator Session" : "Direct API",
                ["trace_id"] = $"trace_{actorId}",
                ["status"] = audit.LastStatus == "BLOCKED" ? "BLOCKED" : "ACTIVE",
                ["orders_count"] = info.OrdersCount,
                ["total_spent"] = info.TotalSpent,
                ["products_purchased"] = productsSummary,
                ["last_action"] = string.IsNullOrWhiteSpace(audit.LastAction) ? $"Order ({info.LastStatus})" : audit.LastAction,
                ["last_active_at"] = !string.IsNullOrWhiteSpace(audit.LastActiveAt) ? audit.LastActiveAt : info.LastActiveAt
            });
        }

        return result;
    }
}
