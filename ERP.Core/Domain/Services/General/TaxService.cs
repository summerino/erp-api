using ERP.Common;
using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Entity.General;
using ERP.Web.API.Domain.Interfaces.General;

namespace ERP.Web.API.Domain.Services.General;

public class TaxService : GeneralService<Tax>, ITaxService
{
    public TaxService(TenantContext db)
        :base(db)
    {
    }

    public DataSourceResult GetData(int skip, int take, IEnumerable<Filter> filters, IEnumerable<Sort> sorts, string search)
    {
        var data = Db.VwTaxes.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            data = data.Where(x =>
                x.Initial.Contains(search) || x.Name.Contains(search) || x.CoaCode.Contains(search) ||
                x.CoaName.Contains(search) || x.Rate.Equals(search));
        }

        return data.ToDataSourceResult(skip, take, filters, sorts);
    }

    public DataSourceResult GetLists(IEnumerable<Filter> filters, IEnumerable<Sort> sorts)
    {
        var data = Db.Taxes.Where(x => x.IsActive);

        return data.ToDataSourceResult(0, -1, filters, sorts);
    }

    public override SaveResult Insert(Tax data)
    {
        var result = new SaveResult(false);

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            // Checking initial already exists or not
            if (IsInitialExists(data.Initial, 0))
            {
                result.Message = "Inisial sudah terdaftar. Tolong gunakan inisial lain.";
                return result;
            }

            // Checking if exempt rate exceed rate value
            if (IsExemptRateExceed(data.ExemptRate, data.Rate))
            {
                result.Message = "Persentase pajak yang dibebaskan tidak boleh lebih besar dari persentase pajak.";
                return result;
            }

            Db.Add(data);

            Db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Data = data.Id;
        result.Message = "Data pajak berhasil disimpan.";
        return result;
    }

    public override SaveResult Update(Tax data)
    {
        var result = new SaveResult(false);

        // Checking initial already exists or not
        if (IsInitialExists(data.Initial, data.Id))
        {
            result.Message = "Inisial sudah terdaftar. Tolong gunakan inisial lain.";
            return result;
        }

        // Checking if exempt rate exceed rate value
        if (IsExemptRateExceed(data.ExemptRate, data.Rate))
        {
            result.Message = "Persentase pajak yang dibebaskan tidak boleh lebih besar dari persentase pajak.";
            return result;
        }

        // Checking usage at item if type is different from original
        if (
            Db.Taxes.Any(x => x.Id == data.Id && x.TypeId != data.TypeId) &&
            Db.Items.Any(x => x.SalesTaxId == data.Id || x.PurchaseTaxId == data.Id))
        {
            result.Message = "Data tipe pajak tidak bisa diubah karena telah digunakan pada data barang.";
            return result;
        }

        // Update data
        Db.Taxes.Update(data);
        Db.Entry(data).Property(e => e.Id).IsModified = false;
        Db.Entry(data).Property(e => e.CreatedBy).IsModified = false;
        Db.Entry(data).Property(e => e.CreatedDate).IsModified = false;

        Db.SaveChanges();

        result.Success = true;
        result.Data = data.Id;
        result.Message = "Data pajak berhasil diperbarui.";
        return result;
    }

    public SaveResult Delete(int id, int userId)
    {
        var result = new SaveResult(false);

        var data = Db.Taxes.Find(id);
        if (data != null)
        {
            // Checking active
            //if (data.IsActive == false)
            //{
            //    result.Message = "Tidak bisa menghapus data pajak karena data sudah dihapus.";
            //    return result;
            //}

            // Checking usage at item
            if (Db.Items.Any(x => x.SalesTaxId == data.Id || x.PurchaseTaxId == data.Id))
            {
                result.Message = "Tidak bisa menghapus data pajak karena telah digunakan pada data barang.";
                return result;
            }

            Db.Taxes.Remove(data);

            Db.SaveChanges();
        }

        result.Success = true;
        result.Message = "Data pajak berhasil dihapus.";
        return result;
    }

    private bool IsInitialExists(string initial, int id)
    {
        return Db.Taxes.Any(x => x.Initial == initial && x.Id != id);
    }
    private bool IsExemptRateExceed(decimal exemptRate, decimal rate)
    {
        return exemptRate > rate;
    }
}