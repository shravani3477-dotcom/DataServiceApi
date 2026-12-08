# DataServiceApi - ADO.NET Data Service with Caching and Web API

## Run
1. Open `Database/ShopDb.sql` in SSMS and execute it (creates ShopDb with sample data).
2. Edit `ConnectionStrings:DefaultConnection` in `appsettings.json` if your SQL Server is not `localhost`.
3. In this folder run: `dotnet restore` then `dotnet run`
4. Open `https://localhost:<port>/swagger` to test.

## Endpoints
| Method | URL | Notes |
|---|---|---|
| GET | /api/products?category=Electronics | Disconnected (SqlDataAdapter + DataSet), cached |
| GET | /api/products/{id} | Connected (SqlDataReader), cached |
| POST | /api/products | Create, clears catalog cache |
| PUT | /api/products/{id} | Update |
| DELETE | /api/products/{id} | Delete |
| POST | /api/orders | Multi-table transaction with rollback |

## Cache expiry
Change `CacheSettings` in `appsettings.json` (minutes). No code change needed.
