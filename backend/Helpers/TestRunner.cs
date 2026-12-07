using System.Net;
using System.Text;
using System.Text.Json;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;

namespace MerchantCommerceApi.Helpers;

public static class TestRunner
{
    public static async Task<int> RunAllAsync(string contentRootPath)
    {
        var sourceDb = Path.Combine(contentRootPath, "merchant_commerce.db");
        var tempDb = Path.Combine(Path.GetTempPath(), $"merchant_commerce_test_{Guid.NewGuid():N}.db");
        File.Copy(sourceDb, tempDb, overwrite: true);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = contentRootPath
        });
        builder.Services.AddSingleton(new SqliteDb(tempDb));
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
        });

        var app = builder.Build();
        AuthEndpoints.EnsureAuthSchemaAndSeed(app.Services.GetRequiredService<SqliteDb>());
        var v1 = app.MapGroup("/api/v1");
        v1.MapAuthEndpoints();
        v1.MapCoreEndpoints();
        v1.MapGovernanceEndpoints();
        v1.MapPaymentsEndpoints();
        v1.MapAiAndCommerceEndpoints();

        // Build route table in memory (no Kestrel socket needed)
        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(ds => ds.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        async Task<(int StatusCode, JsonElement Body)> InvokeAsync(string method, string pathWithQuery, object? jsonBody = null)
        {
            var qIdx = pathWithQuery.IndexOf('?');
            var path = qIdx >= 0 ? pathWithQuery[..qIdx] : pathWithQuery;
            var query = qIdx >= 0 ? pathWithQuery[qIdx..] : "";

            RouteEndpoint? matched = null;
            RouteValueDictionary? routeValues = null;

            foreach (var ep in endpoints)
            {
                var methodsMeta = ep.Metadata.GetMetadata<HttpMethodMetadata>();
                if (methodsMeta != null && !methodsMeta.HttpMethods.Contains(method, StringComparer.OrdinalIgnoreCase))
                    continue;

                var pattern = ep.RoutePattern.RawText ?? "";
                if (!pattern.StartsWith('/')) pattern = "/" + pattern;

                var patSegs = pattern.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var reqSegs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (patSegs.Length != reqSegs.Length) continue;

                var rvd = new RouteValueDictionary();
                var ok = true;
                for (int i = 0; i < patSegs.Length; i++)
                {
                    var ps = patSegs[i];
                    var rs = reqSegs[i];
                    if (ps.StartsWith('{') && ps.EndsWith('}'))
                    {
                        var inner = ps[1..^1];
                        var colon = inner.IndexOf(':');
                        var name = colon >= 0 ? inner[..colon] : inner;
                        var constraint = colon >= 0 ? inner[(colon + 1)..] : "";
                        if (constraint == "long" && !long.TryParse(rs, out _)) { ok = false; break; }
                        rvd[name] = rs;
                    }
                    else if (!string.Equals(ps, rs, StringComparison.OrdinalIgnoreCase))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    matched = ep;
                    routeValues = rvd;
                    break;
                }
            }

            if (matched?.RequestDelegate is null)
                throw new InvalidOperationException($"No endpoint matched {method} {path}");

            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            ctx.Request.QueryString = new QueryString(query);
            if (routeValues != null)
            {
                foreach (var kv in routeValues) ctx.Request.RouteValues[kv.Key] = kv.Value;
            }
            if (jsonBody != null)
            {
                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(jsonBody));
                ctx.Request.Body = new MemoryStream(bytes);
                ctx.Request.ContentType = "application/json; charset=utf-8";
                ctx.Request.ContentLength = bytes.Length;
                ctx.Features.Set<IHttpRequestBodyDetectionFeature>(new AlwaysBodyFeature());
            }

            var respStream = new MemoryStream();
            ctx.Response.Body = respStream;
            await matched.RequestDelegate(ctx);

            respStream.Position = 0;
            using var reader = new StreamReader(respStream);
            var text = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(text))
            {
                Console.WriteLine($"[DEBUG] {method} {path} -> HTTP {ctx.Response.StatusCode} (empty body)");
                return (ctx.Response.StatusCode, default);
            }
            var doc = JsonSerializer.Deserialize<JsonElement>(text);
            return (ctx.Response.StatusCode, doc);
        }

        var passed = 0;
        var failed = 0;

        void Assert(bool condition, string name, string detail = "")
        {
            if (condition)
            {
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            else
            {
                failed++;
                Console.WriteLine($"[FAIL] {name} {(string.IsNullOrEmpty(detail) ? "" : $"-> {detail}")}");
            }
        }

        try
        {
            // TC1: Health Check
            var (hCode, health) = await InvokeAsync("GET", "/api/v1/health");
            Assert(hCode == 200 && health.GetProperty("status").GetString() == "healthy", "TC1: Health endpoint returns 200 healthy");

            // TC1b: Client registration automatically creates a customer in Customers dashboard
            var regEmail = $"qa_client_{Guid.NewGuid():N}@test.local";
            var (regCode, regJson) = await InvokeAsync("POST", "/api/v1/auth/register", new
            {
                name = "QA Registered Client",
                email = regEmail,
                password = "pass123",
                role = "client"
            });
            var regCid = regJson.GetProperty("user").GetProperty("customer_id").GetInt64();
            var (custCode, regCustJson) = await InvokeAsync("GET", $"/api/v1/customers/{regCid}");
            Assert(regCode == 201 && custCode == 200 && regCustJson.GetProperty("name").GetString() == "QA Registered Client",
                "TC1b: Registering client automatically creates customer in Customers dashboard");

            // TC1c: Merchant registration creates merchant, AI policy, and starter products
            var regMerchEmail = $"qa_merchant_{Guid.NewGuid():N}@test.local";
            var (mRegCode, mRegJson) = await InvokeAsync("POST", "/api/v1/auth/register", new
            {
                name = "QA Test Store",
                email = regMerchEmail,
                password = "pass123",
                role = "merchant"
            });
            var regMid = mRegJson.GetProperty("user").GetProperty("merchant_id").GetInt64();
            var (_, mProdsEl) = await InvokeAsync("GET", $"/api/v1/products?merchant_id={regMid}");
            Assert(mRegCode == 201 && mProdsEl.GetArrayLength() > 0,
                $"TC1c: Registering merchant creates merchant #{regMid}, policy, and {mProdsEl.GetArrayLength()} starter products");

            // Load baseline product & registered customer
            var (_, productsEl) = await InvokeAsync("GET", "/api/v1/products?merchant_id=1");
            var products = productsEl.EnumerateArray().ToList();

            var prod = products.First(p => p.GetProperty("stock_quantity").GetInt64() >= 5);
            var pid = prod.GetProperty("id").GetInt64();
            var pName = prod.GetProperty("name").GetString();
            var pPrice = prod.GetProperty("price").GetDouble();
            var initialStock = prod.GetProperty("stock_quantity").GetInt64();

            var cid = regCid;
            var cName = "QA Registered Client";
            var initialOrders = 0L;
            var initialSpent = 0.0;

            // TC2: Direct Order Creation decrements stock & updates customer total_orders/total_spent
            var (oCode, orderJson) = await InvokeAsync("POST", "/api/v1/orders", new
            {
                merchant_id = 1,
                customer_id = cid,
                items = new[] { new { product_id = pid, quantity = 2 } }
            });
            var createdOid = orderJson.GetProperty("id").GetInt64();
            var (_, prodAfterOrder) = await InvokeAsync("GET", $"/api/v1/products/{pid}");
            var (_, custAfterOrder) = await InvokeAsync("GET", $"/api/v1/customers/{cid}");

            Assert(oCode == (int)HttpStatusCode.Created, $"TC2a: POST /api/v1/orders returns 201 Created (got {oCode})");
            Assert(prodAfterOrder.GetProperty("stock_quantity").GetInt64() == initialStock - 2,
                $"TC2b: Stock decreased by 2 for '{pName}' ({initialStock} -> {prodAfterOrder.GetProperty("stock_quantity").GetInt64()})");
            Assert(custAfterOrder.GetProperty("total_orders").GetInt64() == initialOrders + 1 &&
                   Math.Abs(custAfterOrder.GetProperty("total_spent").GetDouble() - initialSpent) < 0.01,
                $"TC2c: Unapproved order increments total_orders (1) while keeping lifetime spend at ₹{initialSpent} until approved");

            // TC3: Insufficient stock guard
            var (overCode, _) = await InvokeAsync("POST", "/api/v1/orders", new
            {
                merchant_id = 1,
                customer_id = cid,
                items = new[] { new { product_id = pid, quantity = initialStock + 10 } }
            });
            var (_, prodAfterFail) = await InvokeAsync("GET", $"/api/v1/products/{pid}");
            Assert(overCode == (int)HttpStatusCode.BadRequest &&
                   prodAfterFail.GetProperty("stock_quantity").GetInt64() == initialStock - 2,
                "TC3: Over-ordering rejects with 400 BadRequest and leaves stock unchanged");

            // TC4: Order Cancellation restores stock and removes amount from customer spent
            var (cancelCode, _) = await InvokeAsync("PATCH", $"/api/v1/orders/{createdOid}/status", new { status = "CANCELLED" });
            var (_, prodAfterCancel) = await InvokeAsync("GET", $"/api/v1/products/{pid}");
            var (_, custAfterCancel) = await InvokeAsync("GET", $"/api/v1/customers/{cid}");
            Assert(cancelCode == 200 &&
                   prodAfterCancel.GetProperty("stock_quantity").GetInt64() == initialStock &&
                   custAfterCancel.GetProperty("total_orders").GetInt64() == initialOrders &&
                   Math.Abs(custAfterCancel.GetProperty("total_spent").GetDouble() - initialSpent) < 0.01,
                "TC4: Cancelling order restores product stock and reverts customer total_orders/total_spent");

            // TC5: AI Buyer Simulator order attributes to selected customer_id and decrements stock
            var (simCode, simJson) = await InvokeAsync("POST", "/api/v1/buyer/simulate-order", new
            {
                merchant_id = 1,
                customer_id = cid,
                product_id = pid,
                quantity = 2
            });
            var simOid = simJson.GetProperty("order").GetProperty("id").GetInt64();
            var (_, prodAfterSim) = await InvokeAsync("GET", $"/api/v1/products/{pid}");
            var (_, custAfterSim) = await InvokeAsync("GET", $"/api/v1/customers/{cid}");
            var (_, paymentsAfterSim) = await InvokeAsync("GET", $"/api/v1/payments?customer_id={cid}");
            var hasPendingTx = paymentsAfterSim.EnumerateArray().Any(tx => tx.GetProperty("order_id").GetInt64() == simOid);
            Assert(simCode == 200 && simJson.GetProperty("success").GetBoolean() &&
                   prodAfterSim.GetProperty("stock_quantity").GetInt64() == initialStock - 2 &&
                   custAfterSim.GetProperty("total_orders").GetInt64() == initialOrders + 1 &&
                   Math.Abs(custAfterSim.GetProperty("total_spent").GetDouble() - initialSpent) < 0.01 &&
                   hasPendingTx,
                $"TC5: AI Buyer simulate-order decrements stock by 2, creates transaction row, and holds lifetime spend at ₹{initialSpent} until approved");

            // TC6: Add-on add & remove stock sync
            var addonProd = products.FirstOrDefault(p => p.GetProperty("id").GetInt64() != pid && p.GetProperty("stock_quantity").GetInt64() >= 1);
            if (addonProd.ValueKind != JsonValueKind.Undefined && simJson.TryGetProperty("payment_intent", out var piEl) && piEl.ValueKind == JsonValueKind.Object)
            {
                var addonId = addonProd.GetProperty("id").GetInt64();
                var addonInitStock = addonProd.GetProperty("stock_quantity").GetInt64();
                var piId = piEl.GetProperty("id").GetInt64();

                var (addCode, _) = await InvokeAsync("POST", "/api/v1/buyer/add-addon", new
                {
                    merchant_id = 1,
                    order_id = simOid,
                    payment_intent_id = piId,
                    product_id = addonId,
                    discount_percentage = 10
                });
                var (_, addonAfterAdd) = await InvokeAsync("GET", $"/api/v1/products/{addonId}");
                Assert(addCode == 200 && addonAfterAdd.GetProperty("stock_quantity").GetInt64() == addonInitStock - 1,
                    "TC6a: Adding complementary add-on decrements add-on stock by 1");

                var (remCode, _) = await InvokeAsync("POST", "/api/v1/buyer/remove-addon", new
                {
                    merchant_id = 1,
                    order_id = simOid,
                    payment_intent_id = piId,
                    product_id = addonId
                });
                var (_, addonAfterRem) = await InvokeAsync("GET", $"/api/v1/products/{addonId}");
                Assert(remCode == 200 && addonAfterRem.GetProperty("stock_quantity").GetInt64() == addonInitStock,
                    "TC6b: Removing complementary add-on restores add-on stock by 1");
            }

            // TC7: Approving transaction updates customer lifetime spend; payment failure restores stock & excludes from total_spent
            if (simJson.TryGetProperty("payment_intent", out var piEl2) && piEl2.ValueKind == JsonValueKind.Object)
            {
                var piId = piEl2.GetProperty("id").GetInt64();
                var (_, appJson) = await InvokeAsync("POST", $"/api/v1/ai/payments/{piId}/approve", new { reviewed_by = "QA Tester" });
                var payId = appJson.GetProperty("payment_id").GetInt64();

                var (_, custAfterApprove) = await InvokeAsync("GET", $"/api/v1/customers/{cid}");
                Assert(Math.Abs(custAfterApprove.GetProperty("total_spent").GetDouble() - (initialSpent + pPrice * 2)) < 0.01,
                    $"TC7a: Approving transaction updates customer lifetime spend to ₹{initialSpent + pPrice * 2}");

                var (failCode, _) = await InvokeAsync("POST", $"/api/v1/payments/{payId}/simulate-failure", new { reason = "QA Test Failure" });
                var (_, prodAfterPayFail) = await InvokeAsync("GET", $"/api/v1/products/{pid}");
                var (_, custAfterPayFail) = await InvokeAsync("GET", $"/api/v1/customers/{cid}");

                Assert(failCode == 200 &&
                       prodAfterPayFail.GetProperty("stock_quantity").GetInt64() == initialStock &&
                       Math.Abs(custAfterPayFail.GetProperty("total_spent").GetDouble() - initialSpent) < 0.01,
                    "TC7b: Payment failure restores product stock and excludes failed order from customer total_spent");
            }

            // TC8: Website Product Importer SSRF guard & parsers
            var (ssrfCode, _) = await InvokeAsync("POST", "/api/v1/products/import-url", new { merchant_id = 1, url = "http://127.0.0.1:8000/products.json" });
            Assert(ssrfCode == 400, "TC8a: Website importer blocks localhost/loopback SSRF URLs with 400 BadRequest");

            var (badUrlCode, _) = await InvokeAsync("POST", "/api/v1/products/import-url", new { merchant_id = 1, url = "not-a-valid-url" });
            Assert(badUrlCode == 400, "TC8b: Website importer rejects invalid URLs with 400 BadRequest");

            var shopifyItems = WebsiteProductImporter.ParseJsonCatalog("""
                {"products":[{"id":999,"title":"Demo Trail Shoe","handle":"demo-trail-shoe","product_type":"Footwear","variants":[{"price":"1299.00","sku":"SHP-001","inventory_quantity":18}]}]}
                """);
            var ldItems = WebsiteProductImporter.ParseJsonLdProducts("""
                <html><head><script type="application/ld+json">{"@type":"Product","name":"LD Yoga Block","sku":"LD-BLK-1","offers":{"price":"399","priceCurrency":"INR","availability":"https://schema.org/InStock"}}</script></head></html>
                """);
            Assert(shopifyItems.Count == 1 && shopifyItems[0].Price == 1299 && ldItems.Count == 1 && ldItems[0].Name == "LD Yoga Block",
                "TC8c: Shopify JSON and Schema.org JSON-LD product parsers extract products accurately");
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine($"[ERROR] Exception during test execution: {ex}");
        }
        finally
        {
            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb)) File.Delete(tempDb);
        }

        Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private sealed class AlwaysBodyFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }
}
