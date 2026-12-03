using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ERP.Common.Extensions;
using ERP.Entity;
using ERP.Entity.General;
using ERP.Entity.SystemManagement;
using CatalogUser = ERP.Entity.Catalog.User;
using TenantUser = ERP.Entity.SystemManagement.User;

namespace ERP.Web.API.Domain.Services;

// Creates the public demo login (Demo:Username / Demo:Password) in the first tenant. Safe to run on every start.
public static class DemoSeed
{
    private const int RoleId = 2;
    private const int UserId = 2; // login looks up the Employee whose Id equals the tenant user's Id

    // Delete, Void, Close, Change Date, Unlock, and Print (Bold Reports needs a licence the demo does not have).
    private static readonly int[] DeniedActionIds = { 3, 4, 7, 8, 41, 46 };

    public static async Task RunAsync(CatalogContext catalogCtx, IClaimService claim, string username, string password)
    {
        var tenant = await catalogCtx.Tenants.OrderBy(x => x.Id).FirstAsync();

        var catalogUser = await catalogCtx.Users.SingleOrDefaultAsync(x => x.Username == username);
        if (catalogUser == null)
        {
            catalogUser = new CatalogUser { Id = Guid.NewGuid(), TenantId = tenant.Id, Username = username };
            catalogCtx.Users.Add(catalogUser);
        }
        // Re-hashed on every start so Demo:Password stays the source of truth.
        catalogUser.Password = new PasswordHasher<CatalogUser>().HashPassword(catalogUser, password);
        await catalogCtx.SaveChangesAsync();

        var options = new DbContextOptionsBuilder<TenantContext>()
            .UseSqlServer(tenant.ConnectionString(catalogCtx.Database.GetConnectionString()))
            .Options;
        await using var db = new TenantContext(options, catalogCtx, claim);
        if (await db.Users.AnyAsync(x => x.Username == username))
            return;

        var now = DateTime.Now;

        // Transactions must be dated on/after DATA_START_DATE and opening stock before it. Start two months back
        // so the demo always shows about three months of history.
        var dataStart = await db.SystemParameters.SingleAsync(x => x.Code == "DATA_START_DATE");
        dataStart.Value = new DateTime(now.Year, now.Month, 1).AddMonths(-2).ToString("yyyy-MM-dd");
        await db.SaveChangesAsync();

        if (!await db.Roles.AnyAsync(x => x.Id == RoleId))
        {
            await db.AddSeedDataAsync("SystemManagement", "Role", "Int32", new List<Role>
            {
                new() { Id = RoleId, Initial = "DEMO", Name = "Demo (no delete/void)", IsActive = true,
                        CreatedBy = 1, CreatedDate = now, UpdatedBy = 1, UpdatedDate = now }
            });
            db.RoleMenus.AddRange(await db.Menus.Select(m => new RoleMenu
                { RoleId = RoleId, MenuId = m.Id, IsActive = true, UpdatedBy = 1, UpdatedDate = now }).ToListAsync());
            db.RoleMenuActions.AddRange(await db.MenuActions
                .Where(ma => !DeniedActionIds.Contains(ma.ActionId))
                .Select(ma => new RoleMenuAction
                    { RoleId = RoleId, MenuId = ma.MenuId, ActionId = ma.ActionId, UpdatedBy = 1, UpdatedDate = now })
                .ToListAsync());
            await db.SaveChangesAsync();
        }

        var existingEmployees = await db.Employees.Select(x => x.Id).ToListAsync();
        var employees = new List<Employee>
            {
                new() { Id = 1, Initial = "ADM", FirstName = "Administrator" },
                new() { Id = UserId, Initial = "DEMO", FirstName = "Demo", LastName = "User" }
            }
            .Where(e => !existingEmployees.Contains(e.Id))
            .Select(e => { e.IsActive = true; e.CreatedBy = 1; e.CreatedDate = now; e.UpdatedBy = 1; e.UpdatedDate = now; return e; })
            .ToList();
        if (employees.Count > 0)
            await db.AddSeedDataAsync("General", "Employee", "Int64", employees);

        await db.AddSeedDataAsync("SystemManagement", "User", "Int32", new List<TenantUser>
        {
            new() { Id = UserId, CatalogUserId = catalogUser.Id, Username = username, Initial = "DEMO",
                    Name = "Demo User", RoleId = RoleId, EmployeeId = UserId, IsActive = true,
                    CreatedBy = 1, CreatedDate = now, UpdatedBy = 1, UpdatedDate = now }
        });
    }
}
