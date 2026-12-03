using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Web.API.Domain.Interfaces.Sales;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ERP.Web.API.Domain.Services.Sales
{
    public class ReleaseOverlimitReportService : IReleaseOverlimitReportService
    {
        private readonly TenantContext _db;
        public ReleaseOverlimitReportService(TenantContext db)
        {
            _db = db;
        }

        public DataSourceResult GetData(string startDate, string endDate, string releasedBy, string custCode, IEnumerable<Sort> sorts)
        {
            var data = _db.ReleaseOverlimitReports.FromSqlRaw(@"SELECT so.Code, so.OverlimitApprovedDate AS ReleasedDate,
                        emp.FirstName AS ReleasedBy, so.OverlimitApprovedReason AS ReleasedReason, so.CustCode, so.CustName, so.Total
                        FROM Sales.VwSalesOrderHeader so
                        LEFT JOIN SystemManagement.[User] sy ON sy.Id = so.OverlimitApprovedBy
                        LEFT JOIN General.Employee emp ON emp.Id = sy.EmployeeId
                        WHERE so.OverlimitApprovedBy IS NOT NULL AND so.OverlimitApprovedDate IS NOT NULL" +
                        (string.IsNullOrEmpty(releasedBy) ? "" : " AND sy.EmployeeId = @releasedBy ") +
                        (string.IsNullOrEmpty(custCode) ? "" : " AND so.CustCode = @custCode "),
                        new SqlParameter("@releasedBy", long.TryParse(releasedBy, out var employeeId) ? employeeId : -1), new SqlParameter("@custCode", custCode ?? "")).ToList();

            if (!string.IsNullOrEmpty(startDate) && !string.IsNullOrEmpty(endDate))
            {
                data = data.Where(x => x.ReleasedDate >= Convert.ToDateTime(startDate) && x.ReleasedDate <= Convert.ToDateTime(endDate)).ToList();
            }
            else if (!string.IsNullOrEmpty(startDate))
            {
                data = data.Where(x => x.ReleasedDate >= Convert.ToDateTime(startDate)).ToList();
            }
            else if (!string.IsNullOrEmpty(endDate))
            {
                data = data.Where(x => x.ReleasedDate <= Convert.ToDateTime(endDate)).ToList();
            }

            return data.AsQueryable().ToDataSourceResult(0, data.Count, null, sorts);
        }
    }
}
