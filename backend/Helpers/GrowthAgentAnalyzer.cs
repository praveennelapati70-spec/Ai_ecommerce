using System.Text.Json;
using Microsoft.Data.Sqlite;
using MerchantCommerceApi.Data;

namespace MerchantCommerceApi.Helpers;

public static class GrowthAgentAnalyzer
{
    private sealed record ProductStat(
        long Id,
        string Name,
        double Price,
        long StockQuantity,
        string Category,
        long UnitsSold,
        double Revenue);

    private sealed record CoPurchasePair(
        long ProductAId,
        string ProductAName,
        double ProductAPrice,
        long ProductBId,
        string ProductBName,
        double ProductBPrice,
        long PairCount);

    public static async Task<object> AnalyzeAsync(SqliteDb db, long merchantId)
    {
        var (products, pairs, totalOrders, totalRevenue, maxDiscount) = LoadStoreSnapshot(db, merchantId);
        if (products.Count > 0 && OpenRouterClient.IsConfigured())
        {
            var snapshotJson = BuildSnapshotJson(products, pairs, totalOrders, totalRevenue, maxDiscount);
            var sys = """
                You are an AI Merchant Growth Agent for an e-commerce store.
                Analyze the provided store snapshot (products with prices, stock, units_sold, revenue, co-purchase pairs, and policy limits) and return ONLY valid JSON:
                {
                  "summary": "2-3 sentence executive summary citing real numbers and product names from the snapshot.",
                  "opportunities": [
                    {
                      "type": "BUNDLE" | "SLOW_MOVING_PRODUCT" | "UPSELL",
                      "title": "Short title",
                      "description": "Actionable recommendation",
                      "fact_statement": "Ground truth database fact with exact numbers",
                      "ai_interpretation": "Why this lifts revenue or clears slow stock",
                      "confidence": 0.90,
                      "estimated_revenue_impact": 12000,
                      "primary_product_id": 1,
                      "recommended_product_ids": [2]
                    }
                  ]
                }
                Only use product IDs that exist in the snapshot. Suggest 2-3 high-impact opportunities.
                """;
            var doc = await OpenRouterClient.CompleteJsonAsync(sys, $"Store Snapshot:\n{snapshotJson}");
            if (doc is not null)
            {
                using (doc)
                {
                    var root = doc.RootElement;
                    var summary = root.TryGetProperty("summary", out var sEl) ? sEl.GetString() : null;
                    var opps = HydrateOpportunities(root, products);
                    if (!string.IsNullOrWhiteSpace(summary) && opps.Count > 0)
                    {
                        return new
                        {
                            summary,
                            opportunities = opps,
                            proposals = Array.Empty<object>(),
                            provider_used = $"OpenRouter ({OpenRouterClient.GetModelName()})",
                            is_fallback_mode = false
                        };
                    }
                }
            }
        }

        return Analyze(db, merchantId);
    }

    public static async Task<object> ChatAsync(SqliteDb db, long merchantId, string message)
    {
        var (products, pairs, totalOrders, totalRevenue, maxDiscount) = LoadStoreSnapshot(db, merchantId);
        if (products.Count > 0 && OpenRouterClient.IsConfigured())
        {
            var snapshotJson = BuildSnapshotJson(products, pairs, totalOrders, totalRevenue, maxDiscount);
            var sys = """
                You are an AI Merchant Growth Agent. Answer the merchant's prompt using ONLY the real store snapshot provided.
                If a product has heavy stock / low sales and another sells well, explicitly recommend bundling them (e.g. 10% discount) so the AI Buyer can offer the slow-moving item as an add-on.
                Return ONLY valid JSON:
                {
                  "response": "Detailed markdown response directly answering the prompt with real product names, prices, stock, and sales numbers.",
                  "opportunities": [
                    {
                      "type": "BUNDLE" | "SLOW_MOVING_PRODUCT" | "UPSELL",
                      "title": "Short title",
                      "description": "Actionable recommendation",
                      "fact_statement": "Ground truth database fact",
                      "ai_interpretation": "Strategic reasoning",
                      "confidence": 0.90,
                      "estimated_revenue_impact": 10000,
                      "primary_product_id": 1,
                      "recommended_product_ids": [2]
                    }
                  ]
                }
                Only use product IDs that exist in the snapshot. Keep discounts within max_discount_percentage.
                """;
            var doc = await OpenRouterClient.CompleteJsonAsync(sys, $"Store Snapshot:\n{snapshotJson}\n\nMerchant Prompt: {message}");
            if (doc is not null)
            {
                using (doc)
                {
                    var root = doc.RootElement;
                    var resp = root.TryGetProperty("response", out var rEl) ? rEl.GetString() : null;
                    var opps = HydrateOpportunities(root, products);
                    if (!string.IsNullOrWhiteSpace(resp))
                    {
                        return new
                        {
                            response = resp,
                            opportunities = opps,
                            proposals = Array.Empty<object>(),
                            provider_used = $"OpenRouter ({OpenRouterClient.GetModelName()})",
                            is_fallback_mode = false
                        };
                    }
                }
            }
        }

        return Chat(db, merchantId, message);
    }

