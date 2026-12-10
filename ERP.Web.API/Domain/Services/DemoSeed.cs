using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ERP.Common.Extensions;
using ERP.Entity;
using ERP.Entity.Catalog;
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

    // Shared demo mobile logins (Demo:Password), linked to rows that scripts/seed-demo.mjs creates.
    // The API must start once after seeding to link them; reset-demo.yml restarts it after the seed.
    private const string SalesmanUsername = "penjual@erp.dev";
    private const string WarehouseUsername = "gudang@erp.dev";
    private const string CustomerUsername = "pelanggan@erp.dev";
    public static readonly string[] MobileUsernames = [SalesmanUsername, WarehouseUsername, CustomerUsername];

    // Delete, Void, Close, Change Date, and Unlock.
    private static readonly int[] DeniedActionIds = { 3, 4, 7, 8, 46 };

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
        if (await db.Roles.AnyAsync(x => x.Id == RoleId))
            await GrantAllowedActionsAsync(db);
        if (await db.Users.AnyAsync(x => x.Username == username))
        {
            await LinkMobileAccountsAsync(catalogCtx, db, tenant.Id, password);
            return;
        }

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
            await db.SaveChangesAsync();
            await GrantAllowedActionsAsync(db);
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

    // Idempotent: creates the catalog logins (password re-hashed every start) and links each to its seeded row once that row exists.
    private static async Task LinkMobileAccountsAsync(CatalogContext catalogCtx, TenantContext db, int tenantId, string password)
    {
        var now = DateTime.Now;
        foreach (var (login, employeeInitial) in new[] { (SalesmanUsername, "SLS-RIZKI"), (WarehouseUsername, "GDG-AGUS") })
        {
            var catalogUser = await catalogCtx.Users.SingleOrDefaultAsync(x => x.Username == login);
            if (catalogUser == null)
                catalogCtx.Users.Add(catalogUser = new CatalogUser { Id = Guid.NewGuid(), TenantId = tenantId, Username = login });
            catalogUser.Password = new PasswordHasher<CatalogUser>().HashPassword(catalogUser, password);
            await catalogCtx.SaveChangesAsync();

            var employee = await db.Employees.SingleOrDefaultAsync(x => x.Initial == employeeInitial);
            if (employee == null || await db.Users.AnyAsync(x => x.Username == login))
                continue;
            db.Users.Add(new TenantUser
            {
                CatalogUserId = catalogUser.Id, Username = login, Initial = employee.Initial, Name = $"{employee.FirstName} {employee.LastName}",
                RoleId = RoleId, EmployeeId = employee.Id, MobileSignIn = true, IsActive = true,
                CreatedBy = 1, CreatedDate = now, UpdatedBy = 1, UpdatedDate = now
            });
            await db.SaveChangesAsync();
        }

        var customerUser = await catalogCtx.CustomerUsers.SingleOrDefaultAsync(x => x.Username == CustomerUsername);
        if (customerUser == null)
            catalogCtx.CustomerUsers.Add(customerUser = new CustomerUser { Id = Guid.NewGuid(), TenantId = tenantId, Username = CustomerUsername });
        customerUser.Password = new PasswordHasher<CustomerUser>().HashPassword(customerUser, password);
        await catalogCtx.SaveChangesAsync();

        // UD Grosir Makmur: the seeded customer with the most invoices.
        var customer = await db.Customers.SingleOrDefaultAsync(x => x.Initial == "GR-MAKMUR");
        if (customer != null && customer.CatalogUserId != customerUser.Id)
        {
            customer.MobileSignIn = true;
            customer.MobileUsername = CustomerUsername;
            customer.CatalogUserId = customerUser.Id;
            await db.SaveChangesAsync();
        }
    }

    // Adds any allowed action the demo role lacks, so a changed DeniedActionIds reaches an already seeded database.
    private static async Task GrantAllowedActionsAsync(TenantContext db)
    {
        var granted = await db.RoleMenuActions.Where(x => x.RoleId == RoleId)
            .Select(x => new { x.MenuId, x.ActionId }).ToListAsync();
        var allowed = await db.MenuActions.Where(ma => !DeniedActionIds.Contains(ma.ActionId))
            .Select(ma => new { ma.MenuId, ma.ActionId }).ToListAsync();
        var now = DateTime.Now;
        db.RoleMenuActions.AddRange(allowed.Except(granted).Select(ma => new RoleMenuAction
            { RoleId = RoleId, MenuId = ma.MenuId, ActionId = ma.ActionId, UpdatedBy = 1, UpdatedDate = now }));
        await db.SaveChangesAsync();
    }
}
