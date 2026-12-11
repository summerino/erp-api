using System.Linq.Dynamic.Core;
using ERP.Common;
using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Entity.Purchase;
using ERP.Web.API.Domain.Interfaces.Purchase;
using Microsoft.EntityFrameworkCore;

namespace ERP.Web.API.Domain.Services.Purchase;

public class DebitMemoService : GeneralService<DebitMemo>, IDebitMemoService
{
    public DebitMemoService(TenantContext db)
        : base(db)
    {
    }

    public DataSourceResult GetData(int skip, int take, IEnumerable<Filter> filter, IEnumerable<Sort> sort,
        string search)
    {
        var data = Db.VwDebitMemos.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            data = DateTime.TryParse(search, out var searchDate)
                ? data.Where(x => x.Date == searchDate)
                : data.Where(x =>
                    x.Code.Contains(search) || x.SupName.Contains(search) || x.SrcTransName == search ||
                    x.TransCode.Contains(search));
        }

        return data.ToDataSourceResult(skip, take, filter, sort);
    }

    public DataSourceResult GetDataOutstandingDebitMemo(int skip, int take, IEnumerable<Filter> filter, IEnumerable<Sort> sort,
        string search)
    {
        var data = Db.VwOutstandingDebitMemos.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            data = DateTime.TryParse(search, out var searchDate)
                ? data.Where(x => x.Date == searchDate)
                : data.Where(x =>
                    x.Code.Contains(search));
        }

        return data.ToDataSourceResult(skip, take, filter, sort);
    }

    public List<dynamic> GetRelatedTransactions(string code)
    {
        //var piD = from dt in Db.PurchaseInvoiceDetails
        //          where dt.RcvCode == code
        //          select dt.Code;

        //var data = from piH in Db.PurchaseInvoiceHeaders
        //           where piD.Contains(piH.Code) && piH.Mark == "A"
        //           select new { piH.Code, piH.Date, piH.Total };

        var data = (from h in Db.GeneralCashBankHeaders
            join d in Db.GeneralCashBankDetails on h.Code equals d.Code
            where h.Mark == "A" && d.TransCode == code
            select new
            {
                h.Code,
                h.Date,
                Total = h.Amount
            });
        return data.ToDynamicList();
    }

    public override SaveResult Insert(DebitMemo data)
    {
        var result = new SaveResult(false);

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            // Get new code
            var newCode = GetNewCode("DM_NUM_FMT", data.CreatedDate);

            // Insert data
            data.Code = newCode;
            Db.DebitMemos.Add(data);

            Db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Data = data.Code;
        result.Message = "Data nota debit berhasil disimpan.";
        return result;
    }

    public override SaveResult Update(DebitMemo data)
    {
        var result = new SaveResult(false);

        var oldDMData = Db.DebitMemos.AsNoTracking().FirstOrDefault(x => x.Code == data.Code);
        if (oldDMData.Mark == "V")
        {
            result.Message = "Data nota debit tidak bisa diubah karena sudah ditandai sebagai void.";
            return result;
        }
        else if (oldDMData.Mark != data.Mark)
        {
            result.Message = "Data nota debit tidak bisa diubah karena status data tidak sesuai.";
            return result;
        }

        // Update data
        Db.DebitMemos.Update(data);
        Db.Entry(data).Property(e => e.Code).IsModified = false;
        Db.Entry(data).Property(e => e.SrcTrans).IsModified = false;
        Db.Entry(data).Property(e => e.Used).IsModified = false;
        Db.Entry(data).Property(e => e.Mark).IsModified = false;
        Db.Entry(data).Property(e => e.CreatedBy).IsModified = false;
        Db.Entry(data).Property(e => e.CreatedDate).IsModified = false;

        Db.SaveChanges();

        result.Success = true;
        result.Data = data.Code;
        result.Message = "Data nota debit berhasil diperbarui.";
        return result;
    }

    public SaveResult Delete(string code, int userId)
    {
        var result = new SaveResult(false);

        var data = Db.DebitMemos.Find(code);
        if (data != null)
        {
            // Checking mark header data
            if (data.Mark == "V")
            {
                result.Message = "Data nota debit tidak bisa ditandai sebagai void karena sudah ditandai sebagai void.";
                return result;
            }

            // Update header data
            data.Mark = "V";
            data.UpdatedBy = userId;
            data.UpdatedDate = DateTime.Now;

            Db.SaveChanges();
        }

        result.Success = true;
        result.Message = "Data nota debit berhasil ditandai sebagai void.";
        return result;
    }
}