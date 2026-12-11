using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using ERP.Common;
using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Web.API.Domain.Interfaces.General;
using ERP.Web.API.Domain.Models.General;
using ERP.Web.API.Model.General;
using ERP.Web.API.Model;

namespace ERP.Web.API.Domain.Services.General;

public class ApprovalService : IApprovalService
{
    private readonly TenantContext _tenantCtx;

    public ApprovalService(TenantContext tenantCtx)
    {
        _tenantCtx = tenantCtx;
    }

    public DataSourceResult GetData(int skip, int take, IEnumerable<Filter> filter, IEnumerable<Sort> sort,
        List<int> actionId, string search)
    {
        var data = _tenantCtx.VwApprovals.AsQueryable();

        if (actionId?.Any() ?? false)
        {
            data = data.Where(x => actionId.Contains(x.ActionId));
        }

        if (!string.IsNullOrEmpty(search))
        {
            data = DateTime.TryParse(search, out var searchDate)
                ? data.Where(x => x.Date == searchDate)
                : data.Where(x =>
                    x.Code.Contains(search) || x.Descr.Contains(search) || x.SourceTrans.Contains(search));
        }

        return data.ToDataSourceResult(skip, take, filter, sort);
    }

    public SaveResult SaveChanges(List<ApprovalRequest> data, int userId)
    {
        var result = new SaveResult(false);
        var listQuery = data.Select((item, i) => GenerateQuery(item.ActionId, item.Code, userId, i));
        var parameters = data.Select((item, i) => new SqlParameter($"@code{i}", item.Code ?? "")).ToList();

        var query = string.Join(';', listQuery);
        using var transaction = _tenantCtx.Database.BeginTransaction();
        try
        {
            _tenantCtx.Database.ExecuteSqlRaw(query, parameters);
            transaction.Commit();
        }
        catch (Exception ex) 
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            transaction.Rollback();
        }

        result.Success = true;
        result.Message = "Data persetujuan berhasil di setujui.";
        return result;
    }

    private string GenerateQuery(int actionId, string code, int user, int index) 
    {
        var map = new MapApproval();
        var tableName = "";
        var query = "";
        var temp = map.Approvals.FirstOrDefault(x => x.ActionId == actionId);
        var isDirectInvoice = false;

        if((int)Actions.ApproveSalesInvoice == actionId)
        {
            isDirectInvoice = _tenantCtx.SalesInvoiceHeaders.FirstOrDefault(x => x.Code == code).FromDirectInvoice;
        }

        if (temp != null && isDirectInvoice)
        {
            query = @"UPDATE Sales.SalesOrderHeader SET ApprovedBy='[USER]', ApprovedDate=dbo.udf_current_local_time() WHERE Code=[CODE];
                    UPDATE Sales.SalesDeliveryHeader SET ApprovedBy='[USER]', ApprovedDate=dbo.udf_current_local_time() WHERE Code=[CODE];
                    UPDATE Sales.SalesInvoiceHeader SET ApprovedBy='[USER]', ApprovedDate=dbo.udf_current_local_time() WHERE Code=[CODE]";
        }
        else if (temp != null) 
        {
            query = "UPDATE [TABLE] SET ApprovedBy='[USER]', ApprovedDate=dbo.udf_current_local_time() WHERE Code=[CODE]";
            tableName = temp.TableName;
        }

        query = query.Replace("[TABLE]", tableName).Replace("[CODE]", $"@code{index}").Replace("[USER]", user.ToString());

        return query;
    }
}