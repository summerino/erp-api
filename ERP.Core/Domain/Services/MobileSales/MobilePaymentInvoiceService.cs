using ERP.Common;
using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Entity.Finance;
using ERP.Entity.MobileSales;
using ERP.Web.API.Domain.Interfaces.MobileSales;
using ERP.Web.API.Model.MobileSales;
using Microsoft.EntityFrameworkCore;

namespace ERP.Web.API.Domain.Services.MobileSales;

public class MobilePaymentInvoiceService : GeneralService<MobilePaymentInvoice>, IMobilePaymentInvoiceService
{
    public MobilePaymentInvoiceService(TenantContext db)
        :base(db)
    {

    }

    public SaveResult Approve(MobilePaymentInvoiceApproveRequest data, int userId)
    {
        var result = new SaveResult(false);

        if (!data.Data.Any())
            return new SaveResult(false, "Tidak ada data yang di proses");

        var mpiData = Db.MobilePaymentInvoices.Where(x => data.Data.Select(y => y.Code).Contains(x.Code)).ToList();

        if (mpiData.Any(x => x.Mark != "A"))
            return new SaveResult(false, "Tidak dapat menyetujui data yang sudah disetujui atau ditolak");

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            foreach (var item in mpiData)
            {
                var vlData = Db.MobileVisitLogs.FirstOrDefault(x => x.Code == item.VisitLogCode);
                if(vlData != null)
                {
                    if (vlData.VisitOrderCode == null && (vlData.Scheduled || !vlData.Scheduled) && vlData.ApprovedBy == null)
                    {
                        result.Message = $"Data catatan kunjungan mobile {item.VisitLogCode} harus di approve terlebih dahulu.";
                        return result;
                    }

                    var voData = Db.VisitOrders.FirstOrDefault(x => x.Code == vlData.VisitOrderCode);
                    if (voData == null)
                    {
                        result.Message = $"Data perintah kunjungan {vlData.VisitOrderCode} tidak ada.";
                        return result;
                    }

                    if (item.SrcTrans == "INV")
                    {
                        var voiData = Db.VisitOrderInvoices.FirstOrDefault(x => x.Code == voData.Code && x.InvCode == item.TransCode);
                        if (voiData == null)
                        {
                            result.Message = $"Data perintah kunjungan {vlData.VisitOrderCode} - {item.TransCode} tidak ada.";
                            return result;
                        }

                        voiData.Collecting = (item.NotesFailCollect == null);
                        voiData.FailCollect = (item.NotesFailCollect != null);
                        voiData.NotesFailCollect = item.NotesFailCollect;
                        Db.VisitOrderInvoices.Update(voiData);
                    }
                    else if (item.SrcTrans == "ORD")
                    {
                        var voiData = Db.MobileOrderHeaders.FirstOrDefault(x => x.Code == item.TransCode);
                        if (voiData == null)
                        {
                            result.Message = $"Data pesanan mobile {item.TransCode} tidak ada.";
                            return result;
                        }

                        switch (voiData.Mark)
                        {
                            case "A":
                                result.Message = $"Data pesanan mobile {item.TransCode} status masih aktif (belum disetujui).";
                                return result;

                            case "REJ":
                                result.Message = $"Data pesanan mobile {item.TransCode} status ditolak.";
                                return result;
                        }
                    }

                    item.Mark = "APR";
                    item.ApprovedBy = userId;
                    item.ApprovedDate = DateTime.Now;
                    Db.MobilePaymentInvoices.Update(item);

                    Db.SaveChanges();
                }
                else
                {
                    result.Message = $"Data catatan kunjungan mobile {item.VisitLogCode} tidak ada.";
                    return result;
                }
            }

            var groupedData = mpiData
                .GroupBy(x => new { x.CoaCode, x.Date })
                .Select(x => 
                    new {
                        x.Key.CoaCode,
                        x.Key.Date,
                        Codes = string.Join(",", x.Select(y => y.Code)),
                        Details = x.ToList()
                    });

            var mapOrdAmount = new List<(string, decimal)>();

            foreach (var item in groupedData)
            {
                var newCode = GetNewCode("CB_NUM_FMT", item.Date);
                var useRefCode = Db.SystemParameters.FirstOrDefault(x => x.Code == "MOB_PYMT_REF_IN_NOTES_WHEN_APPROVE").Value == "1";

                var headCBData = new GeneralCashBankHeader
                {
                    Code = newCode,
                    Type = "D",
                    Date = item.Date,
                    CoaCode = item.CoaCode,
                    CurrCode = "IDR",
                    Rate = 1,
                    Amount = item.Details.Sum(x => x.Amount),
                    Notes = data.Notes != null ? data.Notes + (useRefCode ? $" ({item.Codes})" : $"") : $"Terbentuk dari Pembayaran Mobile {item.Codes}",
                    Mark = "A",
                    CreatedBy = userId,
                    CreatedDate = DateTime.Now,
                    UpdatedBy = userId,
                    UpdatedDate = DateTime.Now,
                    ApprovedBy = userId,
                    ApprovedDate = DateTime.Now
                };
                Db.GeneralCashBankHeaders.Add(headCBData);

                short i = 0;
                foreach (var itemDetail in item.Details)
                {
                    var cusData = Db.Customers.FirstOrDefault(x => x.Code == itemDetail.CustCode);
                    var ordData = Db.MobileOrderHeaders.FirstOrDefault(x => x.Code == itemDetail.TransCode);
                    var defaultARCoa = Db.SystemParameters.FirstOrDefault(x => x.Code == "AR_COA");

                    var detailCBData = new GeneralCashBankDetail
                    {
                        Code = newCode,
                        LineNo = ++i,
                        Type = "AR",
                        TransCode = itemDetail.SrcTrans == "ORD" ? ordData?.SalesOrderCode ?? "" : itemDetail.TransCode,
                        CoaCode = defaultARCoa.Value,
                        CurrCode = "IDR",
                        Rate = 1,
                        Amount = itemDetail.Amount,
                        TypeAmount = "C",
                        TransAmount = itemDetail.Amount,
                        Notes = cusData.Name,
                        Src = "SI"
                    };
                    Db.GeneralCashBankDetails.Add(detailCBData);

                    var queries = new List<string>
                    {
                        $"update General.Customer set CreditUsed= (CreditUsed - {itemDetail.Amount}) where code = '{itemDetail.CustCode}'"
                    };

                    var header = Db.SalesInvoiceHeaders.SingleOrDefault(x => x.Code == (itemDetail.SrcTrans == "ORD" ? ordData.SalesOrderCode ?? "" : itemDetail.TransCode));
                    if (header == null) continue;
                    var endAmount = header.Total - (header.PaidAmount + mapOrdAmount.Where(x => x.Item1.Equals(header.Code)).Sum(x => x.Item2) + itemDetail.Amount);
                    if (endAmount < 0)
                    {
                        result.Message = $"Data pembayaran mobile {item.Codes} tidak dapat diproses. Karena nilai sisa faktur akan menjadi minus.";
                        return result;
                    }
                    var mark = header.Total == endAmount ? "CMP" : "PP";
                    mapOrdAmount.Add((header.Code, itemDetail.Amount));

                    queries.Add(
                        $"UPDATE Sales.SalesInvoiceHeader SET PaidAmount= PaidAmount + '{itemDetail.Amount}', Mark='{mark}' WHERE Code='{(itemDetail.SrcTrans == "ORD" ? ordData.SalesOrderCode ?? "" : itemDetail.TransCode)}';");

                    var detail = Db.SalesInvoiceDetails.Where(x => x.Code == (itemDetail.SrcTrans == "ORD" ? ordData.SalesOrderCode ?? "" : itemDetail.TransCode));
                    foreach (var item2 in detail)
                    {
                        var proRateValue = (header.PaidAmount + mapOrdAmount.Where(x => x.Item1.Equals(header.Code)).Sum(x => x.Item2) + + itemDetail.Amount) * item2.Total / header.Total;
                        queries.Add(
                            $"UPDATE Sales.SalesDeliveryHeader SET PaidAmount= PaidAmount + '{proRateValue}' WHERE Code='{item2.DoCode}';");
                    }

                    var query = string.Join("", queries);
                    Db.Database.ExecuteSqlRaw(query);
                }
                Db.SaveChanges();
            }
            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Message = "Data pembayaran mobile berhasil disetujui.";
        return result;
    }

