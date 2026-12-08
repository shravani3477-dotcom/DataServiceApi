using System.Data;
using DataServiceApi.Models;
using Microsoft.Data.SqlClient;

namespace DataServiceApi.Data;

public class ProductRepository : IProductRepository
{
    private readonly string _connectionString;

    public ProductRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");
    }

    // ---------------------------------------------------------------
    // CONNECTED MODEL: SqlConnection + SqlCommand + SqlDataReader
    // ---------------------------------------------------------------

    public async Task<int> CreateAsync(Product product)
    {
        const string sql = @"
            INSERT INTO Products (Name, Category, Price, Stock)
            OUTPUT INSERTED.Id
            VALUES (@Name, @Category, @Price, @Stock);";

        await using var conn = new SqlConnection(_connectionString);
        await using var cmd = new SqlCommand(sql, conn);
        AddProductParameters(cmd, product);

        await conn.OpenAsync();
        return (int)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<Product?> GetByIdAsync(int id)
    {
        const string sql = "SELECT Id, Name, Category, Price, Stock FROM Products WHERE Id = @Id;";

        await using var conn = new SqlConnection(_connectionString);
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;

        await conn.OpenAsync();
        await using var reader = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow);

        return await reader.ReadAsync() ? MapProduct(reader) : null;
    }

    public async Task<bool> UpdateAsync(Product product)
    {
        const string sql = @"
            UPDATE Products
            SET Name = @Name, Category = @Category, Price = @Price, Stock = @Stock
            WHERE Id = @Id;";

        await using var conn = new SqlConnection(_connectionString);
        await using var cmd = new SqlCommand(sql, conn);
        AddProductParameters(cmd, product);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = product.Id;

        await conn.OpenAsync();
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task<bool> DeleteAsync(int id)
    {
        const string sql = "DELETE FROM Products WHERE Id = @Id;";

        await using var conn = new SqlConnection(_connectionString);
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;

        await conn.OpenAsync();
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    // ---------------------------------------------------------------
    // DISCONNECTED MODEL: SqlDataAdapter + DataSet
    // Fill() opens and closes the connection itself; the data is then
    // processed in memory without holding the connection.
    // ---------------------------------------------------------------

    public CatalogResult GetCatalog(string? category)
    {
        const string productSql = @"
            SELECT Id, Name, Category, Price, Stock
            FROM Products
            WHERE (@Category IS NULL OR Category = @Category)
            ORDER BY Name;";

        const string summarySql = @"
            SELECT Category,
                   COUNT(*)   AS ProductCount,
                   AVG(Price) AS AveragePrice,
                   SUM(Stock) AS TotalStock
            FROM Products
            WHERE (@Category IS NULL OR Category = @Category)
            GROUP BY Category
            ORDER BY Category;";

        var ds = new DataSet("Catalog");
        var categoryValue = (object?)category ?? DBNull.Value;

        using var conn = new SqlConnection(_connectionString);

        using (var productAdapter = new SqlDataAdapter(productSql, conn))
        {
            productAdapter.SelectCommand.Parameters.Add("@Category", SqlDbType.NVarChar, 50).Value = categoryValue;
            productAdapter.Fill(ds, "Products");
        }

        using (var summaryAdapter = new SqlDataAdapter(summarySql, conn))
        {
            summaryAdapter.SelectCommand.Parameters.Add("@Category", SqlDbType.NVarChar, 50).Value = categoryValue;
            summaryAdapter.Fill(ds, "Summary");
        }

        var products = ds.Tables["Products"]!.AsEnumerable().Select(r => new Product
        {
            Id       = r.Field<int>("Id"),
            Name     = r.Field<string>("Name")!,
            Category = r.Field<string>("Category")!,
            Price    = r.Field<decimal>("Price"),
            Stock    = r.Field<int>("Stock")
        }).ToList();

        var summary = ds.Tables["Summary"]!.AsEnumerable().Select(r => new CategorySummary(
            r.Field<string>("Category")!,
            r.Field<int>("ProductCount"),
            Math.Round(r.Field<decimal>("AveragePrice"), 2),
            r.Field<int>("TotalStock"))).ToList();

        return new CatalogResult(products, summary);
    }

    // ---------------------------------------------------------------
    // TRANSACTION: Orders + OrderItems + Products (stock) are updated
    // atomically. Any failure rolls back everything.
    // ---------------------------------------------------------------

    public async Task<OrderResult> PlaceOrderAsync(CreateOrderRequest request)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync();
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted);

        try
        {
            // 1. Create the order header
            int orderId;
            const string insertOrderSql = @"
                INSERT INTO Orders (CustomerId, TotalAmount)
                OUTPUT INSERTED.Id
                VALUES (@CustomerId, 0);";

            await using (var cmd = new SqlCommand(insertOrderSql, conn, tx))
            {
                cmd.Parameters.Add("@CustomerId", SqlDbType.Int).Value = request.CustomerId;
                orderId = (int)(await cmd.ExecuteScalarAsync())!;
            }

            decimal total = 0;

            foreach (var item in request.Items)
            {
                // 2. Reduce stock only if enough is available (single atomic statement)
                const string stockSql = @"
                    UPDATE Products
                    SET Stock = Stock - @Qty
                    OUTPUT INSERTED.Price
                    WHERE Id = @ProductId AND Stock >= @Qty;";

                decimal unitPrice;
                await using (var cmd = new SqlCommand(stockSql, conn, tx))
                {
                    cmd.Parameters.Add("@Qty", SqlDbType.Int).Value = item.Quantity;
                    cmd.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;

                    var result = await cmd.ExecuteScalarAsync();
                    if (result is null)
                        throw new InvalidOperationException(
                            $"Product {item.ProductId} does not exist or has insufficient stock.");

                    unitPrice = (decimal)result;
                }

                // 3. Insert the order line
                const string itemSql = @"
                    INSERT INTO OrderItems (OrderId, ProductId, Quantity, UnitPrice)
                    VALUES (@OrderId, @ProductId, @Qty, @UnitPrice);";

                await using (var cmd = new SqlCommand(itemSql, conn, tx))
                {
                    cmd.Parameters.Add("@OrderId", SqlDbType.Int).Value = orderId;
                    cmd.Parameters.Add("@ProductId", SqlDbType.Int).Value = item.ProductId;
                    cmd.Parameters.Add("@Qty", SqlDbType.Int).Value = item.Quantity;
                    cmd.Parameters.Add("@UnitPrice", SqlDbType.Decimal).Value = unitPrice;
                    await cmd.ExecuteNonQueryAsync();
                }

                total += unitPrice * item.Quantity;
            }

            // 4. Write the final total
            await using (var cmd = new SqlCommand("UPDATE Orders SET TotalAmount = @Total WHERE Id = @Id;", conn, tx))
            {
                cmd.Parameters.Add("@Total", SqlDbType.Decimal).Value = total;
                cmd.Parameters.Add("@Id", SqlDbType.Int).Value = orderId;
                await cmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
            return new OrderResult(orderId, total);
        }
        catch
        {
            await tx.RollbackAsync();   // nothing is saved if any step fails
            throw;
        }
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    private static void AddProductParameters(SqlCommand cmd, Product p)
    {
        cmd.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = p.Name;
        cmd.Parameters.Add("@Category", SqlDbType.NVarChar, 50).Value = p.Category;
        cmd.Parameters.Add("@Price", SqlDbType.Decimal).Value = p.Price;
        cmd.Parameters.Add("@Stock", SqlDbType.Int).Value = p.Stock;
    }

    private static Product MapProduct(SqlDataReader r) => new()
    {
        Id       = r.GetInt32(r.GetOrdinal("Id")),
        Name     = r.GetString(r.GetOrdinal("Name")),
        Category = r.GetString(r.GetOrdinal("Category")),
        Price    = r.GetDecimal(r.GetOrdinal("Price")),
        Stock    = r.GetInt32(r.GetOrdinal("Stock"))
    };
}
