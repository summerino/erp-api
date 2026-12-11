using ERP.Entity;
using ERP.Web.API;
using ERP.Web.API.Domain.Services;

// Back-office API for the web app. The phone app's endpoints live in ERP.Mobile.API; both share ERP.Core.
var builder = WebApplication.CreateBuilder(args);
builder.AddErpCore();

var app = builder.Build();
app.UseErpCore();

// Db migrations run here only, so the mobile API never races this one on schema changes.
// A paused Azure SQL serverless DB answers 40613 while it resumes (up to about a minute), so retry.
for (var attempt = 1; ; attempt++)
try
{
    using var scope = app.Services.CreateScope();

    // Catalog db migrations
    var catalogService = scope.ServiceProvider.GetRequiredService<ICatalogMigrationService>();
    await catalogService.ApplyMigrationAsync();

    // Tenant db migrations in sharding service
    var shardingService = scope.ServiceProvider.GetRequiredService<IShardingService>();
    await shardingService.ApplyMigrationAsync();

    // Public demo login, only when Demo__Username is set
    if (!string.IsNullOrEmpty(builder.Configuration["Demo:Username"]))
        await DemoSeed.RunAsync(
            scope.ServiceProvider.GetRequiredService<CatalogContext>(),
            scope.ServiceProvider.GetRequiredService<IClaimService>(),
            builder.Configuration["Demo:Username"],
            builder.Configuration["Demo:Password"]);
    break;
}
catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 40613 && attempt < 12)
{
    await Task.Delay(TimeSpan.FromSeconds(10));
}

app.Run();