    public DataSourceResult GetData(int skip, int take, IEnumerable<Filter> filters, IEnumerable<Sort> sorts, string search)
    {
        var data = Db.VwMobilePaymentInvoices.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            data = DateTime.TryParse(search, out var searchDate)
                ? data.Where(x => x.Date == searchDate)
                : data.Where(x =>
                    x.Code.Contains(search) || x.SalesmanInitial.Contains(search) || x.SalesmanName.Contains(search)
                    || x.CustomerInitial.Contains(search) || x.CustomerName.Contains(search) || x.CoaName.Contains(search)
                    || x.Mark.Contains(search) || x.Status.Contains(search) || x.VisitLogCode.Contains(search)
                    || x.CoaCode.Contains(search));
        }

        return data.ToDataSourceResult(skip, take, filters, sorts);
    }

    public SaveResult Reject(List<MobilePaymentInvoice> data, int userId)
    {
        var result = new SaveResult(false);

        if (!data.Any())
            return new SaveResult(false, "Tidak ada data yang di proses");

        if (data.Any(x => x.Mark != "A"))
            return new SaveResult(false, "Tidak dapat menolak data yang sudah disetujui atau ditolak");

        foreach (var item in data)
        {
            var vlData = Db.MobilePaymentInvoices.FirstOrDefault(x => x.Code == item.Code);
            vlData.RejectedBy = userId;
            vlData.RejectedDate = DateTime.Now;
            vlData.Mark = "REJ";
            Db.MobilePaymentInvoices.Update(vlData);
        }

        Db.SaveChanges();

        result.Success = true;
        result.Message = "Data pembayaran mobile berhasil ditolak.";
        return result;
    }
}