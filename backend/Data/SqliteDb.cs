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
}
