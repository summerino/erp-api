using System.Linq.Dynamic.Core;
using Microsoft.EntityFrameworkCore;
using ERP.Common;
using ERP.Common.Extensions;
using ERP.Common.Models;
using ERP.Entity;
using ERP.Entity.Purchase;
using ERP.Web.API.Domain.Interfaces.Purchase;
using ERP.Web.API.Domain.Models.Mobile.Purchase;
using ERP.Web.API.Model.Purchase;
using ERP.Entity.MobileWarehouse;

namespace ERP.Web.API.Domain.Services.Purchase;

public class PurchaseOrderService : GeneralService<PurchaseOrderHeader>, IPurchaseOrderService
{
    public PurchaseOrderService(TenantContext db) : base(db)
    {
    }

    public DataSourceResult GetData(int skip, int take, IEnumerable<Filter> filter, IEnumerable<Sort> sort,
        string search)
    {
        var data = Db.VwPurchaseOrderHeaders.AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            data = DateTime.TryParse(search, out var searchDate)
                ? data.Where(x => x.Date == searchDate)
                : data.Where(x =>
                    x.Code.Contains(search) || x.RequestInitial.Contains(search) || x.SupName.Contains(search) || x.Notes.Contains(search));
        }

        return data.ToDataSourceResult(skip, take, filter, sort);
    }

    public IEnumerable<VwPurchaseOrderDetail> GetDetailData(string code, bool? fullReceived)
    {
        var data = Db.VwPurchaseOrderDetails.Where(x => x.Code == code);

        if (fullReceived.HasValue)
        {
            data = (bool)fullReceived
                ? data.Where(x => x.Qty <= x.QtyRcv)
                : data.Where(x => x.Qty > x.QtyRcv);
        }

        return data.OrderBy(x => x.LineNo);
    }

    public List<dynamic> GetRelatedTransactions(string code)
    {
        var data = from pr in Db.PurchaseReceiveHeaders
                   where pr.TransCode == code && pr.Mark != "V"
                   select new { pr.Code, pr.Date, pr.Mark };

        return data.ToDynamicList();
    }

    public IEnumerable<VwPurchaseOrderHeader> GetInCompleteInvoiceData(string searchBy, string search, string invCode)
    {
        var data = Db.VwPurchaseOrderHeaders.Where(x => new[] { "PR", "CMP" }.Contains(x.Mark));

        if (!string.IsNullOrEmpty(search))
        {
            data = searchBy switch
            {
                "code" => data.Where(x => x.Code.Contains(search)),
                "date" => data.Where(x => x.Date == Convert.ToDateTime(search)),
                "supName" => data.Where(x => x.SupName.Contains(search)),
                _ => data
            };
        }

        data = string.IsNullOrWhiteSpace(invCode)
            ? data.Where(x => Db.PurchaseReceiveHeaders
                .Where(r => r.Mark == "A" && r.SrcTrans == 1)
                .Select(r => r.TransCode).Contains(x.Code))
            : data.Where(x => Db.PurchaseReceiveHeaders
                                  .Where(r => r.Mark == "A" && r.SrcTrans == 1)
                                  .Select(r => r.TransCode).Contains(x.Code) ||
                              Db.PurchaseInvoiceHeaders
                                  .Where(i => i.Code == invCode)
                                  .Select(i => i.PoCode).Contains(x.Code));

        return searchBy switch
        {
            "code" => data.OrderBy(x => x.Code),
            "date" => data.OrderBy(x => x.Date),
            "supName" => data.OrderBy(x => x.SupName),
            _ => data
        };
    }

    public SaveResult Insert(PurchaseOrderRequest data)
    {
        var result = new SaveResult(false);
        var listIdDetail = new List<long>();

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            var (invalid, invalidMessage) = IsSaveAndDateInvalid(data);
            if (invalid)
            {
                result.Message = invalidMessage;
                return result;
            }

            var (isDuplicate, message) = CheckDuplicateDetail(data.ItemDetails);
            if (isDuplicate)
            {
                result.Message = message;
                return result;
            }

            var taxes = Db.Taxes.ToList();
            List<decimal> totalDetail = new();
            List<decimal> totalTax = new();
            List<decimal> totalExemptTax = new();
            List<decimal> totalDpp = new();

            // Get new code
            var newCode = GetNewCode("PO_NUM_FMT", data.Date);

            data.Code = newCode;

            // Insert detail data
            short i = 0;
            foreach (var item in data.ItemDetails)
            {
                var taxData = taxes.FirstOrDefault(x => x.Id == item.TaxId);
                var discHeaderProrate = 0m;
                var sumDetail = data.ItemDetails.Sum(x => (x.UnitPrice - x.Disc) * x.Qty);
                if (data.FinalDiscPercent > 0)
                {
                    var amountPercent = sumDetail * (data.FinalDiscPercent / 100);
                    discHeaderProrate = amountPercent / sumDetail * (item.Qty * (item.UnitPrice - item.Disc));
                    discHeaderProrate /= item.Qty;
                }
                else if (data.FinalDisc > 0)
                {
                    discHeaderProrate = data.FinalDisc / sumDetail * (item.Qty * (item.UnitPrice - item.Disc));
                    discHeaderProrate /= item.Qty;
                }

                if (data.IncludeTax)
                {
                    item.TaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) - ((item.UnitPrice - item.Disc - discHeaderProrate) / (1 + (taxData.Rate / 100)));
                    item.ExemptTaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) - ((item.UnitPrice - item.Disc - discHeaderProrate) / (1 + (taxData.ExemptRate / 100)));
                    item.NettPrice = item.UnitPrice - item.Disc - discHeaderProrate;
                    item.Dpp = item.UnitPrice - item.Disc - discHeaderProrate - item.TaxAmount + item.ExemptTaxAmount;
                }
                else
                {
                    item.TaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) * (taxData.Rate / 100);
                    item.ExemptTaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) * (taxData.ExemptRate / 100);
                    item.NettPrice = item.UnitPrice - item.Disc - discHeaderProrate + item.TaxAmount - item.ExemptTaxAmount;
                    item.Dpp = item.UnitPrice - item.Disc - discHeaderProrate;
                }

                item.FinalDiscHeader = discHeaderProrate;
                item.Total = item.Qty * item.NettPrice;
                totalDetail.Add(item.Total);
                totalTax.Add(item.Qty * item.TaxAmount);
                totalExemptTax.Add(item.Qty * item.ExemptTaxAmount);
                totalDpp.Add(item.Qty * item.Dpp);

                var orderDetail = new PurchaseOrderDetail
                {
                    Code = newCode,
                    LineNo = ++i,
                    ItemId = item.ItemId,
                    UomId = item.UomId,
                    UnitId = item.UnitId,
                    Qty = item.Qty,
                    Length = item.Length,
                    Width = item.Width,
                    Height = item.Height,
                    Weight = item.Weight,
                    DimensionMeasurement = item.DimensionMeasurement,
                    WeightMeasurement = item.WeightMeasurement,
                    QtyRcv = 0,
                    UnitPrice = item.UnitPrice,
                    Disc = item.Disc,
                    FinalDiscHeader = item.FinalDiscHeader,
                    TaxId = item.TaxId,
                    TaxAmount = item.TaxAmount,
                    ExemptTaxAmount = item.ExemptTaxAmount,
                    NettPrice = item.NettPrice,
                    Total = item.Total,
                    Dpp = item.Dpp,
                    Notes = item.Notes,
                    CoaInventory = item.CoaInventory,
                    CoaCogs = item.CoaCogs,
                    CoaPurc = item.CoaPurc,
                    CoaPurcDisc = item.CoaPurcDisc,
                    CoaPurcReturn = item.CoaPurcReturn,
                    Type = 0
                };

                Db.PurchaseOrderDetails.Add(orderDetail);

                if (data.IsPoInv || data.IsPoRcv)
                {
                    Db.SaveChanges();
                    listIdDetail.Add(orderDetail.Id);
                }
            }

            data.SubTotal = totalDetail.Sum();
            data.TaxAmount = totalTax.Sum();
            data.ExemptTaxAmount = totalExemptTax.Sum();
            data.Dpp = totalDpp.Sum();
            data.Total = data.SubTotal;
            Db.PurchaseOrderHeaders.Add(data);

            if (data.IsPoRcv)
            {
                var newRcvCode = GetNewCode("RCV_NUM_FMT", data.RcvDate);

                var newPrcvData = new PurchaseReceiveHeader
                {
                    Code = newRcvCode,
                    Date = data.RcvDate,
                    TransCode = newCode,
                    RefNo = data.RcvRefNo,
                    SrcTrans = 1,
                    SupCode = data.SupCode,
                    ReceiveBy = data.RequestBy,
                    CurrCode = data.CurrCode,
                    Rate = data.Rate,
                    ShipmentFee = data.ShipmentFee,
                    HandlingFee = data.HandlingFee,
                    SubTotal = data.SubTotal,
                    FinalDiscPercent = data.FinalDiscPercent,
                    FinalDisc = data.FinalDisc,
                    IncludeTax = data.IncludeTax,
                    TaxAmount = data.TaxAmount,
                    ExemptTaxAmount = data.ExemptTaxAmount,
                    Total = data.Total,
                    Dpp = data.Dpp,
                    Mark = data.Mark,
                    CreatedBy = data.CreatedBy,
                    CreatedDate = data.CreatedDate,
                    UpdatedBy = data.UpdatedBy,
                    UpdatedDate = data.UpdatedDate
                };

                Db.PurchaseReceiveHeaders.Add(newPrcvData);

                short j = 0;
                foreach (var item in data.ItemDetails)
                {
                    Db.PurchaseReceiveDetails.Add(new PurchaseReceiveDetail
                    {
                        Code = newRcvCode,
                        LineNo = ++j,
                        TransDetailId = listIdDetail[j - 1],
                        ItemId = item.ItemId,
                        UomId = item.UomId,
                        UnitId = item.UnitId,
                        Qty = item.Qty,
                        Length = item.Length,
                        Width = item.Width,
                        Height = item.Height,
                        Weight = item.Weight,
                        DimensionMeasurement = item.DimensionMeasurement,
                        WeightMeasurement = item.WeightMeasurement,
                        UnitPrice = item.UnitPrice,
                        Disc = item.Disc,
                        FinalDiscHeader = item.FinalDiscHeader,
                        TaxId = item.TaxId,
                        TaxAmount = item.TaxAmount,
                        ExemptTaxAmount = item.ExemptTaxAmount,
                        NettPrice = item.NettPrice,
                        Total = item.Total,
                        Dpp = item.Dpp,
                        WarehouseCode = data.WarehouseCode,
                        Type = 0
                    });
                }
            }

            if (data.IsPoInv)
            {

                // Purchase Receive
                var newRcvCode = GetNewCode("RCV_NUM_FMT", data.RcvDate);
                var newPrcvData = new PurchaseReceiveHeader
                {
                    Code = newRcvCode,
                    Date = data.RcvDate,
                    TransCode = newCode,
                    RefNo = data.RcvRefNo,
                    SrcTrans = 1,
                    SupCode = data.SupCode,
                    ReceiveBy = data.RequestBy,
                    CurrCode = data.CurrCode,
                    Rate = data.Rate,
                    ShipmentFee = data.ShipmentFee,
                    HandlingFee = data.HandlingFee,
                    SubTotal = data.SubTotal,
                    FinalDiscPercent = data.FinalDiscPercent,
                    FinalDisc = data.FinalDisc,
                    IncludeTax = data.IncludeTax,
                    TaxAmount = data.TaxAmount,
                    ExemptTaxAmount = data.ExemptTaxAmount,
                    Total = data.Total,
                    Dpp = data.Dpp,
                    Mark = "INV",
                    CreatedBy = data.CreatedBy,
                    CreatedDate = data.CreatedDate,
                    UpdatedBy = data.UpdatedBy,
                    UpdatedDate = data.UpdatedDate
                };

                Db.PurchaseReceiveHeaders.Add(newPrcvData);

                // Purchase Invoice
                var newInvCode = GetNewCode("PI_NUM_FMT", data.InvDate);
                var newPinvData = new PurchaseInvoiceHeader
                {
                    Code = newInvCode,
                    Date = data.InvDate,
                    DueDate = data.InvDueDate,
                    PoCode = newCode,
                    RefNo = data.InvRefNo,
                    SupCode = data.SupCode,
                    CurrCode = data.CurrCode,
                    //PaidAmount = data.Total,
                    Total = data.Total,
                    Notes = data.Notes,
                    Mark = data.Mark,
                    CreatedBy = data.CreatedBy,
                    CreatedDate = data.CreatedDate,
                    UpdatedBy = data.UpdatedBy,
                    UpdatedDate = data.UpdatedDate
                };

                Db.PurchaseInvoiceHeaders.Add(newPinvData);

                short j = 0;
                foreach (var item in data.ItemDetails)
                {
                    Db.PurchaseReceiveDetails.Add(new PurchaseReceiveDetail
                    {
                        Code = newRcvCode,
                        LineNo = ++j,
                        TransDetailId = listIdDetail[j - 1],
                        ItemId = item.ItemId,
                        UomId = item.UomId,
                        UnitId = item.UnitId,
                        Qty = item.Qty,
                        Length = item.Length,
                        Width = item.Width,
                        Height = item.Height,
                        Weight = item.Weight,
                        DimensionMeasurement = item.DimensionMeasurement,
                        WeightMeasurement = item.WeightMeasurement,
                        UnitPrice = item.UnitPrice,
                        Disc = item.Disc,
                        FinalDiscHeader = item.FinalDiscHeader,
                        TaxId = item.TaxId,
                        TaxAmount = item.TaxAmount,
                        ExemptTaxAmount = item.ExemptTaxAmount,
                        NettPrice = item.NettPrice,
                        Total = item.Total,
                        Dpp = item.Dpp,
                        WarehouseCode = data.WarehouseCode,
                        Type = 0
                    });
                }

                Db.PurchaseInvoiceDetails.Add(new PurchaseInvoiceDetail
                {
                    Code = newInvCode,
                    LineNo = 1,
                    RcvCode = newRcvCode,
                    SubTotal = data.Total,
                    FinalDisc = data.FinalDisc,
                    TaxAmount = data.TaxAmount,
                    ExemptTaxAmount = data.ExemptTaxAmount,
                    Total = data.Total,
                    Dpp = data.Dpp
                });
            }

            Db.SaveChanges();

            // Execute sp_update_stock_mutation_from_po
            Db.Database.ExecuteSqlRaw(
                "EXEC sp_update_stock_mutation_from_po {0}, {1}",
                data.Code, data.Date);

            if (data.IsPoRcv || data.IsPoInv)
            {
                var RcvData = Db.PurchaseReceiveHeaders.FirstOrDefault(x => x.TransCode == newCode);

                // Execute sp_update_stock_mutation_from_rcv
                Db.Database.ExecuteSqlRaw(
                    "EXEC sp_update_stock_mutation_from_rcv {0}, {1}, {2}",
                    RcvData.Code, data.RcvDate, newCode);

                // Execute sp_update_po_rcv_qty
                Db.Database.ExecuteSqlRaw("EXEC sp_update_po_rcv_qty {0}", newCode);
            }

            //if (data.IsPoInv)
            //{
            //    var RcvData = Db.PurchaseReceiveHeaders.FirstOrDefault(x => x.TransCode == newCode);

            //    // Execute sp_update_stock_mutation_from_rcv
            //    Db.Database.ExecuteSqlRaw(
            //        "EXEC sp_update_stock_mutation_from_rcv {0}, {1}, {2}",
            //        RcvData.Code, data.Date, newCode);

            //    // Execute sp_update_po_rcv_qty
            //    Db.Database.ExecuteSqlRaw("EXEC sp_update_po_rcv_qty {0}", newCode);

            //    // Update purchase order to closed if all purchase receive are invoiced
            //    if (
            //        !Db.PurchaseReceiveHeaders
            //            .Any(x => x.TransCode == newCode && x.Mark != "INV"))
            //    {
            //        Db.Database.ExecuteSqlRaw(
            //            "UPDATE Purchasing.PurchaseOrderHeader SET Mark='CLS' WHERE Code={0} AND Mark='CMP'", newCode);
            //    }
            //}

            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Data = data.Code;
        result.Message = "Data order pembelian berhasil disimpan.";
        return result;
    }

    public SaveResult Update(PurchaseOrderRequest data)
    {
        var result = new SaveResult(false);
        var listIdDetail = new List<long>();

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            // Checking mark header data
            var oldPOData = Db.PurchaseOrderHeaders.AsNoTracking().FirstOrDefault(x => x.Code == data.Code);
            if (oldPOData.Mark == "V")
            {
                result.Message = "Data order pembelian tidak bisa diubah karena sudah ditandai sebagai void.";
                return result;
            }
            else if (oldPOData.Mark != data.Mark)
            {
                result.Message = "Data order pembelian tidak bisa diubah karena status data tidak sesuai.";
                return result;
            }

            var (invalid, invalidMessage) = IsSaveAndDateInvalid(data);
            if (invalid)
            {
                result.Message = invalidMessage;
                return result;
            }

            var (isDuplicate, message) = CheckDuplicateDetail(data.ItemDetails);
            if (isDuplicate)
            {
                result.Message = message;
                return result;
            }

            //Restore stock mutation
            RestoreWarehouseQty(data.Code);

            var taxes = Db.Taxes.ToList();
            List<decimal> totalDetail = new();
            List<decimal> totalTax = new();
            List<decimal> totalExemptTax = new();
            List<decimal> totalDpp = new();

            data.ApprovedBy = null;
            data.ApprovedDate = null;
            data.ViewedBy = null;
            data.ViewedDate = null;

            // Get detail data that exists in order before
            var delDetails = Db.PurchaseOrderDetails
                .Where(d => d.Code == data.Code && !data.ItemDetails.Select(x => x.Id).Contains(d.Id))
                .ToList();

            // Delete detail data that exists in order before
            Db.PurchaseOrderDetails.RemoveRange(delDetails);

            // Update detail data
            short i = 0;
            foreach (var item in data.ItemDetails)
            {
                var taxData = taxes.FirstOrDefault(x => x.Id == item.TaxId);
                var discHeaderProrate = 0m;
                var sumDetail = data.ItemDetails.Sum(x => (x.UnitPrice - x.Disc) * x.Qty);
                if (data.FinalDiscPercent > 0)
                {
                    var amountPercent = sumDetail * (data.FinalDiscPercent / 100);
                    discHeaderProrate = amountPercent / sumDetail * (item.Qty * (item.UnitPrice - item.Disc));
                    discHeaderProrate /= item.Qty;
                }
                else if (data.FinalDisc > 0)
                {
                    discHeaderProrate = data.FinalDisc / sumDetail * (item.Qty * (item.UnitPrice - item.Disc));
                    discHeaderProrate /= item.Qty;
                }

                if (data.IncludeTax)
                {
                    item.TaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) - ((item.UnitPrice - item.Disc - discHeaderProrate) / (1 + (taxData.Rate / 100)));
                    item.ExemptTaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) - ((item.UnitPrice - item.Disc - discHeaderProrate) / (1 + (taxData.ExemptRate / 100)));
                    item.NettPrice = item.UnitPrice - item.Disc - discHeaderProrate;
                    item.Dpp = item.UnitPrice - item.Disc - discHeaderProrate - item.TaxAmount + item.ExemptTaxAmount;
                }
                else
                {
                    item.TaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) * (taxData.Rate / 100);
                    item.ExemptTaxAmount = (item.UnitPrice - item.Disc - discHeaderProrate) * (taxData.ExemptRate / 100);
                    item.NettPrice = item.UnitPrice - item.Disc - discHeaderProrate + item.TaxAmount - item.ExemptTaxAmount;
                    item.Dpp = item.UnitPrice - item.Disc - discHeaderProrate;
                }

                item.FinalDiscHeader = discHeaderProrate;
                item.Total = item.Qty * item.NettPrice;
                totalDetail.Add(item.Total);
                totalTax.Add(item.Qty * item.TaxAmount);
                totalExemptTax.Add(item.Qty * item.ExemptTaxAmount);
                totalDpp.Add(item.Qty * item.Dpp);

                if (item.Id <= 0)
                {
                    var orderDetail = new PurchaseOrderDetail
                    {
                        Code = item.Code,
                        LineNo = ++i,
                        ItemId = item.ItemId,
                        UomId = item.UomId,
                        UnitId = item.UnitId,
                        Qty = item.Qty,
                        Length = item.Length,
                        Width = item.Width,
                        Height = item.Height,
                        Weight = item.Weight,
                        DimensionMeasurement = item.DimensionMeasurement,
                        WeightMeasurement = item.WeightMeasurement,
                        QtyRcv = 0,
                        UnitPrice = item.UnitPrice,
                        Disc = item.Disc,
                        FinalDiscHeader = item.FinalDiscHeader,
                        TaxId = item.TaxId,
                        TaxAmount = item.TaxAmount,
                        ExemptTaxAmount = item.ExemptTaxAmount,
                        NettPrice = item.NettPrice,
                        Total = item.Total,
                        Dpp = item.Dpp,
                        Notes = item.Notes,
                        CoaInventory = item.CoaInventory,
                        CoaCogs = item.CoaCogs,
                        CoaPurc = item.CoaPurc,
                        CoaPurcDisc = item.CoaPurcDisc,
                        CoaPurcReturn = item.CoaPurcReturn,
                        Type = 0
                    };

                    Db.PurchaseOrderDetails.Add(orderDetail);

                    if (data.IsPoInv || data.IsPoRcv)
                    {
                        Db.SaveChanges();
                        listIdDetail.Add(orderDetail.Id);
                    }
                }
                else
                {
                    item.LineNo = ++i;

                    Db.PurchaseOrderDetails.Update(item);
                    Db.Entry(item).Property(e => e.Code).IsModified = false;

                    if (data.IsPoInv || data.IsPoRcv)
                    {
                        listIdDetail.Add(item.Id);
                    }
                }
            }

            data.SubTotal = totalDetail.Sum();
            data.TaxAmount = totalTax.Sum();
            data.ExemptTaxAmount = totalExemptTax.Sum();
            data.Dpp = totalDpp.Sum();
            data.Total = data.SubTotal;
            // Update header data
            Db.PurchaseOrderHeaders.Update(data);
            Db.Entry(data).Property(e => e.Code).IsModified = false;
            Db.Entry(data).Property(e => e.CreatedBy).IsModified = false;
            Db.Entry(data).Property(e => e.CreatedDate).IsModified = false;

            if (data.IsPoRcv)
            {
                var newRcvCode = GetNewCode("RCV_NUM_FMT", data.RcvDate);

                var newPrcvData = new PurchaseReceiveHeader
                {
                    Code = newRcvCode,
                    Date = data.RcvDate,
                    TransCode = data.Code,
                    RefNo = data.RcvRefNo,
                    SrcTrans = 1,
                    SupCode = data.SupCode,
                    ReceiveBy = data.RequestBy,
                    CurrCode = data.CurrCode,
                    Rate = data.Rate,
                    ShipmentFee = data.ShipmentFee,
                    HandlingFee = data.HandlingFee,
                    SubTotal = data.SubTotal,
                    FinalDiscPercent = data.FinalDiscPercent,
                    FinalDisc = data.FinalDisc,
                    IncludeTax = data.IncludeTax,
                    TaxAmount = data.TaxAmount,
                    ExemptTaxAmount = data.ExemptTaxAmount,
                    Total = data.Total,
                    Dpp = data.Dpp,
                    Mark = data.Mark,
                    CreatedBy = data.CreatedBy,
                    CreatedDate = data.CreatedDate,
                    UpdatedBy = data.UpdatedBy,
                    UpdatedDate = data.UpdatedDate
                };

                Db.PurchaseReceiveHeaders.Add(newPrcvData);

                short j = 0;
                foreach (var item in data.ItemDetails)
                {
                    Db.PurchaseReceiveDetails.Add(new PurchaseReceiveDetail
                    {
                        Code = newRcvCode,
                        LineNo = ++j,
                        TransDetailId = listIdDetail[j - 1],
                        ItemId = item.ItemId,
                        UomId = item.UomId,
                        UnitId = item.UnitId,
                        Qty = item.Qty,
                        Length = item.Length,
                        Width = item.Width,
                        Height = item.Height,
                        Weight = item.Weight,
                        DimensionMeasurement = item.DimensionMeasurement,
                        WeightMeasurement = item.WeightMeasurement,
                        UnitPrice = item.UnitPrice,
                        Disc = item.Disc,
                        FinalDiscHeader = item.FinalDiscHeader,
                        TaxId = item.TaxId,
                        TaxAmount = item.TaxAmount,
                        ExemptTaxAmount = item.ExemptTaxAmount,
                        NettPrice = item.NettPrice,
                        Total = item.Total,
                        Dpp = item.Dpp,
                        WarehouseCode = data.WarehouseCode,
                        Type = 0
                    });
                }
            }

            if (data.IsPoInv)
            {
                // Purchase Receive
                var RcvData = Db.PurchaseReceiveHeaders.Where(x => x.TransCode == data.Code && x.Mark != "V").ToList();
                if (RcvData.Count == 0)
                {
                    var newRcvCode = GetNewCode("RCV_NUM_FMT", data.RcvDate);
                    var newPrcvData = new PurchaseReceiveHeader
                    {
                        Code = newRcvCode,
                        Date = data.RcvDate,
                        TransCode = data.Code,
                        RefNo = data.RcvRefNo,
                        SrcTrans = 1,
                        SupCode = data.SupCode,
                        ReceiveBy = data.RequestBy,
                        CurrCode = data.CurrCode,
                        Rate = data.Rate,
                        ShipmentFee = data.ShipmentFee,
                        HandlingFee = data.HandlingFee,
                        SubTotal = data.SubTotal,
                        FinalDiscPercent = data.FinalDiscPercent,
                        FinalDisc = data.FinalDisc,
                        IncludeTax = data.IncludeTax,
                        TaxAmount = data.TaxAmount,
                        ExemptTaxAmount = data.ExemptTaxAmount,
                        Total = data.Total,
                        Dpp = data.Dpp,
                        Mark = "INV",
                        CreatedBy = data.CreatedBy,
                        CreatedDate = data.CreatedDate,
                        UpdatedBy = data.UpdatedBy,
                        UpdatedDate = data.UpdatedDate
                    };

                    Db.PurchaseReceiveHeaders.Add(newPrcvData);

                    // Purchase Invoice
                    var newInvCode = GetNewCode("PI_NUM_FMT", data.InvDate);
                    var newPinvData = new PurchaseInvoiceHeader
                    {
                        Code = newInvCode,
                        Date = data.InvDate,
                        DueDate = data.InvDueDate,
                        PoCode = data.Code,
                        RefNo = data.InvRefNo,
                        SupCode = data.SupCode,
                        CurrCode = data.CurrCode,
                        //PaidAmount = data.Total,
                        Total = data.Total,
                        Notes = data.Notes,
                        Mark = data.Mark,
                        CreatedBy = data.CreatedBy,
                        CreatedDate = data.CreatedDate,
                        UpdatedBy = data.UpdatedBy,
                        UpdatedDate = data.UpdatedDate
                    };

                    Db.PurchaseInvoiceHeaders.Add(newPinvData);

                    short j = 0;
                    foreach (var item in data.ItemDetails)
                    {
                        Db.PurchaseReceiveDetails.Add(new PurchaseReceiveDetail
                        {
                            Code = newRcvCode,
                            LineNo = ++j,
                            TransDetailId = listIdDetail[j - 1],
                            ItemId = item.ItemId,
                            UomId = item.UomId,
                            UnitId = item.UnitId,
                            Qty = item.Qty,
                            Length = item.Length,
                            Width = item.Width,
                            Height = item.Height,
                            Weight = item.Weight,
                            DimensionMeasurement = item.DimensionMeasurement,
                            WeightMeasurement = item.WeightMeasurement,
                            UnitPrice = item.UnitPrice,
                            Disc = item.Disc,
                            FinalDiscHeader = item.FinalDiscHeader,
                            TaxId = item.TaxId,
                            TaxAmount = item.TaxAmount,
                            ExemptTaxAmount = item.ExemptTaxAmount,
                            NettPrice = item.NettPrice,
                            Total = item.Total,
                            Dpp = item.Dpp,
                            WarehouseCode = data.WarehouseCode,
                            Type = 0
                        });
                    }

                    Db.PurchaseInvoiceDetails.Add(new PurchaseInvoiceDetail
                    {
                        Code = newInvCode,
                        LineNo = 1,
                        RcvCode = newRcvCode,
                        SubTotal = data.Total,
                        FinalDisc = data.FinalDisc,
                        TaxAmount = data.TaxAmount,
                        ExemptTaxAmount = data.ExemptTaxAmount,
                        Total = data.Total,
                        Dpp = data.Dpp
                    });
                }
                else
                {
                    // Purchase Invoice
                    var newInvCode = GetNewCode("PI_NUM_FMT", data.InvDate);
                    var newPinvData = new PurchaseInvoiceHeader
                    {
                        Code = newInvCode,
                        Date = data.InvDate,
                        DueDate = data.InvDueDate,
                        PoCode = data.Code,
                        RefNo = data.InvRefNo,
                        SupCode = data.SupCode,
                        CurrCode = data.CurrCode,
                        PaidAmount = data.Total,
                        Total = data.Total,
                        Notes = data.Notes,
                        Mark = data.Mark,
                        CreatedBy = data.CreatedBy,
                        CreatedDate = data.CreatedDate,
                        UpdatedBy = data.UpdatedBy,
                        UpdatedDate = data.UpdatedDate
                    };

                    Db.PurchaseInvoiceHeaders.Add(newPinvData);

                    short j = 0;
                    foreach (var RcvItem in RcvData)
                    {
                        RcvItem.Date = data.RcvDate;
                        RcvItem.RefNo = data.RcvRefNo;
                        RcvItem.Mark = "INV";
                        RcvItem.UpdatedBy = data.UpdatedBy;
                        RcvItem.UpdatedDate = data.UpdatedDate;

                        Db.PurchaseReceiveHeaders.Update(RcvItem);

                        Db.PurchaseInvoiceDetails.Add(new PurchaseInvoiceDetail
                        {
                            Code = newInvCode,
                            LineNo = ++j,
                            RcvCode = RcvItem.Code,
                            SubTotal = RcvItem.Total,
                            FinalDisc = RcvItem.FinalDisc,
                            TaxAmount = RcvItem.TaxAmount,
                            ExemptTaxAmount = RcvItem.ExemptTaxAmount,
                            Total = RcvItem.Total,
                            Dpp = RcvItem.Dpp
                        });
                    }
                }
            }

            Db.SaveChanges();

            // Execute sp_update_stock_mutation_from_po
            Db.Database.ExecuteSqlRaw(
                "EXEC sp_update_stock_mutation_from_po {0}, {1}",
                data.Code, data.Date);

            if (data.IsPoRcv || data.IsPoInv)
            {
                var rcvData = Db.PurchaseReceiveHeaders.FirstOrDefault(x => x.TransCode == data.Code && x.Mark != "V");

                // Execute sp_update_stock_mutation_from_rcv
                Db.Database.ExecuteSqlRaw(
                    "EXEC sp_update_stock_mutation_from_rcv {0}, {1}, {2}",
                    rcvData?.Code, data.RcvDate, data.Code);

                // Execute sp_update_po_rcv_qty
                Db.Database.ExecuteSqlRaw("EXEC sp_update_po_rcv_qty {0}", data.Code);
            }

            //if (data.IsPoInv)
            //{
            //    var rcvData = Db.PurchaseReceiveHeaders.FirstOrDefault(x => x.TransCode == data.Code);

            //    // Execute sp_update_stock_mutation_from_rcv
            //    Db.Database.ExecuteSqlRaw(
            //        "EXEC sp_update_stock_mutation_from_rcv {0}, {1}, {2}",
            //        rcvData?.Code, data.Date, data.Code);

            //    // Execute sp_update_po_rcv_qty
            //    Db.Database.ExecuteSqlRaw("EXEC sp_update_po_rcv_qty {0}", data.Code);

            //    // Check all purchase receive are invoiced
            //    if (
            //        !Db.PurchaseReceiveHeaders
            //            .Any(x => x.TransCode == data.Code && x.Mark != "INV"))
            //    {
            //        // Update purchase order to closed
            //        Db.Database.ExecuteSqlRaw(
            //            "UPDATE Purchasing.PurchaseOrderHeader SET Mark='CLS' WHERE Code={0} AND Mark='CMP'", data.Code);
            //    }
            //    else
            //    {
            //        // Update purchase order to partial receive or completed
            //        var poMark = Db.PurchaseOrderDetails.Any(x => x.Code == data.Code && x.Qty > x.QtyRcv)
            //            ? "PR"
            //            : "CMP";

            //        Db.Database.ExecuteSqlRaw(
            //            "UPDATE Purchasing.PurchaseOrderHeader SET Mark={0} WHERE Code={1}", poMark, data.Code);
            //    }
            //}

            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Data = data.Code;
        result.Message = "Data order pembelian berhasil diperbarui.";
        return result;
    }

    public SaveResult Delete(string code, int userId)
    {
        var result = new SaveResult(false);

        var data = Db.PurchaseOrderHeaders.Find(code);
        if (data != null)
        {
            // Checking mark header data
            if (data.Mark != "A")
            {
                result.Message = "Data order pembelian tidak bisa ditandai sebagai void karena status bukan \"A\".";
                return result;
            }

            // Update header data
            data.Mark = "V";
            data.UpdatedBy = userId;
            data.UpdatedDate = DateTime.Now;
            data.ViewedBy = null;
            data.ViewedDate = null;

            Db.SaveChanges();

            // Execute sp_update_stock_mutation_from_po
            Db.Database.ExecuteSqlRaw(
                "EXEC sp_update_stock_mutation_from_po {0}, {1}, {2}",
                data.Code, data.Date, true);
        }

        result.Success = true;
        result.Message = "Data order pembelian berhasil ditandai sebagai void.";
        return result;
    }

    public SaveResult Close(string code, int userId)
    {
        var result = new SaveResult(false);

        var data = Db.PurchaseOrderHeaders.Find(code);
        if (data != null)
        {
            // Checking mark header data
            if (data.Mark != "A" && data.Mark != "PR")
            {
                result.Message = "Data order pembelian tidak bisa ditutup karena status bukan \"A\" & \"PR\".";
                return result;
            }

            // Update header data
            data.Mark = "CLS";
            data.UpdatedBy = userId;
            data.UpdatedDate = DateTime.Now;

            Db.SaveChanges();
        }

        result.Success = true;
        result.Message = "Data order pembelian berhasil ditutup.";
        return result;
    }

    private (bool, string) CheckDuplicateDetail(IEnumerable<PurchaseOrderDetail> data)
    {
        var tData = data.GroupBy(x => new { x.ItemId, x.UnitId }).Where(y => y.Count() > 1);
        var errorList = "";
        foreach (var itemData in tData)
        {
            var item = Db.Items.FirstOrDefault(x => x.Id == itemData.Key.ItemId);
            var uom = Db.UoMConversions.FirstOrDefault(x => x.Id == itemData.Key.UnitId);
            errorList += $"&bull; Barang {item.Initial} dengan satuan {uom.UnitEquivalent} tidak dapat duplikat.<br/>";
        }

        return (errorList != "", errorList);
    }

    private (bool, string) IsSaveAndDateInvalid(PurchaseOrderRequest data)
    {
        var result = false;
        var message = "";

        if (data.IsPoRcv && data.RcvDate < data.Date)
        {
            result = true;
            message = "Tanggal Penerimaan Barang tidak boleh lebih kecil dari tanggal Order Pembelian.";
        }
        else if (data.IsPoInv && (data.InvDate < data.Date || data.InvDate < data.RcvDate || data.RcvDate < data.Date))
        {
            result = true;
            message = "Tanggal Penerimaan Barang/Faktur Pembelian tidak boleh lebih kecil dari tanggal Order Pembelian/Penerimaan Barang & Order Pembelian.";
        }

        return (result, message);
    }

    private void RestoreWarehouseQty(string code)
    {
        var POData = Db.StockMutations.AsNoTracking().Where(x => x.RefCode1 == code).ToList();
        foreach (var itemData in POData)
        {
            var whQtyData = new Entity.Inventory.WarehouseQuantity();
            if (itemData.Type == "OI")
            {
                whQtyData = Db.WarehouseQuantities.FirstOrDefault(x => x.WarehouseCode == itemData.WarehouseCode && x.ItemId == itemData.ItemId);
                whQtyData.QtyOnIndent = whQtyData.QtyOnIndent - itemData.BaseQty;
                Db.WarehouseQuantities.Update(whQtyData);
            }
        }
        Db.SaveChanges();
    }

    #region Mobile
    public IEnumerable<PurchaseOrderHeaderModel> GetDataForMobile(DateTime? date, string search, int userId)
    {
        var empId = Db.Users.Where(x => x.Id.Equals(userId)).Select(y => y.EmployeeId).Single();
        var wh = Db.Employees.Where(x => x.Id.Equals(empId)).Select(y => y.WarehouseCode).Single();
        //var mobileReceive = (from mobilePO in Db.MobileReceiveItemHeaders select mobilePO).ToList();

        var dataOrder = (from order in Db.PurchaseOrderHeaders
                         join sup in Db.Suppliers on order.SupCode equals sup.Code
                         join supType in Db.SupplierTypes on sup.TypeId equals supType.Id
                         where order.WarehouseCode.Equals(wh)
                         select new PurchaseOrderHeaderModel
                         {
                             Code = order.Code,
                             Date = order.Date,
                             SupCode = order.SupCode,
                             SupName = sup.Name,
                             SupPhone = sup.Phone,
                             SupTypeId = sup.TypeId,
                             SupTypeName = supType.Name,
                             Mark = order.Mark ?? "",
                             WarehouseCode = order.WarehouseCode ?? "",
                             srcTrans = 1
                         }).AsQueryable();

        dataOrder = dataOrder.Where(x => x.Mark == "A" || x.Mark == "PR");

        var dataRetur = (from retur in Db.PurchaseReturnHeaders
                         join returDetail in Db.PurchaseReturnDetails on retur.Code equals returDetail.Code
                         join sup in Db.Suppliers on retur.SupCode equals sup.Code
                         join supType in Db.SupplierTypes on sup.TypeId equals supType.Id
                         where returDetail.WarehouseCodeIn.Equals(wh)
                         select new PurchaseOrderHeaderModel
                         {
                             Code = retur.Code,
                             Date = retur.Date,
                             SupCode = retur.SupCode,
                             SupName = sup.Name,
                             SupPhone = sup.Phone,
                             SupTypeId = sup.TypeId,
                             SupTypeName = supType.Name,
                             Mark = retur.Mark ?? "",
                             WarehouseCode = returDetail.WarehouseCode ?? "",
                             srcTrans = 2
                         }).AsQueryable();

        dataRetur = dataRetur.Where(x => x.Mark == "A" || x.Mark == "PR");

        var data = dataOrder.Union(dataRetur);

        if (!string.IsNullOrEmpty(search))
        {
            data = data.Where(x => x.Code.Contains(search) || x.SupName.Contains(search));
        }

        if (date != null && date.HasValue)
        {
            data = data.Where(x => x.Date.Equals(date));
        }

        data = data.OrderByDescending(x => x.Date);

        return data;
    }

    public IEnumerable<PurchaseOrderDetailModel> GetDetailDataForMobile(string code, int srcTrans)
    {
        if (srcTrans == 1)
        {
            var data = from order_d in Db.VwPurchaseOrderDetails
                       join order_h in Db.VwPurchaseOrderHeaders on order_d.Code equals order_h.Code
                       join item in Db.Items on order_d.ItemId equals item.Id
                       where order_d.Code.Equals(code) && order_d.Qty > order_d.QtyRcv
                       select new PurchaseOrderDetailModel
                       {
                           Code = order_d.Code,
                           LineNo = order_d.LineNo,
                           ItemId = order_d.ItemId,
                           ItemInitial = item.Initial,
                           ItemName = order_d.ItemName,
                           UnitName = order_d.UnitName,
                           OrderQty = order_d.Qty - (decimal)order_d.QtyRcv,
                           ReceiveQty = 0, // order_d.QtyRcv,
                           TransDetailId = order_d.Id,
                           Type = order_d.Type,
                           UnitId = order_d.UnitId,
                           UomId = order_d.UomId,
                           WarehouseCode = order_h.WarehouseCode ?? ""
                       };

            data = data.OrderBy(x => x.LineNo);

            return data;
        }
        else
        {
            var data = from retur_d in Db.VwPurchaseReturnDetails
                       join item in Db.Items on retur_d.ItemId equals item.Id
                       where retur_d.Code.Equals(code) && retur_d.Qty > retur_d.QtyRcv
                       select new PurchaseOrderDetailModel
                       {
                           Code = retur_d.Code,
                           LineNo = retur_d.LineNo,
                           ItemId = retur_d.ItemId,
                           ItemInitial = item.Initial,
                           ItemName = retur_d.ItemName,
                           UnitName = retur_d.UnitName,
                           OrderQty = retur_d.Qty - retur_d.QtyRcv,
                           ReceiveQty = 0, // retur_d.QtyRcv,
                           TransDetailId = retur_d.Id,
                           Type = 0,
                           UnitId = retur_d.UnitId,
                           UomId = retur_d.UomId,
                           WarehouseCode = retur_d.WarehouseCode ?? ""
                       };

            data = data.OrderBy(x => x.LineNo);

            return data;
        }
    }

    public DataSourceResult GetLogDataForMobile(int skip, int take, IEnumerable<Filter> filter, IEnumerable<Sort> sort, string search, string date, int userId)
    {
        var empId = Db.Users.Where(x => x.Id.Equals(userId)).Select(y => y.EmployeeId).Single();

        var data_order = from rcvHeader in Db.MobileReceiveItemHeaders
                         join po in Db.VwPurchaseOrderHeaders on rcvHeader.TransCode equals po.Code
                         join sup in Db.VwSuppliers on rcvHeader.SupCode equals sup.Code
                         select new ReceiveItemHeaderModel
                         {
                             Code = rcvHeader.Code,
                             Date = rcvHeader.Date,
                             Mark = rcvHeader.Mark,
                             PONumber = po.Code,
                             PODate = po.Date,
                             RcvCode = rcvHeader.RcvCode,
                             ReceiveBy = rcvHeader.ReceiveBy,
                             SrcTrans = rcvHeader.SrcTrans,
                             SupCode = rcvHeader.SupCode,
                             SupName = sup.Name,
                             SupPhone = sup.Phone
                         };
        //data_order = data_order.Where(x => x.Mark == "A" || x.Mark == "APR");

        var data_return = from rcvHeader in Db.MobileReceiveItemHeaders
                          join pr in Db.VwPurchaseReturnHeaders on rcvHeader.TransCode equals pr.Code
                          join sup in Db.VwSuppliers on rcvHeader.SupCode equals sup.Code
                          select new ReceiveItemHeaderModel
                          {
                              Code = rcvHeader.Code,
                              Date = rcvHeader.Date,
                              Mark = rcvHeader.Mark,
                              PONumber = pr.Code,
                              PODate = pr.Date,
                              RcvCode = rcvHeader.RcvCode,
                              ReceiveBy = rcvHeader.ReceiveBy,
                              SrcTrans = rcvHeader.SrcTrans,
                              SupCode = rcvHeader.SupCode,
                              SupName = sup.Name,
                              SupPhone = sup.Phone
                          };

        //data_return = data_return.Where(x => x.Mark == "A" || x.Mark == "APR");

        var data = (data_order.AsQueryable()).Union(data_return.AsQueryable()).Where(x => x.ReceiveBy == empId);

        if (!string.IsNullOrEmpty(search))
        {
            data = data.Where(x => x.Code.Contains(search) || x.SupName.Contains(search));
        }

        if (date != null && date != "")
        {
            var date1 = DateTime.ParseExact(date, "yyyy-MM-dd", null);
            data = data.Where(x => x.Date.Equals(date1));
        }

        data = data.OrderByDescending(x => x.Date).ThenByDescending(x => x.Code);

        return data.ToDataSourceResult(skip, take, filter, sort);
    }

    public IEnumerable<ReceiveItemDetailModel> GetLogDetailDataForMobile(string code, int srcTrans)
    {
        if (srcTrans == 1)
        {
            var poCode = (from header in Db.VwMobileReceiveItemHeaders
                          where header.Code.Equals(code)
                          select header.TransCode).Single();

            var previousRcvDate = (from detail in Db.VwMobileReceiveItemDetails
                                   join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                                   where detail.Code.Equals(code)
                                   select new { header.CreatedDate }).OrderBy(x => x.CreatedDate).LastOrDefault();

            var itemQty = (from detail in Db.VwMobileReceiveItemDetails
                           join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                           join poDetail in Db.VwPurchaseOrderDetails on header.TransCode equals poDetail.Code
                           where (poDetail.ItemId == detail.ItemId || detail.Type.Equals(1)) && detail.Type == 0 && poDetail.Code.Equals(poCode) && header.CreatedDate <= previousRcvDate.CreatedDate
                           group new { detail, poDetail } by new
                           {
                               poDetail.Code,
                               detail.ItemId,
                               poDetail.QtyRcv
                           } into gRcv
                           select new
                           {
                               Code = gRcv.Key.Code,
                               ItemId = gRcv.Key.ItemId,
                               QtyRcv = gRcv.Key.QtyRcv
                           });

            var data = from detail in Db.VwMobileReceiveItemDetails
                       join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                       join poDetail in Db.VwPurchaseOrderDetails on header.TransCode equals poDetail.Code
                       join itmQty in itemQty on poDetail.Code equals itmQty.Code
                       where (poDetail.ItemId == detail.ItemId || detail.Type.Equals(1)) && detail.Code.Equals(code) && itmQty.ItemId.Equals(poDetail.ItemId)
                       group new { detail, header, poDetail, itmQty } by new
                       {
                           Code = detail.Code,
                           Id = detail.Id,
                           ItemId = detail.ItemId,
                           LineNo = detail.LineNo,
                           Qty = detail.Qty,
                           TransDetailId = detail.TransDetailId,
                           Type = detail.Type,
                           UnitId = detail.UnitId,
                           UomId = detail.UomId,
                           UnitEquivalent = detail.UnitName,
                           WarehouseCode = detail.WarehouseCode,
                           ItemInitial = detail.ItemInitial,
                           ItemName = detail.ItemName,
                           QtyOrder = detail.Type == 1 ? 0 : poDetail.Qty,
                           QtyRemain = detail.Type == 1 ? 0 : ((poDetail.Qty) - (header.Mark == "APR" ? itmQty.QtyRcv : (detail.Qty + itmQty.QtyRcv)))
                           //QtyRemain = detail.Type == 1 ? 0 : ((poDetail.Qty) - itmQty.QtyRcv)
                       } into poD
                       select new ReceiveItemDetailModel
                       {
                           Code = poD.Key.Code,
                           Id = poD.Key.Id,
                           ItemId = poD.Key.ItemId,
                           LineNo = poD.Key.LineNo,
                           Qty = poD.Key.Qty,
                           TransDetailId = poD.Key.TransDetailId ?? 0,
                           Type = poD.Key.Type,
                           UnitId = poD.Key.UnitId,
                           UomId = poD.Key.UomId,
                           UnitEquivalent = poD.Key.UnitEquivalent,
                           WarehouseCode = poD.Key.WarehouseCode,
                           ItemInitial = poD.Key.ItemInitial,
                           ItemName = poD.Key.ItemName,
                           QtyOrder = poD.Key.QtyOrder,
                           QtyRemain = poD.Key.QtyRemain
                           //QtyRemain = poD.Key.Type == 1 ? 0 : ((poD.Key.PODetailQty) - poD.Sum(x => x.itmQty.QtyRcv))
                       };

            data = data.Where(x => x.Code.Equals(code)).OrderBy(x => x.LineNo);

            return data.AsQueryable();
        }
        else
        {
            var prCode = (from header in Db.VwMobileReceiveItemHeaders
                          where header.Code.Equals(code)
                          select header.TransCode).Single();

            var previousRcvDate = (from detail in Db.VwMobileReceiveItemDetails
                                   join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                                   where header.Code.Equals(code)
                                   select new { header.CreatedDate }).OrderBy(x => x.CreatedDate).LastOrDefault();

            var itemQty = (from detail in Db.VwMobileReceiveItemDetails
                           join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                           join prDetail in Db.VwPurchaseReturnDetails on header.TransCode equals prDetail.Code
                           where (prDetail.ItemId == detail.ItemId || detail.Type.Equals(1)) && detail.Type == 0 && prDetail.Code.Equals(prCode) && header.CreatedDate <= previousRcvDate.CreatedDate
                           group new { detail, prDetail } by new
                           {
                               prDetail.Code,
                               detail.ItemId,
                               prDetail.QtyRcv
                           } into gRcv
                           select new
                           {
                               Code = gRcv.Key.Code,
                               ItemId = gRcv.Key.ItemId,
                               QtyRcv = gRcv.Key.QtyRcv
                           });

            var data = from detail in Db.VwMobileReceiveItemDetails
                       join header in Db.VwMobileReceiveItemHeaders on detail.Code equals header.Code
                       join prDetail in Db.VwPurchaseReturnDetails on header.TransCode equals prDetail.Code
                       join itmQty in itemQty on prDetail.Code equals itmQty.Code
                       where (prDetail.ItemId == detail.ItemId || detail.Type.Equals(1)) && detail.Code.Equals(code) && itmQty.ItemId.Equals(prDetail.ItemId)
                       group new { detail, header, prDetail, itmQty } by new
                       {
                           Code = detail.Code,
                           Id = detail.Id,
                           ItemId = detail.ItemId,
                           LineNo = detail.LineNo,
                           Qty = detail.Qty,
                           TransDetailId = detail.TransDetailId,
                           Type = detail.Type,
                           UnitId = detail.UnitId,
                           UomId = detail.UomId,
                           UnitEquivalent = detail.UnitName,
                           WarehouseCode = detail.WarehouseCode,
                           ItemInitial = detail.ItemInitial,
                           ItemName = detail.ItemName,
                           QtyOrder = detail.Type == 1 ? 0 : prDetail.Qty,
                           QtyRemain = detail.Type == 1 ? 0 : ((prDetail.Qty) - (header.Mark == "APR" ? itmQty.QtyRcv : (detail.Qty + itmQty.QtyRcv)))
                       } into prD
                       select new ReceiveItemDetailModel
                       {
                           Code = prD.Key.Code,
                           Id = prD.Key.Id,
                           ItemId = prD.Key.ItemId,
                           LineNo = prD.Key.LineNo,
                           Qty = prD.Key.Qty,
                           TransDetailId = prD.Key.TransDetailId ?? 0,
                           Type = prD.Key.Type,
                           UnitId = prD.Key.UnitId,
                           UomId = prD.Key.UomId,
                           UnitEquivalent = prD.Key.UnitEquivalent,
                           WarehouseCode = prD.Key.WarehouseCode,
                           ItemInitial = prD.Key.ItemInitial,
                           ItemName = prD.Key.ItemName,
                           QtyOrder = prD.Key.QtyOrder,
                           QtyRemain = prD.Key.QtyRemain
                       };

            data = data.Where(x => x.Code.Equals(code)).OrderBy(x => x.LineNo);

            return data.AsQueryable();
        }
    }

    public SaveResult InsertForMobile(PurchaseOrderRequestModel data, int userId)
    {
        var result = new SaveResult(false);
        var empId = Db.Users.Where(x => x.Id.Equals(userId)).Select(y => y.EmployeeId).Single();

        // A receipt still waiting for approval blocks a second one (double tap); approved or rejected ones do not, so partial receipts still work.
        if (Db.MobileReceiveItemHeaders.Any(x => x.TransCode == data.TransCode && x.Mark == "A"))
            return new SaveResult(false, "Penerimaan barang sudah pernah disimpan");

        using var transaction = Db.Database.BeginTransaction();
        try
        {
            var date = DateTime.Now;
            var newCode = GetNewCode("MOB_RCV_NUM_FMT", data.Date, empId.ToString());

            data.Code = newCode;

            Db.MobileReceiveItemHeaders.Add(new MobileReceiveItemHeader
            {
                Code = newCode,
                Date = date,
                TransCode = data.TransCode,
                SrcTrans = data.SrcTrans,
                SupCode = data.SupCode,
                ReceiveBy = empId ?? 0,
                SignatureImage = data.SignatureImage,
                Mark = "A",
                CreatedBy = userId,
                CreatedDate = date,
                UpdatedBy = userId,
                UpdatedDate = date
            });

            short i = 0;
            foreach (var rcv in data.PODetails)
            {
                rcv.Code = newCode;
                Db.MobileReceiveItemDetails.Add(new MobileReceiveItemDetail
                {
                    Code = rcv.Code,
                    LineNo = ++i,
                    ItemId = rcv.ItemId,
                    Qty = rcv.Qty,
                    TransDetailId = rcv.Type == 1 ? null : rcv.TransDetailId,
                    Type = rcv.Type,
                    UnitId = rcv.UnitId,
                    UomId = rcv.UomId,
                    WarehouseCode = rcv.WarehouseCode
                });
            }

            Db.SaveChanges();
            transaction.Commit();
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
            return result;
        }

        result.Success = true;
        result.Data = data;
        result.Message = "Penerimaan barang berhasil disimpan.";
        return result;
    }
    #endregion
}