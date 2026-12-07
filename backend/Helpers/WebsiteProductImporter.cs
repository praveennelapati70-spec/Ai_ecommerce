using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MerchantCommerceApi.Data;

namespace MerchantCommerceApi.Helpers;

public sealed class ImportedProductCandidate
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "General";
    public double Price { get; set; }
    public string Currency { get; set; } = "INR";
    public long StockQuantity { get; set; } = 25;
    public string Sku { get; set; } = "";
}

public static class WebsiteProductImporter
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; VendexAI-CatalogImporter/1.0)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/html, */*;q=0.8");
        return client;
    }

    public static async Task<(bool Ok, string? Error, string Strategy, List<ImportedProductCandidate> Items)> FetchAndExtractAsync(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return (false, "Please enter a valid http:// or https:// website URL.", "none", new());
        }

        if (await IsPrivateOrLoopbackHostAsync(uri.Host))
        {
            return (false, "Internal, localhost, and private network URLs are blocked for security.", "blocked", new());
        }

        string body;
        string contentType;
        try
        {
            using var resp = await Http.GetAsync(uri);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, $"Website returned HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase}).", "http_error", new());
            }
            contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
            body = await resp.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            return (false, $"Could not fetch website: {ex.Message}", "network_error", new());
        }

        // 1. Direct JSON response (Shopify products.json, WooCommerce Store API, or generic JSON)
        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
            body.TrimStart().StartsWith("{") ||
            body.TrimStart().StartsWith("["))
        {
            var jsonItems = ParseJsonCatalog(body);
            if (jsonItems.Count > 0)
            {
                return (true, null, "Direct JSON Catalog API", jsonItems);
            }
        }

        // 2. JSON-LD (<script type="application/ld+json">)
        var ldItems = ParseJsonLdProducts(body);
        if (ldItems.Count > 0)
        {
            return (true, null, "Schema.org JSON-LD", ldItems);
        }

        // 3. Try Shopify /products.json or WooCommerce /wp-json/wc/store/v1/products on storefront root
        var baseRoot = $"{uri.Scheme}://{uri.Authority}";
        foreach (var (probeUrl, label) in new[]
        {
            ($"{baseRoot}/products.json?limit=25", "Shopify Storefront /products.json"),
            ($"{baseRoot}/wp-json/wc/store/v1/products?per_page=25", "WooCommerce Store API")
        })
        {
            try
            {
                using var probeResp = await Http.GetAsync(probeUrl);
                if (probeResp.IsSuccessStatusCode)
                {
                    var probeBody = await probeResp.Content.ReadAsStringAsync();
                    var probeItems = ParseJsonCatalog(probeBody);
                    if (probeItems.Count > 0)
                    {
                        return (true, null, label, probeItems);
                    }
                }
            }
            catch
            {
                // Continue to next fallback
            }
        }

        // 4. OpenGraph / Meta product tags
        var ogItems = ParseOpenGraphProduct(body);
        if (ogItems.Count > 0)
        {
            return (true, null, "OpenGraph Product Meta", ogItems);
        }

        // 5. HTML product cards / heuristic + optional OpenRouter LLM extraction
        var htmlItems = await ExtractWithOpenRouterIfAvailableAsync(body, uri.ToString());
        if (htmlItems.Count > 0)
        {
            return (true, null, $"AI HTML Extraction ({OpenRouterClient.GetModelName()})", htmlItems);
        }

        return (false, "No structured products were detected on that URL. Try a direct product page, Shopify store URL, or /products.json link.", "none", new());
    }

    public static async Task<bool> IsPrivateOrLoopbackHostAsync(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return true;
        var lower = host.Trim().ToLowerInvariant();
        if (lower is "localhost" or "0.0.0.0" or "::1" || lower.EndsWith(".local"))
            return true;

        try
        {
            var addrs = IPAddress.TryParse(lower, out var parsed)
                ? new[] { parsed }
                : await Dns.GetHostAddressesAsync(lower);

            foreach (var ip in addrs)
            {
                if (IPAddress.IsLoopback(ip)) return true;
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    var b = ip.GetAddressBytes();
                    if (b[0] == 10) return true;
                    if (b[0] == 127) return true;
                    if (b[0] == 169 && b[1] == 254) return true;
                    if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                    if (b[0] == 192 && b[1] == 168) return true;
                }
                else if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
                {
                    return true;
                }
            }
        }
        catch
        {
            // Unresolvable host
            return false;
        }
        return false;
    }

    public static List<ImportedProductCandidate> ParseJsonCatalog(string json)
    {
        var list = new List<ImportedProductCandidate>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            JsonElement arr = default;
            if (root.ValueKind == JsonValueKind.Array)
            {
                arr = root;
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("products", out var pEl) && pEl.ValueKind == JsonValueKind.Array) arr = pEl;
                else if (root.TryGetProperty("items", out var iEl) && iEl.ValueKind == JsonValueKind.Array) arr = iEl;
                else if (root.TryGetProperty("data", out var dEl) && dEl.ValueKind == JsonValueKind.Array) arr = dEl;
            }

            if (arr.ValueKind != JsonValueKind.Array) return list;

            foreach (var el in arr.EnumerateArray().Take(25))
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                var name = GetStr(el, "title") ?? GetStr(el, "name") ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;

                var rawDesc = GetStr(el, "body_html") ?? GetStr(el, "description") ?? GetStr(el, "short_description") ?? "";
                var desc = StripHtml(rawDesc);
                if (desc.Length > 240) desc = desc[..240] + "...";

                var category = GetStr(el, "product_type") ?? GetStr(el, "category") ?? "Imported";
                if (string.IsNullOrWhiteSpace(category)) category = "Imported";

                double price = 0;
                string sku = GetStr(el, "sku") ?? "";
                long stock = 25;
                string currency = GetStr(el, "currency") ?? "INR";

                // Shopify variants[0]
                if (el.TryGetProperty("variants", out var vars) && vars.ValueKind == JsonValueKind.Array && vars.GetArrayLength() > 0)
                {
                    var v0 = vars[0];
                    price = ParseDouble(GetStr(v0, "price")) ?? ParseDoubleProp(v0, "price") ?? 0;
                    if (string.IsNullOrWhiteSpace(sku)) sku = GetStr(v0, "sku") ?? "";
                    if (v0.TryGetProperty("inventory_quantity", out var iq) && iq.TryGetInt64(out var iqVal))
                        stock = Math.Max(0, iqVal);
                    else if (v0.TryGetProperty("available", out var av) && av.ValueKind == JsonValueKind.False)
                        stock = 0;
                }
                else if (el.TryGetProperty("prices", out var wcPrices) && wcPrices.ValueKind == JsonValueKind.Object)
                {
                    // WooCommerce Store API (minor units)
                    var minor = ParseDouble(GetStr(wcPrices, "price")) ?? ParseDoubleProp(wcPrices, "price") ?? 0;
                    var minorUnit = wcPrices.TryGetProperty("currency_minor_unit", out var mu) && mu.TryGetInt32(out var mVal) ? mVal : 2;
                    price = minor / Math.Pow(10, minorUnit);
                    currency = GetStr(wcPrices, "currency_code") ?? currency;
                }
                else
                {
                    price = ParseDoubleProp(el, "price") ?? ParseDouble(GetStr(el, "price")) ?? 0;
                    if (el.TryGetProperty("stock_quantity", out var sq) && sq.TryGetInt64(out var sqVal))
                        stock = Math.Max(0, sqVal);
                }

                if (price <= 0) price = 499;
                if (string.IsNullOrWhiteSpace(sku))
                {
                    var handle = GetStr(el, "handle") ?? GetStr(el, "id") ?? Guid.NewGuid().ToString("N")[..6];
                    sku = $"IMP-{Regex.Replace(handle.ToUpperInvariant(), @"[^A-Z0-9\-]", "")}";
                    if (sku.Length > 24) sku = sku[..24];
                }

                list.Add(new ImportedProductCandidate
                {
                    Name = name.Trim(),
                    Description = string.IsNullOrWhiteSpace(desc) ? $"Imported product: {name.Trim()}" : desc,
                    Category = category.Trim(),
                    Price = Math.Round(price, 2),
                    Currency = currency,
                    StockQuantity = stock,
                    Sku = sku
                });
            }
        }
        catch
        {
            // Invalid JSON
        }
        return list;
    }

    public static List<ImportedProductCandidate> ParseJsonLdProducts(string html)
    {
        var list = new List<ImportedProductCandidate>();
        var matches = Regex.Matches(
            html,
            @"<script[^>]*type=[""']application/ld\+json[""'][^>]*>(.*?)</script>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        foreach (Match m in matches)
        {
            var raw = m.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                CollectJsonLdProducts(doc.RootElement, list);
            }
            catch
            {
                // Ignore malformed JSON-LD block
            }
        }
        return list.Take(25).ToList();
    }

    private static void CollectJsonLdProducts(JsonElement el, List<ImportedProductCandidate> list)
    {
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in el.EnumerateArray()) CollectJsonLdProducts(child, list);
            return;
        }
        if (el.ValueKind != JsonValueKind.Object) return;

        var typeStr = GetStr(el, "@type") ?? "";
        if (typeStr.Contains("Product", StringComparison.OrdinalIgnoreCase))
        {
            var name = GetStr(el, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                var desc = StripHtml(GetStr(el, "description") ?? "");
                if (desc.Length > 240) desc = desc[..240] + "...";
                var sku = GetStr(el, "sku") ?? $"LD-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
                var category = GetStr(el, "category") ?? "Imported";
                double price = 0;
                string currency = "INR";
                long stock = 25;

                if (el.TryGetProperty("offers", out var offers))
                {
                    var offerObj = offers.ValueKind == JsonValueKind.Array && offers.GetArrayLength() > 0 ? offers[0] : offers;
                    if (offerObj.ValueKind == JsonValueKind.Object)
                    {
                        price = ParseDoubleProp(offerObj, "price") ?? ParseDouble(GetStr(offerObj, "price")) ?? 0;
                        currency = GetStr(offerObj, "priceCurrency") ?? currency;
                        var avail = GetStr(offerObj, "availability") ?? "";
                        if (avail.Contains("OutOfStock", StringComparison.OrdinalIgnoreCase)) stock = 0;
                    }
                }

                list.Add(new ImportedProductCandidate
                {
                    Name = name.Trim(),
                    Description = string.IsNullOrWhiteSpace(desc) ? $"Imported from JSON-LD: {name.Trim()}" : desc,
                    Category = category,
                    Price = price > 0 ? Math.Round(price, 2) : 499,
                    Currency = currency,
                    StockQuantity = stock,
                    Sku = sku
                });
            }
        }

        if (el.TryGetProperty("@graph", out var graph)) CollectJsonLdProducts(graph, list);
        if (el.TryGetProperty("itemListElement", out var itemList)) CollectJsonLdProducts(itemList, list);
        if (el.TryGetProperty("item", out var innerItem)) CollectJsonLdProducts(innerItem, list);
    }

    public static List<ImportedProductCandidate> ParseOpenGraphProduct(string html)
    {
        var title = ExtractMeta(html, "og:title") ?? ExtractMeta(html, "twitter:title");
        var priceStr = ExtractMeta(html, "product:price:amount") ?? ExtractMeta(html, "og:price:amount");
        var price = ParseDouble(priceStr);
        if (string.IsNullOrWhiteSpace(title) || !price.HasValue || price.Value <= 0)
            return new();

        var desc = ExtractMeta(html, "og:description") ?? ExtractMeta(html, "description") ?? $"Imported: {title}";
        var currency = ExtractMeta(html, "product:price:currency") ?? ExtractMeta(html, "og:price:currency") ?? "INR";

        return new List<ImportedProductCandidate>
        {
            new ImportedProductCandidate
            {
                Name = WebUtility.HtmlDecode(title).Trim(),
                Description = WebUtility.HtmlDecode(desc).Trim(),
                Category = "Imported",
                Price = Math.Round(price.Value, 2),
                Currency = currency,
                StockQuantity = 25,
                Sku = $"OG-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
            }
        };
    }

    private static async Task<List<ImportedProductCandidate>> ExtractWithOpenRouterIfAvailableAsync(string html, string url)
    {
        if (!OpenRouterClient.IsConfigured()) return new();
        var text = StripHtml(html);
        if (text.Length < 80) return new();
        if (text.Length > 5000) text = text[..5000];

        var sys = """
            Extract e-commerce products from the provided webpage text.
            Return ONLY valid JSON: {"products":[{"name":"...","description":"...","category":"...","price":499,"currency":"INR","stock_quantity":20,"sku":"..."}]}.
            If no real products with prices exist, return {"products":[]}.
            """;
        using var doc = await OpenRouterClient.CompleteJsonAsync(sys, $"URL: {url}\n\nPAGE TEXT:\n{text}");
        if (doc is null) return new();
        return ParseJsonCatalog(doc.RootElement.GetRawText());
    }

    public static (int ImportedCount, int UpdatedCount, List<Dictionary<string, object?>> SavedProducts) UpsertImportedProducts(
        SqliteConnection conn,
        long merchantId,
        string sourceUrl,
        List<ImportedProductCandidate> items)
    {
        using var tx = conn.BeginTransaction();
        var now = DateTime.UtcNow.ToString("O");
        int imported = 0;
        int updated = 0;
        var saved = new List<Dictionary<string, object?>>();

        foreach (var item in items)
        {
            var sku = string.IsNullOrWhiteSpace(item.Sku)
                ? $"IMP-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
                : item.Sku;

            using var findCmd = conn.CreateCommand();
            findCmd.Transaction = tx;
            findCmd.CommandText = """
                SELECT id FROM products
                WHERE merchant_id = @mid AND (LOWER(sku) = LOWER(@sku) OR LOWER(sku) = LOWER(@msku) OR LOWER(name) = LOWER(@name))
                LIMIT 1;
                """;
            findCmd.Parameters.AddWithValue("@mid", merchantId);
            findCmd.Parameters.AddWithValue("@sku", sku);
            findCmd.Parameters.AddWithValue("@msku", $"M{merchantId}-{sku}");
            findCmd.Parameters.AddWithValue("@name", item.Name);
            var existingIdObj = findCmd.ExecuteScalar();

            long pid;
            if (existingIdObj is not null)
            {
                pid = Convert.ToInt64(existingIdObj);
                using var updCmd = conn.CreateCommand();
                updCmd.Transaction = tx;
                updCmd.CommandText = """
                    UPDATE products
                    SET description = @desc, category = @cat, price = @price, currency = @curr, stock_quantity = @stock, is_active = 1, updated_at = @now
                    WHERE id = @id;
                    """;
                updCmd.Parameters.AddWithValue("@desc", item.Description);
                updCmd.Parameters.AddWithValue("@cat", item.Category);
                updCmd.Parameters.AddWithValue("@price", item.Price);
                updCmd.Parameters.AddWithValue("@curr", item.Currency);
                updCmd.Parameters.AddWithValue("@stock", item.StockQuantity);
                updCmd.Parameters.AddWithValue("@now", now);
                updCmd.Parameters.AddWithValue("@id", pid);
                updCmd.ExecuteNonQuery();
                updated++;
            }
            else
            {
                // Ensure SKU is globally unique across all merchants (products.sku has a UNIQUE constraint)
                using var skuCheckCmd = conn.CreateCommand();
                skuCheckCmd.Transaction = tx;
                skuCheckCmd.CommandText = "SELECT COUNT(*) FROM products WHERE LOWER(sku) = LOWER(@sku);";
                skuCheckCmd.Parameters.AddWithValue("@sku", sku);
                if (Convert.ToInt64(skuCheckCmd.ExecuteScalar() ?? 0) > 0)
                {
                    sku = $"M{merchantId}-{sku}";
                    using var skuCheck2 = conn.CreateCommand();
                    skuCheck2.Transaction = tx;
                    skuCheck2.CommandText = "SELECT COUNT(*) FROM products WHERE LOWER(sku) = LOWER(@sku);";
                    skuCheck2.Parameters.AddWithValue("@sku", sku);
                    if (Convert.ToInt64(skuCheck2.ExecuteScalar() ?? 0) > 0)
                    {
                        sku = $"{sku}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
                    }
                }

                using var insCmd = conn.CreateCommand();
                insCmd.Transaction = tx;
                insCmd.CommandText = """
                    INSERT INTO products (merchant_id, name, description, category, price, currency, stock_quantity, sku, is_active, created_at, updated_at)
                    VALUES (@mid, @name, @desc, @cat, @price, @curr, @stock, @sku, 1, @now, @now);
                    SELECT last_insert_rowid();
                    """;
                insCmd.Parameters.AddWithValue("@mid", merchantId);
                insCmd.Parameters.AddWithValue("@name", item.Name);
                insCmd.Parameters.AddWithValue("@desc", item.Description);
                insCmd.Parameters.AddWithValue("@cat", item.Category);
                insCmd.Parameters.AddWithValue("@price", item.Price);
                insCmd.Parameters.AddWithValue("@curr", item.Currency);
                insCmd.Parameters.AddWithValue("@stock", item.StockQuantity);
                insCmd.Parameters.AddWithValue("@sku", sku);
                insCmd.Parameters.AddWithValue("@now", now);
                pid = Convert.ToInt64(insCmd.ExecuteScalar());
                imported++;
            }

            using var getCmd = conn.CreateCommand();
            getCmd.Transaction = tx;
            getCmd.CommandText = "SELECT * FROM products WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", pid);
            var row = DbHelpers.ReadOne(getCmd);
            if (row is not null) saved.Add(row);
        }

        DbHelpers.AddAuditLog(conn, merchantId, "MERCHANT", "website_importer", "WEBSITE_PRODUCTS_IMPORTED", "CATALOG", null, "SUCCESS",
            $"Imported {imported} new and updated {updated} product(s) from {sourceUrl}", null, tx);

        tx.Commit();
        return (imported, updated, saved);
    }

    private static string? ExtractMeta(string html, string prop)
    {
        var m = Regex.Match(
            html,
            $@"<meta[^>]+(?:property|name)=[""']{Regex.Escape(prop)}[""'][^>]+content=[""']([^""']+)[""']",
            RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value;

        var m2 = Regex.Match(
            html,
            $@"<meta[^>]+content=[""']([^""']+)[""'][^>]+(?:property|name)=[""']{Regex.Escape(prop)}[""']",
            RegexOptions.IgnoreCase);
        return m2.Success ? m2.Groups[1].Value : null;
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var noScript = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var noTags = Regex.Replace(noScript, @"<[^>]+>", " ");
        return Regex.Replace(WebUtility.HtmlDecode(noTags), @"\s+", " ").Trim();
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() :
        el.TryGetProperty(prop, out var v2) && v2.ValueKind == JsonValueKind.Number ? v2.GetRawText() : null;

    private static double? ParseDoubleProp(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null;

    private static double? ParseDouble(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var clean = Regex.Replace(s, @"[^\d\.]", "");
        return double.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
