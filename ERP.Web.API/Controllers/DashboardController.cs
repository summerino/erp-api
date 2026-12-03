using ERP.Entity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.Web.API.Controllers;

// Totals for the home dashboard: approved, non-void invoices of the last three months.
// shortcut: amounts are summed as-is (the demo trades only in IDR); convert by CurrCode if other currencies get used.
[Route("[controller]")]
[ApiController]
public class DashboardController : ControllerBase
{
    private const int Months = 3; // the demo seed covers about three months
    private readonly TenantContext _db;

    public DashboardController(TenantContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var today = DateTime.Now.Date;
        var thisMonth = new DateTime(today.Year, today.Month, 1);
        var from = thisMonth.AddMonths(1 - Months);

        var sales = _db.VwSalesInvoiceHeaders.Where(x => x.Mark != "V" && x.ApprovedBy != null);
        var purchases = _db.PurchaseInvoiceHeaders.Where(x => x.Mark != "V" && x.ApprovedBy != null);

        var salesByMonth = await sales.Where(x => x.Date >= from)
            .GroupBy(x => new { x.Date.Year, x.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(x => x.Total) })
            .ToListAsync();
        var purchasesByMonth = await purchases.Where(x => x.Date >= from)
            .GroupBy(x => new { x.Date.Year, x.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(x => x.Total) })
            .ToListAsync();

        var monthly = Enumerable.Range(0, Months).Select(i => from.AddMonths(i)).Select(m => new
        {
            Month = m.ToString("yyyy-MM"),
            Sales = salesByMonth.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Total),
            Purchases = purchasesByMonth.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Total)
        }).ToList();

        var topCustomers = await sales.Where(x => x.Date >= from)
            .GroupBy(x => x.CustName)
            .Select(g => new { Name = g.Key, Total = g.Sum(x => x.Total) })
            .OrderByDescending(x => x.Total)
            .Take(5)
            .ToListAsync();

        var receivables = await sales
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Paid = g.Sum(x => x.PaidAmount),
                NotDue = g.Where(x => x.DueDate >= today).Sum(x => x.Total - x.PaidAmount),
                Overdue = g.Where(x => x.DueDate < today).Sum(x => x.Total - x.PaidAmount)
            })
            .SingleOrDefaultAsync();

        var current = monthly[^1];
        return Ok(new
        {
            SalesThisMonth = current.Sales,
            PurchasesThisMonth = current.Purchases,
            Outstanding = (receivables?.NotDue ?? 0) + (receivables?.Overdue ?? 0),
            Customers = await _db.Customers.CountAsync(x => x.IsActive),
            Monthly = monthly,
            TopCustomers = topCustomers,
            Receivables = new { Paid = receivables?.Paid ?? 0, NotDue = receivables?.NotDue ?? 0, Overdue = receivables?.Overdue ?? 0 }
        });
    }
}