    private static string BuildSnapshotJson(
        List<ProductStat> products,
        List<CoPurchasePair> pairs,
        long totalOrders,
        double totalRevenue,
        double maxDiscount)
    {
        return JsonSerializer.Serialize(new
        {
            total_orders = totalOrders,
            total_revenue = totalRevenue,
            max_discount_percentage = maxDiscount,
            products = products.Select(p => new
            {
                id = p.Id,
                name = p.Name,
                category = p.Category,
                price = p.Price,
                stock_quantity = p.StockQuantity,
                units_sold = p.UnitsSold,
                revenue = p.Revenue
            }),
            co_purchase_pairs = pairs.Select(p => new
            {
                product_a_id = p.ProductAId,
                product_a_name = p.ProductAName,
                product_b_id = p.ProductBId,
                product_b_name = p.ProductBName,
                pair_count = p.PairCount
            })
        });
    }

    private static List<object> HydrateOpportunities(JsonElement root, List<ProductStat> products)
    {
        var result = new List<object>();
        if (!root.TryGetProperty("opportunities", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return result;

        var byId = products.ToDictionary(p => p.Id);
        int idx = 0;
        foreach (var item in arr.EnumerateArray())
        {
            idx++;
            if (!item.TryGetProperty("primary_product_id", out var ppEl) || !ppEl.TryGetInt64(out var primaryId) || !byId.TryGetValue(primaryId, out var primary))
                continue;

            var recIds = new List<long>();
            var recNames = new List<string>();
            if (item.TryGetProperty("recommended_product_ids", out var rpEl) && rpEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rpEl.EnumerateArray())
                {
                    if (r.TryGetInt64(out var rid) && rid != primaryId && byId.TryGetValue(rid, out var recProd))
                    {
                        recIds.Add(rid);
                        recNames.Add(recProd.Name);
                    }
                }
            }

            var type = item.TryGetProperty("type", out var tEl) ? (tEl.GetString() ?? "BUNDLE") : "BUNDLE";
            var title = item.TryGetProperty("title", out var tiEl) ? (tiEl.GetString() ?? $"Growth Action: {primary.Name}") : $"Growth Action: {primary.Name}";
            var desc = item.TryGetProperty("description", out var dEl) ? (dEl.GetString() ?? "") : "";
            var fact = item.TryGetProperty("fact_statement", out var fEl) ? (fEl.GetString() ?? "") : "";
            var interp = item.TryGetProperty("ai_interpretation", out var iEl) ? (iEl.GetString() ?? "") : "";
            var conf = item.TryGetProperty("confidence", out var cEl) && cEl.TryGetDouble(out var cVal) ? cVal : 0.88;
            var impact = item.TryGetProperty("estimated_revenue_impact", out var eEl) && eEl.TryGetDouble(out var eVal) ? eVal : primary.Price * 5;

            result.Add(new
            {
                id = $"opp-llm-{idx}-{Random.Shared.Next(100, 999)}",
                type,
                title,
                description = desc,
                fact_statement = fact,
                ai_interpretation = interp,
                confidence = conf,
                confidence_score = conf,
                estimated_revenue_impact = impact,
                primary_product_id = primary.Id,
                primary_product_name = primary.Name,
                recommended_product_ids = recIds.ToArray(),
                recommended_product_names = recNames.ToArray()
            });
        }

        return result;
    }

    public static object Analyze(SqliteDb db, long merchantId)
    {
        var (products, pairs, totalOrders, totalRevenue, maxDiscount) = LoadStoreSnapshot(db, merchantId);
        var opportunities = BuildCoreOpportunities(products, pairs, maxDiscount);
        var aov = totalOrders > 0 ? totalRevenue / totalOrders : 0;

        var topSeller = products.OrderByDescending(p => p.UnitsSold).ThenByDescending(p => p.Revenue).FirstOrDefault();
        var slowMover = products.OrderBy(p => p.UnitsSold).ThenByDescending(p => p.StockQuantity).FirstOrDefault();

        var summary = products.Count == 0
            ? $"No active products found for Merchant #{merchantId}."
            : $"Analyzed {products.Count} active products across {totalOrders} orders (Total Revenue: ₹{totalRevenue:N0}, AOV: ₹{aov:N0}). " +
              (topSeller is not null ? $"Top seller: {topSeller.Name} ({topSeller.UnitsSold} units sold). " : "") +
              (slowMover is not null ? $"Slowest mover: {slowMover.Name} ({slowMover.StockQuantity} in stock, {slowMover.UnitsSold} sold). " : "") +
              $"Identified {opportunities.Count} policy-compliant growth opportunities (max discount cap: {maxDiscount}%).";

        return new
        {
            summary,
            opportunities,
            proposals = Array.Empty<object>(),
            provider_used = ".NET 10 Store Intelligence Engine",
            is_fallback_mode = false
        };
    }

    public static object Chat(SqliteDb db, long merchantId, string message)
    {
        var (products, pairs, totalOrders, totalRevenue, maxDiscount) = LoadStoreSnapshot(db, merchantId);
        if (products.Count == 0)
        {
            return new
            {
                response = $"No active products were found in the catalog for Merchant #{merchantId}. Add products first so I can analyze them.",
                opportunities = Array.Empty<object>(),
                proposals = Array.Empty<object>(),
                provider_used = ".NET 10 Store Intelligence Engine",
                is_fallback_mode = false
            };
        }

        var lower = (message ?? "").ToLowerInvariant();
        var matchedProducts = FindMentionedProducts(products, lower);
        var aov = totalOrders > 0 ? totalRevenue / totalOrders : 0;

        // Intent 1: Slow-moving / inventory / stock clearance (also handles fast+slow cross-sell if 2 products mentioned or bundle/discount mentioned)
        if (ContainsAny(lower, "slow", "inventory", "stock", "clear", "excess", "dead", "overstock"))
        {
            var slowList = products
                .OrderBy(p => p.UnitsSold)
                .ThenByDescending(p => p.StockQuantity)
                .Take(3)
                .ToList();

            var topSlow = matchedProducts.FirstOrDefault(p => p.StockQuantity > 0 && slowList.Any(s => s.Id == p.Id))
                ?? slowList[0];
            var fastMover = matchedProducts.FirstOrDefault(p => p.Id != topSlow.Id)
                ?? products.Where(p => p.Id != topSlow.Id).OrderByDescending(p => p.UnitsSold).ThenBy(p => p.StockQuantity).FirstOrDefault();

            var discount = Math.Min(10.0, maxDiscount);
            var opps = new List<object>();

            if (fastMover is not null)
            {
                opps.Add(CreateBundleOpportunity(fastMover, topSlow, 0, discount, "opp-chat-fast-slow-1"));
            }
            opps.Add(CreateSlowMovingOpportunity(topSlow, Math.Min(12.0, maxDiscount), "opp-chat-slow-1"));

            var lines = string.Join("\n", slowList.Select((p, idx) =>
                $"{idx + 1}. **{p.Name}** ({p.Category}) — ₹{p.Price:N0} | Stock: {p.StockQuantity} units | Sold: {p.UnitsSold} units"));

            var crossSellNote = fastMover is not null
                ? $"\n\n🚀 **Smart Cross-Sell Strategy**: **{fastMover.Name}** is moving well ({fastMover.UnitsSold} sold), while **{topSlow.Name}** has heavy stock ({topSlow.StockQuantity} units, {topSlow.UnitsSold} sold). Bundle **{fastMover.Name} + {topSlow.Name}** at **{discount}% off**—once you approve it, the AI Buyer will automatically offer **{topSlow.Name}** as an add-on whenever someone buys **{fastMover.Name}**!"
                : $"\n\n💡 I recommend launching a targeted {discount}% promotion (within your {maxDiscount}% safety cap) on **{topSlow.Name}** to accelerate turnover.";

            return new
            {
                response = $"📊 **Slow-Moving Inventory Analysis ({products.Count} active SKUs)**\n\nLowest-velocity products with highest available stock:\n{lines}{crossSellNote}",
                opportunities = opps,
                proposals = Array.Empty<object>(),
                provider_used = ".NET 10 Store Intelligence Engine",
                is_fallback_mode = false
            };
        }

        // Intent 2: Co-purchase / bought together / bundle
        if (ContainsAny(lower, "bundle", "together", "pair", "combine", "cross-sell", "cross sell"))
        {
            ProductStat? first = matchedProducts.FirstOrDefault();
            ProductStat? second = matchedProducts.Skip(1).FirstOrDefault();

            if (first is not null && second is null)
            {
                var pair = pairs.FirstOrDefault(p => p.ProductAId == first.Id || p.ProductBId == first.Id);
                if (pair is not null)
                {
                    var otherId = pair.ProductAId == first.Id ? pair.ProductBId : pair.ProductAId;
                    second = products.FirstOrDefault(p => p.Id == otherId);
                }
                second ??= products.FirstOrDefault(p => p.Id != first.Id);
            }
            else if (first is null)
            {
                var topPair = pairs.FirstOrDefault();
                if (topPair is not null)
                {
                    first = products.FirstOrDefault(p => p.Id == topPair.ProductAId);
                    second = products.FirstOrDefault(p => p.Id == topPair.ProductBId);
                }
                first ??= products.OrderByDescending(p => p.UnitsSold).ThenBy(p => p.StockQuantity).First();
                second ??= products
                    .Where(p => p.Id != first.Id)
                    .OrderBy(p => p.UnitsSold)
                    .ThenByDescending(p => p.StockQuantity)
                    .FirstOrDefault();
            }

            var opps = new List<object>();
            string detail;
            if (first is not null && second is not null)
            {
                var pairMatch = pairs.FirstOrDefault(p =>
                    (p.ProductAId == first.Id && p.ProductBId == second.Id) ||
                    (p.ProductAId == second.Id && p.ProductBId == first.Id));
                var discount = Math.Min(10.0, maxDiscount);
                var combined = first.Price + second.Price;
                var discounted = combined * (1.0 - discount / 100.0);

                opps.Add(CreateBundleOpportunity(first, second, pairMatch?.PairCount ?? 0, discount, "opp-chat-bundle-1"));
                detail =
                    $"🤝 **Bundle & Co-Purchase Recommendation**\n\n" +
                    $"• **Primary**: {first.Name} (₹{first.Price:N0}, {first.StockQuantity} in stock, {first.UnitsSold} sold)\n" +
                    $"• **Paired Item**: {second.Name} (₹{second.Price:N0}, {second.StockQuantity} in stock, {second.UnitsSold} sold)\n" +
                    $"• **Combined Price**: ₹{combined:N0} → **Bundle Price ({discount}% off)**: ₹{discounted:N0}\n" +
                    (pairMatch is not null ? $"• **Observed Co-Purchases**: {pairMatch.PairCount} orders contained both items.\n" : "") +
                    $"\nClick **Review** or **Propose Campaign** below to submit this bundle to your Approvals Queue.";
            }
            else
            {
                opps.Add(CreateSlowMovingOpportunity(first!, Math.Min(10.0, maxDiscount), "opp-chat-single-1"));
                detail = $"Only 1 active product (**{first!.Name}**, ₹{first.Price:N0}) is available, so I prepared a single-item promotion instead.";
            }

            return new
            {
                response = detail,
                opportunities = opps,
                proposals = Array.Empty<object>(),
                provider_used = ".NET 10 Store Intelligence Engine",
                is_fallback_mode = false
            };
        }

        // Intent 3: Upsell or specific product inquiry
        if (ContainsAny(lower, "upsell", "upgrade", "higher") || matchedProducts.Count > 0)
        {
            var focus = matchedProducts.FirstOrDefault() ?? products.OrderByDescending(p => p.UnitsSold).First();
            var higherPriced = products
                .Where(p => p.Id != focus.Id && p.Price > focus.Price)
                .OrderBy(p => p.Price)
                .FirstOrDefault()
                ?? products.Where(p => p.Id != focus.Id).OrderByDescending(p => p.Price).FirstOrDefault();

            var opps = new List<object>();
            if (higherPriced is not null)
            {
                opps.Add(CreateUpsellOpportunity(focus, higherPriced, Math.Min(10.0, maxDiscount), "opp-chat-upsell-1"));
            }
            else
            {
                opps.Add(CreateSlowMovingOpportunity(focus, Math.Min(10.0, maxDiscount), "opp-chat-focus-1"));
            }

            var catalogMatches = (matchedProducts.Count > 0 ? matchedProducts : new List<ProductStat> { focus })
                .Select(p => $"• **{p.Name}** ({p.Category}) — ₹{p.Price:N0} | Stock: {p.StockQuantity} | Sold: {p.UnitsSold} (₹{p.Revenue:N0})");

            var responseText =
                $"🔍 **Product & Upsell Analysis**\n\n{string.Join("\n", catalogMatches)}\n\n" +
                (higherPriced is not null
                    ? $"📈 **Upsell Opportunity**: Customers viewing **{focus.Name}** (₹{focus.Price:N0}) can be upgraded or paired with **{higherPriced.Name}** (₹{higherPriced.Price:N0}) for +₹{Math.Max(0, higherPriced.Price - focus.Price):N0} order value uplift."
                    : "You can propose a promotional campaign on this product below.");

            return new
            {
                response = responseText,
                opportunities = opps,
                proposals = Array.Empty<object>(),
                provider_used = ".NET 10 Store Intelligence Engine",
                is_fallback_mode = false
            };
        }

        // Intent 4: Revenue / sales / catalog overview / general store questions
        var topProducts = products.OrderByDescending(p => p.Revenue).ThenByDescending(p => p.UnitsSold).Take(4).ToList();
        var lowStock = products.Where(p => p.StockQuantity <= 5).ToList();
        var coreOpps = BuildCoreOpportunities(products, pairs, maxDiscount);

        var topLines = string.Join("\n", topProducts.Select((p, idx) =>
            $"{idx + 1}. **{p.Name}** ({p.Category}) — ₹{p.Price:N0} | Sold: {p.UnitsSold} | Stock: {p.StockQuantity}"));
        var lowStockNote = lowStock.Count > 0
            ? $"\n\n⚠️ **Low Stock Alert**: {string.Join(", ", lowStock.Select(p => $"{p.Name} ({p.StockQuantity} left)"))}"
            : "";

        return new
        {
            response =
                $"📈 **Store Performance & Catalog Insights**\n\n" +
                $"• **Active Products**: {products.Count} SKUs\n" +
                $"• **Total Orders**: {totalOrders} | **Total Revenue**: ₹{totalRevenue:N0} | **AOV**: ₹{aov:N0}\n" +
                $"• **Safety Policy Cap**: Max {maxDiscount}% discount\n\n" +
                $"**Top Catalog Items:**\n{topLines}{lowStockNote}\n\n" +
                $"I generated {coreOpps.Count} actionable growth opportunities below based on your live database.",
            opportunities = coreOpps,
            proposals = Array.Empty<object>(),
            provider_used = ".NET 10 Store Intelligence Engine",
            is_fallback_mode = false
        };
    }

    private static (List<ProductStat> Products, List<CoPurchasePair> Pairs, long TotalOrders, double TotalRevenue, double MaxDiscount) LoadStoreSnapshot(
        SqliteDb db,
        long merchantId)
    {
        using var conn = db.Open();

        using var pCmd = conn.CreateCommand();
        pCmd.CommandText = """
            SELECT
                p.id,
                p.name,
                p.price,
                p.stock_quantity,
                COALESCE(p.category, 'General') AS category,
                COALESCE(SUM(oi.quantity), 0) AS units_sold,
                COALESCE(SUM(oi.subtotal), 0) AS revenue
            FROM products p
            LEFT JOIN order_items oi ON oi.product_id = p.id
            LEFT JOIN orders o ON o.id = oi.order_id AND o.merchant_id = p.merchant_id
            WHERE p.merchant_id = @mid AND p.is_active = 1
            GROUP BY p.id, p.name, p.price, p.stock_quantity, p.category
            ORDER BY p.id ASC;
            """;
        pCmd.Parameters.AddWithValue("@mid", merchantId);
        var products = DbHelpers.ReadAll(pCmd)
            .Select(r => new ProductStat(
                Convert.ToInt64(r["id"]),
                Convert.ToString(r["name"]) ?? "Product",
                Convert.ToDouble(r["price"]),
                Convert.ToInt64(r["stock_quantity"]),
                Convert.ToString(r["category"]) ?? "General",
                Convert.ToInt64(r["units_sold"]),
                Convert.ToDouble(r["revenue"])
            ))
            .ToList();

        using var pairCmd = conn.CreateCommand();
        pairCmd.CommandText = """
            SELECT
                a.product_id AS product_a_id,
                pa.name AS product_a_name,
                pa.price AS product_a_price,
                b.product_id AS product_b_id,
                pb.name AS product_b_name,
                pb.price AS product_b_price,
                COUNT(*) AS pair_count
            FROM order_items a
            JOIN order_items b ON a.order_id = b.order_id AND a.product_id < b.product_id
            JOIN orders o ON o.id = a.order_id
            JOIN products pa ON pa.id = a.product_id AND pa.is_active = 1
            JOIN products pb ON pb.id = b.product_id AND pb.is_active = 1
            WHERE o.merchant_id = @mid
            GROUP BY a.product_id, pa.name, pa.price, b.product_id, pb.name, pb.price
            ORDER BY pair_count DESC
            LIMIT 5;
            """;
        pairCmd.Parameters.AddWithValue("@mid", merchantId);
        var pairs = DbHelpers.ReadAll(pairCmd)
            .Select(r => new CoPurchasePair(
                Convert.ToInt64(r["product_a_id"]),
                Convert.ToString(r["product_a_name"]) ?? "",
                Convert.ToDouble(r["product_a_price"]),
                Convert.ToInt64(r["product_b_id"]),
                Convert.ToString(r["product_b_name"]) ?? "",
                Convert.ToDouble(r["product_b_price"]),
                Convert.ToInt64(r["pair_count"])
            ))
            .ToList();

        using var ordCmd = conn.CreateCommand();
        ordCmd.CommandText = "SELECT COUNT(*) AS cnt, COALESCE(SUM(total_amount), 0) AS rev FROM orders WHERE merchant_id = @mid;";
        ordCmd.Parameters.AddWithValue("@mid", merchantId);
        var ordRow = DbHelpers.ReadOne(ordCmd);
        var totalOrders = ordRow is not null ? Convert.ToInt64(ordRow["cnt"]) : 0;
        var totalRevenue = ordRow is not null ? Convert.ToDouble(ordRow["rev"]) : 0.0;

        using var polCmd = conn.CreateCommand();
        polCmd.CommandText = "SELECT max_discount_percentage FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
        polCmd.Parameters.AddWithValue("@mid", merchantId);
        var maxDiscObj = polCmd.ExecuteScalar();
        var maxDiscount = maxDiscObj is null ? 20.0 : Convert.ToDouble(maxDiscObj);

        return (products, pairs, totalOrders, totalRevenue, maxDiscount);
    }

    private static List<object> BuildCoreOpportunities(List<ProductStat> products, List<CoPurchasePair> pairs, double maxDiscount)
    {
        var list = new List<object>();
        if (products.Count == 0) return list;

        var discount10 = Math.Min(10.0, maxDiscount);
        var discount12 = Math.Min(12.0, maxDiscount);

        if (pairs.Count > 0)
        {
            var topPair = pairs[0];
            var pA = products.First(p => p.Id == topPair.ProductAId);
            var pB = products.First(p => p.Id == topPair.ProductBId);
            list.Add(CreateBundleOpportunity(pA, pB, topPair.PairCount, discount10, "opp-bundle-1"));
        }
        else if (products.Count >= 2)
        {
            var sorted = products.OrderByDescending(p => p.UnitsSold).ThenBy(p => p.Id).ToList();
            list.Add(CreateBundleOpportunity(sorted[0], sorted[1], 0, discount10, "opp-bundle-1"));
        }

        var slow = products.OrderBy(p => p.UnitsSold).ThenByDescending(p => p.StockQuantity).FirstOrDefault();
        if (slow is not null)
        {
            list.Add(CreateSlowMovingOpportunity(slow, discount12, "opp-slow-1"));
        }

        return list;
    }

    private static object CreateBundleOpportunity(ProductStat primary, ProductStat secondary, long pairCount, double discountPct, string id)
    {
        var combined = primary.Price + secondary.Price;
        var impact = Math.Round(combined * 10 * (1.0 - discountPct / 100.0), 0);
        var fact = pairCount > 0
            ? $"{primary.Name} (₹{primary.Price:N0}) and {secondary.Name} (₹{secondary.Price:N0}) were co-purchased together in {pairCount} order(s)."
            : $"{primary.Name} (₹{primary.Price:N0}, {primary.UnitsSold} sold) and {secondary.Name} (₹{secondary.Price:N0}, {secondary.UnitsSold} sold) are active complementary items in your catalog.";

        return new
        {
            id,
            type = "BUNDLE",
            title = $"Bundle {primary.Name} + {secondary.Name}",
            description = $"Offer a {discountPct}% bundle discount on {primary.Name} + {secondary.Name} (Combined: ₹{combined:N0}).",
            fact_statement = fact,
            ai_interpretation = $"Bundling these items at {discountPct}% off lifts average order value while staying below your discount policy cap.",
            confidence = pairCount > 0 ? 0.93 : 0.85,
            confidence_score = pairCount > 0 ? 0.93 : 0.85,
            estimated_revenue_impact = impact,
            primary_product_id = primary.Id,
            primary_product_name = primary.Name,
            recommended_product_ids = new[] { secondary.Id },
            recommended_product_names = new[] { secondary.Name }
        };
    }

    private static object CreateSlowMovingOpportunity(ProductStat slow, double discountPct, string id)
    {
        var impact = Math.Round(slow.Price * Math.Min(slow.StockQuantity, 10) * (1.0 - discountPct / 100.0), 0);
        return new
        {
            id,
            type = "SLOW_MOVING_PRODUCT",
            title = $"Boost {slow.Name} Velocity",
            description = $"Promote {slow.Name} (₹{slow.Price:N0}) with a 7-day {discountPct}% campaign to clear {slow.StockQuantity} units in stock.",
            fact_statement = $"{slow.Name} currently has {slow.StockQuantity} units in stock with {slow.UnitsSold} units sold at ₹{slow.Price:N0}.",
            ai_interpretation = "A time-boxed promotion accelerates inventory turnover on low-velocity stock without breaching margin guardrails.",
            confidence = 0.86,
            confidence_score = 0.86,
            estimated_revenue_impact = Math.Max(impact, slow.Price * 3),
            primary_product_id = slow.Id,
            primary_product_name = slow.Name,
            recommended_product_ids = Array.Empty<long>(),
            recommended_product_names = Array.Empty<string>()
        };
    }

    private static object CreateUpsellOpportunity(ProductStat focus, ProductStat target, double discountPct, string id)
    {
        var uplift = Math.Max(0, target.Price - focus.Price);
        return new
        {
            id,
            type = "UPSELL",
            title = $"Upsell {focus.Name} → {target.Name}",
            description = $"Recommend {target.Name} (₹{target.Price:N0}) alongside or as an upgrade from {focus.Name} (₹{focus.Price:N0}).",
            fact_statement = $"{focus.Name} has {focus.UnitsSold} units sold at ₹{focus.Price:N0}, while {target.Name} is priced at ₹{target.Price:N0} ({target.StockQuantity} in stock).",
            ai_interpretation = $"Positioning {target.Name} as a {discountPct}% promotional upgrade adds +₹{uplift:N0} per converted order.",
            confidence = 0.88,
            confidence_score = 0.88,
            estimated_revenue_impact = Math.Round(target.Price * 8, 0),
            primary_product_id = focus.Id,
            primary_product_name = focus.Name,
            recommended_product_ids = new[] { target.Id },
            recommended_product_names = new[] { target.Name }
        };
    }

    private static List<ProductStat> FindMentionedProducts(List<ProductStat> products, string lowerPrompt)
    {
        var stopWords = new HashSet<string> { "the", "and", "for", "with", "create", "bundle", "discount", "find", "offer", "campaign", "product", "products", "under", "price" };
        var promptTokens = lowerPrompt
            .Split([' ', ',', '.', '?', '!', '-', '_', '\'', '"'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 3 && !stopWords.Contains(t))
            .ToList();

        return products
            .Select(p =>
            {
                var pName = p.Name.ToLowerInvariant();
                var pCat = p.Category.ToLowerInvariant();
                var score = 0;
                if (lowerPrompt.Contains(pName)) score += 100;
                foreach (var tok in promptTokens)
                {
                    if (pName.Contains(tok)) score += 20;
                    if (pCat.Contains(tok)) score += 10;
                }
                return (Product: p, Score: score);
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Product)
            .ToList();
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.Ordinal));
}
