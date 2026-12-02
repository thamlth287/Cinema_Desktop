using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class ManagerRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Refunds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    RequestedBy = table.Column<int>(type: "int", nullable: false),
                    TerminalId = table.Column<int>(type: "int", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    DecidedBy = table.Column<int>(type: "int", nullable: true),
                    DecidedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Refunds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Refunds_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_OrderId",
                table: "Refunds",
                column: "OrderId",
                unique: true,
                filter: "[Status] <> 'Rejected'");
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_RevenueDaily AS
                WITH movements AS (
                  SELECT o.CinemaId,o.BusinessDate,o.TicketAmount,o.ProductAmount,o.DiscountAmount,o.NetAmount,CAST(0 AS decimal(18,0)) RefundAmount,1 PaidCount
                  FROM dbo.Orders o WHERE o.Status='Paid' OR EXISTS(SELECT 1 FROM dbo.Refunds r WHERE r.OrderId=o.Id AND r.Status='Approved')
                  UNION ALL
                  SELECT o.CinemaId,r.BusinessDate,-o.TicketAmount,-o.ProductAmount,-o.DiscountAmount,-r.Amount,r.Amount,0
                  FROM dbo.Refunds r JOIN dbo.Orders o ON o.Id=r.OrderId WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,c.IsDemo IsDemoData,m.BusinessDate,
                 DATEFROMPARTS(YEAR(m.BusinessDate),MONTH(m.BusinessDate),1) BusinessMonth,
                 SUM(m.TicketAmount) TicketRevenue,SUM(m.ProductAmount) FnBRevenue,SUM(m.DiscountAmount) DiscountAmount,
                 SUM(m.RefundAmount) RefundAmount,SUM(m.NetAmount) NetRevenue,SUM(CONVERT(bigint,m.PaidCount)) PaidOrderCount
                FROM movements m JOIN dbo.Cinemas c ON c.Id=m.CinemaId GROUP BY c.RegionId,c.Id,c.Name,c.IsDemo,m.BusinessDate
                """);
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_ProductSales AS
                WITH movements AS (
                 SELECT o.Id,o.CinemaId,o.BusinessDate,1 Sign FROM dbo.Orders o WHERE o.Status='Paid' OR EXISTS(SELECT 1 FROM dbo.Refunds r WHERE r.OrderId=o.Id AND r.Status='Approved')
                 UNION ALL SELECT o.Id,o.CinemaId,r.BusinessDate,-1 FROM dbo.Orders o JOIN dbo.Refunds r ON r.OrderId=o.Id WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,m.BusinessDate,DATEFROMPARTS(YEAR(m.BusinessDate),MONTH(m.BusinessDate),1) BusinessMonth,
                 p.Name ProductName,p.Category,p.IsCombo,SUM(m.Sign*i.Quantity) QuantitySold,SUM(m.Sign*i.LineTotal) FnBNetRevenue
                FROM movements m JOIN dbo.OrderItems i ON i.OrderId=m.Id JOIN dbo.Products p ON p.Id=i.ProductId JOIN dbo.Cinemas c ON c.Id=m.CinemaId
                WHERE i.Kind='Product' GROUP BY c.RegionId,c.Id,c.Name,m.BusinessDate,p.Id,p.Name,p.Category,p.IsCombo
                """);
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_OperationalExceptions AS
                WITH events AS (
                 SELECT a.CinemaId,a.EmployeeId,CONVERT(date,DATEADD(hour,1,a.CreatedAtUtc)) BusinessDate,
                  CASE WHEN a.Action='Reprint' THEN 1 ELSE 0 END Reprints,0 Refunds,CAST(0 AS decimal(18,0)) Amount FROM dbo.AuditLogs a
                 UNION ALL SELECT o.CinemaId,r.RequestedBy,r.BusinessDate,0,1,r.Amount FROM dbo.Refunds r JOIN dbo.Orders o ON o.Id=r.OrderId WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,a.BusinessDate,DATEFROMPARTS(YEAR(a.BusinessDate),MONTH(a.BusinessDate),1) BusinessMonth,
                 e.Code EmployeeCode,e.FullName EmployeeName,SUM(a.Refunds) RefundCount,SUM(a.Amount) RefundTotal,SUM(a.Reprints) ReprintCount,CAST(NULL AS int) ManualCashDrawerCount
                FROM events a JOIN dbo.Cinemas c ON c.Id=a.CinemaId JOIN dbo.Employees e ON e.Id=a.EmployeeId
                GROUP BY c.RegionId,c.Id,c.Name,a.BusinessDate,e.Code,e.FullName
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_RevenueDaily AS
                SELECT c.RegionId, c.Id CinemaId, c.Name CinemaName, c.IsDemo IsDemoData,
                    o.BusinessDate, DATEFROMPARTS(YEAR(o.BusinessDate),MONTH(o.BusinessDate),1) BusinessMonth,
                    SUM(o.TicketAmount) TicketRevenue, SUM(o.ProductAmount) FnBRevenue,
                    SUM(o.DiscountAmount) DiscountAmount, CAST(NULL AS decimal(18,0)) RefundAmount,
                    SUM(o.NetAmount) NetRevenue, COUNT_BIG(*) PaidOrderCount
                FROM dbo.Orders o JOIN dbo.Cinemas c ON c.Id=o.CinemaId
                WHERE o.Status='Paid' GROUP BY c.RegionId,c.Id,c.Name,c.IsDemo,o.BusinessDate
                """);
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_ProductSales AS
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,o.BusinessDate,DATEFROMPARTS(YEAR(o.BusinessDate),MONTH(o.BusinessDate),1) BusinessMonth,
                    p.Name ProductName,p.Category,p.IsCombo,SUM(i.Quantity) QuantitySold,SUM(i.LineTotal) FnBNetRevenue
                FROM dbo.OrderItems i JOIN dbo.Orders o ON o.Id=i.OrderId JOIN dbo.Cinemas c ON c.Id=o.CinemaId JOIN dbo.Products p ON p.Id=i.ProductId
                WHERE o.Status='Paid' AND i.Kind='Product' GROUP BY c.RegionId,c.Id,c.Name,o.BusinessDate,p.Id,p.Name,p.Category,p.IsCombo
                """);
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_OperationalExceptions AS
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,d.BusinessDate,DATEFROMPARTS(YEAR(d.BusinessDate),MONTH(d.BusinessDate),1) BusinessMonth,
                    e.Code EmployeeCode,e.FullName EmployeeName,CAST(NULL AS int) RefundCount,CAST(NULL AS decimal(18,0)) RefundTotal,
                    SUM(CASE WHEN a.Action='Reprint' THEN 1 ELSE 0 END) ReprintCount,CAST(NULL AS int) ManualCashDrawerCount
                FROM dbo.AuditLogs a JOIN dbo.Cinemas c ON c.Id=a.CinemaId JOIN dbo.Employees e ON e.Id=a.EmployeeId
                CROSS APPLY (VALUES(CONVERT(date,DATEADD(hour,1,a.CreatedAtUtc)))) d(BusinessDate)
                GROUP BY c.RegionId,c.Id,c.Name,d.BusinessDate,e.Code,e.FullName
                """);
            migrationBuilder.DropTable(
                name: "Refunds");
        }
    }
}
