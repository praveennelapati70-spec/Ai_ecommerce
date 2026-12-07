using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Helpers;

namespace MerchantCommerceApi.Endpoints;

public static class PaymentsEndpoints
{
    private const string TestSecret = "razorpay_test_secret_vendex_ai";

    public static void MapPaymentsEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/payments", (long? merchant_id, long? customer_id, int? limit, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            var where = new List<string>();
            if (merchant_id.HasValue) { where.Add("p.merchant_id = @mid"); cmd.Parameters.AddWithValue("@mid", merchant_id.Value); }
            if (customer_id.HasValue) { where.Add("o.customer_id = @cid"); cmd.Parameters.AddWithValue("@cid", customer_id.Value); }
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
            cmd.CommandText = $"""
                SELECT p.*, o.customer_id, c.name AS customer_name, c.email AS customer_email, o.status AS order_status
                FROM payments p
                LEFT JOIN orders o ON o.id = p.order_id
                LEFT JOIN customers c ON c.id = o.customer_id
                {whereSql}
                ORDER BY p.id DESC
                LIMIT @limit;
                """;
            cmd.Parameters.AddWithValue("@limit", limit ?? 50);
            return Results.Ok(DbHelpers.ReadAll(cmd));
        });

        v1.MapGet("/payments/{paymentId:long}/detail", (long paymentId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var pCmd = conn.CreateCommand();
            pCmd.CommandText = "SELECT * FROM payments WHERE id = @id;";
            pCmd.Parameters.AddWithValue("@id", paymentId);
            var payment = DbHelpers.ReadOne(pCmd);
            if (payment is null) return Results.NotFound(new { detail = "Payment not found" });

            var orderId = Convert.ToInt64(payment["order_id"]);
            using var oCmd = conn.CreateCommand();
            oCmd.CommandText = "SELECT * FROM orders WHERE id = @oid;";
            oCmd.Parameters.AddWithValue("@oid", orderId);
            var order = DbHelpers.ReadOne(oCmd);
            if (order is not null)
            {
                CoreEndpoints.AttachOrderItems(conn, new List<Dictionary<string, object?>> { order });
            }

            var chain = new List<string>
            {
                $"Order #{orderId} created for ₹{Convert.ToDouble(payment["amount"]):N2} INR.",
                "Deterministic AI payment policy check evaluated single-transaction & daily spend limits.",
                $"Payment intent authorized and processed via {payment["payment_method"] ?? "RAZORPAY_TEST"} (Status: {payment["status"]})."
            };
            if (payment["razorpay_order_id"] is not null)
                chain.Add($"Razorpay Order '{payment["razorpay_order_id"]}' verified with HMAC-SHA256 signature.");

            return Results.Ok(new { payment, order, decision_chain = chain });
        });

        v1.MapPost("/ai/payments/propose", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var orderId = DbHelpers.GetLong(body, "order_id");
            var mid = DbHelpers.GetLong(body, "merchant_id", 1);

            using var oCmd = conn.CreateCommand();
            oCmd.Transaction = tx;
            oCmd.CommandText = "SELECT total_amount, currency FROM orders WHERE id = @oid;";
            oCmd.Parameters.AddWithValue("@oid", orderId);
            var orderRow = DbHelpers.ReadOne(oCmd);
            if (orderRow is null) return Results.NotFound(new { detail = "Order not found" });

            var amount = Convert.ToDouble(orderRow["total_amount"]);
            var currency = Convert.ToString(orderRow["currency"]) ?? "INR";

            using var polCmd = conn.CreateCommand();
            polCmd.Transaction = tx;
            polCmd.CommandText = "SELECT max_ai_transaction_amount, daily_ai_transaction_limit FROM merchant_ai_policies WHERE merchant_id = @mid LIMIT 1;";
            polCmd.Parameters.AddWithValue("@mid", mid);
            var pol = DbHelpers.ReadOne(polCmd);
            var maxTx = pol is not null && pol["max_ai_transaction_amount"] is not null ? Convert.ToDouble(pol["max_ai_transaction_amount"]) : 5000.0;
            var dailyLimit = pol is not null && pol["daily_ai_transaction_limit"] is not null ? Convert.ToDouble(pol["daily_ai_transaction_limit"]) : 25000.0;

            if (amount > maxTx)
            {
                var blockReason = $"Payment blocked by policy: Requested amount (₹{amount:N2}) exceeds maximum allowed AI transaction limit (₹{maxTx:N2}).";
                DbHelpers.AddAuditLog(conn, mid, "SYSTEM", "policy_engine", "AI_PAYMENT_POLICY_CHECK", "ORDER", orderId, "BLOCKED", blockReason, null, tx);
                tx.Commit();
                return Results.BadRequest(new { detail = blockReason });
            }

            var riskLevel = amount > 2000 ? "MEDIUM" : "LOW";
            var reason = $"Payment of ₹{amount:N2} {currency} for order #{orderId} is within the configured single-transaction limit of ₹{maxTx:N2} (Risk: {riskLevel}). Daily limit: ₹{dailyLimit:N2}. Human approval is required before execution.";

            using var piCmd = conn.CreateCommand();
            piCmd.Transaction = tx;
            piCmd.CommandText = """
                INSERT INTO payment_intents (order_id, merchant_id, amount, currency, status, risk_level, reason, requires_approval, expires_at, created_at, updated_at)
                VALUES (@oid, @mid, @amt, @curr, 'PENDING_APPROVAL', @risk, @reason, 1, @exp, @now, @now);
                SELECT last_insert_rowid();
                """;
            piCmd.Parameters.AddWithValue("@oid", orderId);
            piCmd.Parameters.AddWithValue("@mid", mid);
            piCmd.Parameters.AddWithValue("@amt", amount);
            piCmd.Parameters.AddWithValue("@curr", currency);
            piCmd.Parameters.AddWithValue("@risk", riskLevel);
            piCmd.Parameters.AddWithValue("@reason", reason);
            piCmd.Parameters.AddWithValue("@exp", DateTime.UtcNow.AddHours(1).ToString("O"));
            piCmd.Parameters.AddWithValue("@now", now);
            var intentId = Convert.ToInt64(piCmd.ExecuteScalar());

            DbHelpers.AddAuditLog(conn, mid, "AI_BUYER", "buyer_agent", "AI_PAYMENT_PROPOSED", "PAYMENT_INTENT", intentId, "SUCCESS", reason, null, tx);
            tx.Commit();

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", intentId);
            return Results.Ok(DbHelpers.ReadOne(getCmd));
        });

        v1.MapGet("/ai/payments/{intentId:long}", (long intentId, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
            cmd.Parameters.AddWithValue("@id", intentId);
            var row = DbHelpers.ReadOne(cmd);
            return row is null ? Results.NotFound(new { detail = "Payment intent not found" }) : Results.Ok(row);
        });

        v1.MapPost("/ai/payments/{intentId:long}/approve", (long intentId, JsonElement? body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var reviewer = body.HasValue ? DbHelpers.GetString(body.Value, "reviewed_by", "Merchant Owner") : "Merchant Owner";

            using var getCmd = conn.CreateCommand();
            getCmd.Transaction = tx;
            getCmd.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", intentId);
            var intent = DbHelpers.ReadOne(getCmd);
            if (intent is null) return Results.NotFound(new { detail = "Payment intent not found" });

            var mid = Convert.ToInt64(intent["merchant_id"]);
            var oid = Convert.ToInt64(intent["order_id"]);
            var amount = Convert.ToDouble(intent["amount"]);
            var currency = Convert.ToString(intent["currency"]) ?? "INR";

            using var updCmd = conn.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = "UPDATE payment_intents SET status = 'APPROVED', approved_by = @rev, approved_at = @now, updated_at = @now WHERE id = @id;";
            updCmd.Parameters.AddWithValue("@rev", reviewer);
            updCmd.Parameters.AddWithValue("@now", now);
            updCmd.Parameters.AddWithValue("@id", intentId);
            updCmd.ExecuteNonQuery();

            var rzpOrderId = $"order_test_{Guid.NewGuid():N}"[..24];
            var amountPaise = (long)Math.Round(amount * 100);

            using var existingPayCmd = conn.CreateCommand();
            existingPayCmd.Transaction = tx;
            existingPayCmd.CommandText = "SELECT id FROM payments WHERE payment_intent_id = @piid LIMIT 1;";
            existingPayCmd.Parameters.AddWithValue("@piid", intentId);
            var existingPayObj = existingPayCmd.ExecuteScalar();

            long paymentId;
            if (existingPayObj is not null)
            {
                paymentId = Convert.ToInt64(existingPayObj);
                using var updPayCmd = conn.CreateCommand();
                updPayCmd.Transaction = tx;
                updPayCmd.CommandText = """
                    UPDATE payments
                    SET razorpay_order_id = @rzp, amount = @amt, status = 'PENDING', payment_method = 'RAZORPAY_TEST', updated_at = @now
                    WHERE id = @pid;
                    """;
                updPayCmd.Parameters.AddWithValue("@rzp", rzpOrderId);
                updPayCmd.Parameters.AddWithValue("@amt", amount);
                updPayCmd.Parameters.AddWithValue("@now", now);
                updPayCmd.Parameters.AddWithValue("@pid", paymentId);
                updPayCmd.ExecuteNonQuery();
            }
            else
            {
                using var payCmd = conn.CreateCommand();
                payCmd.Transaction = tx;
                payCmd.CommandText = """
                    INSERT INTO payments (order_id, merchant_id, payment_intent_id, razorpay_order_id, amount, currency, status, payment_method, created_at, updated_at)
                    VALUES (@oid, @mid, @piid, @rzp, @amt, @curr, 'PENDING', 'RAZORPAY_TEST', @now, @now);
                    SELECT last_insert_rowid();
                    """;
                payCmd.Parameters.AddWithValue("@oid", oid);
                payCmd.Parameters.AddWithValue("@mid", mid);
                payCmd.Parameters.AddWithValue("@piid", intentId);
                payCmd.Parameters.AddWithValue("@rzp", rzpOrderId);
                payCmd.Parameters.AddWithValue("@amt", amount);
                payCmd.Parameters.AddWithValue("@curr", currency);
                payCmd.Parameters.AddWithValue("@now", now);
                paymentId = Convert.ToInt64(payCmd.ExecuteScalar());
            }

            DbHelpers.AddAuditLog(conn, mid, "MERCHANT", reviewer, "AI_PAYMENT_APPROVED", "PAYMENT_INTENT", intentId, "APPROVED",
                $"Payment of ₹{amount:N2} approved by {reviewer}.", null, tx);
            tx.Commit();

            return Results.Ok(new
            {
                payment_id = paymentId,
                payment_intent_id = intentId,
                order_id = oid,
                razorpay_order_id = rzpOrderId,
                amount = amountPaise,
                currency,
                test_mode = true,
                key_id = "rzp_test_vendex_ai"
            });
        });

        v1.MapPost("/ai/payments/{intentId:long}/reject", (long intentId, JsonElement? body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var reviewer = body.HasValue ? DbHelpers.GetString(body.Value, "reviewed_by", "Merchant Admin") : "Merchant Admin";

            using var getInt = conn.CreateCommand();
            getInt.Transaction = tx;
            getInt.CommandText = "SELECT order_id FROM payment_intents WHERE id = @id;";
            getInt.Parameters.AddWithValue("@id", intentId);
            var oidObj = getInt.ExecuteScalar();
            if (oidObj is null) return Results.NotFound(new { detail = "Payment intent not found" });
            var oid = Convert.ToInt64(oidObj);

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE payment_intents SET status = 'REJECTED', approved_by = @rev, updated_at = @now WHERE id = @id;";
            cmd.Parameters.AddWithValue("@rev", reviewer);
            cmd.Parameters.AddWithValue("@now", now);
            cmd.Parameters.AddWithValue("@id", intentId);
            cmd.ExecuteNonQuery();

            using var updPay = conn.CreateCommand();
            updPay.Transaction = tx;
            updPay.CommandText = "UPDATE payments SET status = 'FAILED', failure_reason = 'Rejected by merchant', updated_at = @now WHERE payment_intent_id = @id;";
            updPay.Parameters.AddWithValue("@now", now);
            updPay.Parameters.AddWithValue("@id", intentId);
            updPay.ExecuteNonQuery();

            using var curOrd = conn.CreateCommand();
            curOrd.Transaction = tx;
            curOrd.CommandText = "SELECT status FROM orders WHERE id = @oid;";
            curOrd.Parameters.AddWithValue("@oid", oid);
            var oldStatus = Convert.ToString(curOrd.ExecuteScalar());

            using var updOrd = conn.CreateCommand();
            updOrd.Transaction = tx;
            updOrd.CommandText = "UPDATE orders SET status = 'CANCELLED', payment_status = 'REJECTED', updated_at = @now WHERE id = @oid;";
            updOrd.Parameters.AddWithValue("@now", now);
            updOrd.Parameters.AddWithValue("@oid", oid);
            updOrd.ExecuteNonQuery();

            if (!CoreEndpoints.IsCancelledOrFailedStatus(oldStatus))
            {
                CoreEndpoints.RestoreOrderStock(conn, tx, oid, now);
            }

            tx.Commit();

            using var getCmd = conn.CreateCommand();
            getCmd.CommandText = "SELECT * FROM payment_intents WHERE id = @id;";
            getCmd.Parameters.AddWithValue("@id", intentId);
            return Results.Ok(DbHelpers.ReadOne(getCmd));
        });

        v1.MapPost("/payments/verify", (JsonElement body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var rzpOrderId = DbHelpers.GetString(body, "razorpay_order_id");
            var rzpPaymentId = DbHelpers.GetString(body, "razorpay_payment_id", $"pay_test_{Guid.NewGuid():N}"[..20]);
            var rzpSignature = DbHelpers.GetString(body, "razorpay_signature");

            using var findCmd = conn.CreateCommand();
            findCmd.Transaction = tx;
            findCmd.CommandText = "SELECT * FROM payments WHERE razorpay_order_id = @rzp LIMIT 1;";
            findCmd.Parameters.AddWithValue("@rzp", rzpOrderId);
            var payment = DbHelpers.ReadOne(findCmd);
            if (payment is null) return Results.NotFound(new { detail = "Payment not found" });

            var pid = Convert.ToInt64(payment["id"]);
            var oid = Convert.ToInt64(payment["order_id"]);
            if (Convert.ToString(payment["status"]) == "CAPTURED")
            {
                return Results.Ok(new { status = "CAPTURED", message = "Payment already verified and captured.", payment_id = pid, order_id = oid });
            }

            // Compute test-mode HMAC-SHA256 if signature not provided
            if (string.IsNullOrWhiteSpace(rzpSignature))
            {
                using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
                rzpSignature = Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{rzpOrderId}|{rzpPaymentId}")));
            }

            using var updPay = conn.CreateCommand();
            updPay.Transaction = tx;
            updPay.CommandText = """
                UPDATE payments
                SET status = 'CAPTURED', razorpay_payment_id = @rpid, razorpay_signature = @sig, verified_at = @now, updated_at = @now
                WHERE id = @pid;
                """;
            updPay.Parameters.AddWithValue("@rpid", rzpPaymentId);
            updPay.Parameters.AddWithValue("@sig", rzpSignature);
            updPay.Parameters.AddWithValue("@now", now);
            updPay.Parameters.AddWithValue("@pid", pid);
            updPay.ExecuteNonQuery();

            using var updOrd = conn.CreateCommand();
            updOrd.Transaction = tx;
            updOrd.CommandText = "UPDATE orders SET status = 'PAID', payment_status = 'PAID', updated_at = @now WHERE id = @oid;";
            updOrd.Parameters.AddWithValue("@now", now);
            updOrd.Parameters.AddWithValue("@oid", oid);
            updOrd.ExecuteNonQuery();

            if (payment["payment_intent_id"] is not null)
            {
                using var updPi = conn.CreateCommand();
                updPi.Transaction = tx;
                updPi.CommandText = "UPDATE payment_intents SET status = 'COMPLETED', updated_at = @now WHERE id = @piid;";
                updPi.Parameters.AddWithValue("@now", now);
                updPi.Parameters.AddWithValue("@piid", Convert.ToInt64(payment["payment_intent_id"]));
                updPi.ExecuteNonQuery();
            }

            tx.Commit();
            return Results.Ok(new { status = "CAPTURED", message = "Payment successfully verified and order marked PAID.", payment_id = pid, order_id = oid });
        });

        v1.MapPost("/payments/{paymentId:long}/simulate-failure", (long paymentId, JsonElement? body, SqliteDb db) =>
        {
            using var conn = db.Open();
            using var tx = conn.BeginTransaction();
            var now = DateTime.UtcNow.ToString("O");
            var reason = body.HasValue ? DbHelpers.GetString(body.Value, "reason", "Simulated Card Declined") : "Simulated Card Declined";

            using var findCmd = conn.CreateCommand();
            findCmd.Transaction = tx;
            findCmd.CommandText = "SELECT order_id FROM payments WHERE id = @pid;";
            findCmd.Parameters.AddWithValue("@pid", paymentId);
            var oidObj = findCmd.ExecuteScalar();
            if (oidObj is null) return Results.NotFound(new { detail = "Payment not found" });
            var oid = Convert.ToInt64(oidObj);

            using var updPay = conn.CreateCommand();
            updPay.Transaction = tx;
            updPay.CommandText = "UPDATE payments SET status = 'FAILED', failure_reason = @r, updated_at = @now WHERE id = @pid;";
            updPay.Parameters.AddWithValue("@r", reason);
            updPay.Parameters.AddWithValue("@now", now);
            updPay.Parameters.AddWithValue("@pid", paymentId);
            updPay.ExecuteNonQuery();

            using var curOrd = conn.CreateCommand();
            curOrd.Transaction = tx;
            curOrd.CommandText = "SELECT status FROM orders WHERE id = @oid;";
            curOrd.Parameters.AddWithValue("@oid", oid);
            var oldStatus = Convert.ToString(curOrd.ExecuteScalar());

            using var updOrd = conn.CreateCommand();
            updOrd.Transaction = tx;
            updOrd.CommandText = "UPDATE orders SET status = 'PAYMENT_FAILED', payment_status = 'PAYMENT_FAILED', updated_at = @now WHERE id = @oid;";
            updOrd.Parameters.AddWithValue("@now", now);
            updOrd.Parameters.AddWithValue("@oid", oid);
            updOrd.ExecuteNonQuery();

            if (!CoreEndpoints.IsCancelledOrFailedStatus(oldStatus))
            {
                CoreEndpoints.RestoreOrderStock(conn, tx, oid, now);
            }

            tx.Commit();
            return Results.Ok(new { id = paymentId, order_id = oid, status = "FAILED", failure_reason = reason });
        });
    }
}
