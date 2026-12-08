using Microsoft.Data.Sqlite;

namespace MerchantCommerceApi.Data;

public class SqliteDb
{
    private readonly string _connectionString;

    public SqliteDb(IWebHostEnvironment env)
        : this(Path.Combine(env.ContentRootPath, "merchant_commerce.db"))
    {
    }

    public SqliteDb(string dbPath)
    {
        _connectionString = $"Data Source={dbPath};Foreign Keys=True;";
    }

    public SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    /// <summary>
    /// Ensures all required SQLite tables exist and seeds initial store data when starting on a fresh database (e.g., Render).
    /// </summary>
    public void EnsureFullSchemaAndSeed()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS merchants (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                email TEXT NOT NULL,
                description TEXT DEFAULT '',
                currency TEXT NOT NULL DEFAULT 'INR',
                is_active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS products (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                description TEXT DEFAULT '',
                category TEXT DEFAULT 'General',
                price REAL NOT NULL,
                currency TEXT NOT NULL DEFAULT 'INR',
                stock_quantity INTEGER NOT NULL DEFAULT 0,
                sku TEXT UNIQUE,
                is_active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS customers (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                email TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS orders (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                customer_id INTEGER NOT NULL,
                status TEXT NOT NULL DEFAULT 'PENDING',
                total_amount REAL NOT NULL DEFAULT 0,
                currency TEXT NOT NULL DEFAULT 'INR',
                payment_status TEXT NOT NULL DEFAULT 'UNPAID',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS order_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id INTEGER NOT NULL,
                product_id INTEGER NOT NULL,
                quantity INTEGER NOT NULL DEFAULT 1,
                unit_price REAL NOT NULL,
                subtotal REAL NOT NULL
            );
            CREATE TABLE IF NOT EXISTS campaigns (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                name TEXT NOT NULL,
                campaign_type TEXT NOT NULL DEFAULT 'BUNDLE',
                status TEXT NOT NULL DEFAULT 'DRAFT',
                discount_percentage REAL NOT NULL DEFAULT 10,
                start_date TEXT,
                end_date TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS approvals (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                action_type TEXT NOT NULL,
                action_id INTEGER,
                title TEXT NOT NULL,
                description TEXT DEFAULT '',
                ai_reasoning TEXT DEFAULT '',
                status TEXT NOT NULL DEFAULT 'PENDING',
                metadata_json TEXT,
                reviewed_by TEXT,
                reviewed_at TEXT,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS audit_logs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                actor_type TEXT NOT NULL,
                actor_id TEXT NOT NULL,
                action TEXT NOT NULL,
                entity_type TEXT NOT NULL,
                entity_id INTEGER,
                status TEXT NOT NULL,
                reason TEXT DEFAULT '',
                metadata_json TEXT,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS merchant_ai_policies (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                merchant_id INTEGER NOT NULL,
                max_discount_percentage REAL NOT NULL DEFAULT 20,
                max_discount_amount REAL NOT NULL DEFAULT 1000,
                max_ai_transaction_amount REAL NOT NULL DEFAULT 5000,
                daily_ai_transaction_limit REAL NOT NULL DEFAULT 25000,
                auto_approve_non_financial INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS payment_intents (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id INTEGER NOT NULL,
                merchant_id INTEGER NOT NULL,
                amount REAL NOT NULL,
                currency TEXT NOT NULL DEFAULT 'INR',
                status TEXT NOT NULL DEFAULT 'PENDING_APPROVAL',
                risk_level TEXT NOT NULL DEFAULT 'LOW',
                reason TEXT DEFAULT '',
                requires_approval INTEGER NOT NULL DEFAULT 1,
                approved_by TEXT,
                approved_at TEXT,
                expires_at TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS payments (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                order_id INTEGER NOT NULL,
                merchant_id INTEGER NOT NULL,
                payment_intent_id INTEGER,
                razorpay_order_id TEXT,
                razorpay_payment_id TEXT,
                razorpay_signature TEXT,
                amount REAL NOT NULL,
                currency TEXT NOT NULL DEFAULT 'INR',
                status TEXT NOT NULL DEFAULT 'PENDING',
                payment_method TEXT DEFAULT 'RAZORPAY_TEST',
                failure_reason TEXT,
                verified_at TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS agent_commerce_sessions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                session_id TEXT NOT NULL,
                trace_id TEXT NOT NULL,
                buyer_id TEXT NOT NULL,
                merchant_id INTEGER NOT NULL,
                status TEXT NOT NULL DEFAULT 'ACTIVE',
                events_json TEXT DEFAULT '[]',
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                expires_at TEXT
            );
            """;
        cmd.ExecuteNonQuery();

        // Ensure legacy/fresh audit_logs tables have the `reason` column expected by DbHelpers.AddAuditLog
        try
        {
            using var alterAuditCmd = conn.CreateCommand();
            alterAuditCmd.CommandText = "ALTER TABLE audit_logs ADD COLUMN reason TEXT DEFAULT '';";
            alterAuditCmd.ExecuteNonQuery();
        }
        catch { /* column already exists */ }

        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM merchants;";
        if (Convert.ToInt64(countCmd.ExecuteScalar() ?? 0) > 0) return;

        var now = DateTime.UtcNow.ToString("O");
        using var tx = conn.BeginTransaction();

        using var mCmd = conn.CreateCommand();
        mCmd.Transaction = tx;
        mCmd.CommandText = """
            INSERT INTO merchants (name, email, description, currency, is_active, created_at, updated_at)
            VALUES ('Chennai Sports Store', 'contact@chennaisports.com', 'Running, fitness, and athletic gear store', 'INR', 1, @now, @now);
            SELECT last_insert_rowid();
            """;
        mCmd.Parameters.AddWithValue("@now", now);
        var mid = Convert.ToInt64(mCmd.ExecuteScalar());

        using var cCmd = conn.CreateCommand();
        cCmd.Transaction = tx;
        cCmd.CommandText = """
            INSERT INTO customers (name, email, created_at, updated_at)
            VALUES ('Ananya Sharma', 'ananya.sharma@example.com', @now, @now);
            """;
        cCmd.Parameters.AddWithValue("@now", now);
        cCmd.ExecuteNonQuery();

        using var pCmd = conn.CreateCommand();
        pCmd.Transaction = tx;
        pCmd.CommandText = """
            INSERT INTO merchant_ai_policies (merchant_id, max_discount_percentage, max_discount_amount, max_ai_transaction_amount, daily_ai_transaction_limit, auto_approve_non_financial, created_at, updated_at)
            VALUES (@mid, 20, 1000, 5000, 25000, 0, @now, @now);
            """;
        pCmd.Parameters.AddWithValue("@mid", mid);
        pCmd.Parameters.AddWithValue("@now", now);
        pCmd.ExecuteNonQuery();

        var seedProducts = new (string Name, string Desc, string Cat, double Price, long Stock, string Sku)[]
        {
            ("Running Shoes", "Lightweight cushioned marathon running shoes", "Footwear", 2499, 36, "CSS-RUN-001"),
            ("Running Socks", "Breathable anti-blister athletic running socks", "Accessories", 299, 50, "CSS-ACC-001"),
            ("Sports T-Shirt", "Quick-dry moisture-wicking training tee", "Apparel", 999, 74, "CSS-APP-001"),
            ("Grip Gym Gloves", "Breathable padded training gloves for gym workouts", "Accessories", 349, 95, "CSS-ACC-002"),
            ("Hydration Sipper Bottle 750ml", "BPA-free leakproof sports water bottle", "Accessories", 249, 120, "CSS-ACC-003"),
            ("EVA Foam Yoga Mat 6mm", "Non-slip cushioned exercise mat with carry strap", "Fitness", 699, 55, "CSS-FIT-004"),
            ("Speed Jump Rope", "Tangle-free steel cable skipping rope", "Fitness", 279, 90, "CSS-FIT-002"),
            ("Resistance Loop Bands (Set of 3)", "Light, medium, and heavy latex mobility bands", "Fitness", 499, 80, "CSS-FIT-003"),
            ("Dry-Fit Training Shorts", "Moisture-wicking athletic shorts with zip pockets", "Apparel", 599, 70, "CSS-APP-002"),
            ("Trail Grip Trainers", "Rugged-sole outdoor training shoes", "Footwear", 1499, 28, "CSS-FTW-003")
        };

        foreach (var sp in seedProducts)
        {
            using var insP = conn.CreateCommand();
            insP.Transaction = tx;
            insP.CommandText = """
                INSERT INTO products (merchant_id, name, description, category, price, currency, stock_quantity, sku, is_active, created_at, updated_at)
                VALUES (@mid, @name, @desc, @cat, @price, 'INR', @stock, @sku, 1, @now, @now);
                """;
            insP.Parameters.AddWithValue("@mid", mid);
            insP.Parameters.AddWithValue("@name", sp.Name);
            insP.Parameters.AddWithValue("@desc", sp.Desc);
            insP.Parameters.AddWithValue("@cat", sp.Cat);
            insP.Parameters.AddWithValue("@price", sp.Price);
            insP.Parameters.AddWithValue("@stock", sp.Stock);
            insP.Parameters.AddWithValue("@sku", sp.Sku);
            insP.Parameters.AddWithValue("@now", now);
            insP.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
