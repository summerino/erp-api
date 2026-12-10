using ERP.Entity;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ERP.Entity.Migrations.TenantMigrations
{
    // Two data-drift fixes:
    // 1. vwDebitCreditPayment used UNION, which dropped equal payments on one invoice, and left out the tax
    //    of down payments applied to a sales invoice (SalesInvoiceService adds it to PaidAmount).
    // 2. The stock procedures declared @Qty as plain decimal (whole numbers), and their loop applied one
    //    StockMutation row per key but deleted all rows with that key. Rows are now summed per key first.
    [DbContext(typeof(TenantContext))]
    [Migration("20261209120000_FixPaymentsViewAndStockQty")]
    public partial class FixPaymentsViewAndStockQty : Migration
    {
        private const string Marker = "#tmp_wq_sum";

        // Procedure name and the non-quantity columns its #tmp_wq holds.
        private static readonly (string Proc, string Keys)[] StockProcs =
        {
            ("sp_update_stock_mutation_from_do", "WarehouseCode, ItemId, [Type], UnitId, SrcName"),
            ("sp_update_stock_mutation_from_po", "WarehouseCode, ItemId, UnitId"),
            ("sp_update_stock_mutation_from_pr", "WarehouseCode, ItemId, UnitId"),
            ("sp_update_stock_mutation_from_rcv", "WarehouseCode, ItemId, UnitId, [Type]"),
            ("sp_update_stock_mutation_from_si", "WarehouseCode, ItemId, UnitId, SrcName"),
            ("sp_update_stock_mutation_from_so", "WarehouseCode, ItemId, UnitId, SrcName"),
            ("sp_update_stock_mutation_from_sr", "WarehouseCode, ItemId, UnitId"),
        };

        private static string SumBlock(string keys) =>
            $"SELECT {keys}, SUM(BaseQty) AS BaseQty INTO {Marker} FROM #tmp_wq GROUP BY {keys}; " +
            $"DELETE #tmp_wq; INSERT INTO #tmp_wq ({keys}, BaseQty) SELECT {keys}, BaseQty FROM {Marker}; " +
            $"DROP TABLE {Marker};\n\t";

        // Rewrites the live procedure text: CREATE -> ALTER, then one REPLACE. Skips procedures already done.
        private static string Rewrite(string proc, string from, string to, bool applied) => $@"
DECLARE @def nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.{proc}'));
IF @def IS NOT NULL AND CHARINDEX(N'{Marker}', @def) {(applied ? "= 0" : "> 0")}
BEGIN
    SET @def = STUFF(@def, CHARINDEX(N'CREATE PROCEDURE', @def), LEN(N'CREATE PROCEDURE'), N'ALTER PROCEDURE');
    SET @def = REPLACE(@def, N'{from.Replace("'", "''")}', N'{to.Replace("'", "''")}');
    EXEC sp_executesql @def;
END";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PaymentsView("UNION ALL", "CreditMemoAmount + CreditMemoTaxAmount"));

            foreach (var (proc, keys) in StockProcs)
                migrationBuilder.Sql(Rewrite(proc, "DECLARE @Qty decimal", SumBlock(keys) + "DECLARE @Qty decimal(18,6)", true));
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PaymentsView("UNION", "CreditMemoAmount"));

            foreach (var (proc, keys) in StockProcs)
                migrationBuilder.Sql(Rewrite(proc, SumBlock(keys) + "DECLARE @Qty decimal(18,6)", "DECLARE @Qty decimal", false));
        }

        private static string PaymentsView(string union, string invoiceCreditAmount) => $@"CREATE OR ALTER VIEW [Finance].[vwDebitCreditPayment]
AS
	SELECT h.Code, TransCode, d.Amount, TypeAmount
	FROM Finance.GeneralCashBankHeader h
	JOIN Finance.GeneralCashBankDetail d
		ON h.Code = d.Code
	WHERE h.Mark = 'A'
	{union}
	SELECT DebitMemoCode AS Code, InvCode AS TransCode, DebitMemoAmount AS Amount, 'D' AS TypeAmount
	FROM Purchasing.PurchaseInvoiceDebitMemo
	{union}
	SELECT CreditMemoCode AS Code, InvCode AS TransCode, {invoiceCreditAmount} AS Amount, 'C' AS TypeAmount
	FROM Sales.SalesInvoiceCreditMemo
	{union}
	SELECT InvCode AS Code, DebitMemoCode AS TransCode, DebitMemoAmount AS Amount, 'C' AS TypeAmount
	FROM Purchasing.PurchaseInvoiceDebitMemo
	{union}
	SELECT InvCode AS Code, CreditMemoCode AS TransCode, CreditMemoAmount AS Amount, 'D' AS TypeAmount
	FROM Sales.SalesInvoiceCreditMemo";
    }
}
