using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class AnalystViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE VIEW dbo.vw_AI_RevenueDaily AS
                SELECT c.RegionId, c.Id CinemaId, c.Name CinemaName, c.IsDemo IsDemoData,
                    o.BusinessDate, DATEFROMPARTS(YEAR(o.BusinessDate),MONTH(o.BusinessDate),1) BusinessMonth,
                    SUM(o.TicketAmount) TicketRevenue, SUM(o.ProductAmount) FnBRevenue,
                    SUM(o.DiscountAmount) DiscountAmount, CAST(NULL AS decimal(18,0)) RefundAmount,
                    SUM(o.NetAmount) NetRevenue, COUNT_BIG(*) PaidOrderCount
                FROM dbo.Orders o JOIN dbo.Cinemas c ON c.Id=o.CinemaId
                WHERE o.Status='Paid' GROUP BY c.RegionId,c.Id,c.Name,c.IsDemo,o.BusinessDate
                """);
            migrationBuilder.Sql("""
                CREATE VIEW dbo.vw_AI_ShowtimeOccupancy AS
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,s.Id ShowtimeId,m.Title MovieTitle,m.Genre,r.Name RoomName,
                    DATEADD(hour,7,s.StartAt) StartTime,d.BusinessDate,DATEFROMPARTS(YEAR(d.BusinessDate),MONTH(d.BusinessDate),1) BusinessMonth,
                    cap.TotalSeats,sales.SoldSeats,CAST(100.0*sales.SoldSeats/NULLIF(cap.TotalSeats,0) AS decimal(7,2)) OccupancyRate
                FROM dbo.Showtimes s JOIN dbo.Cinemas c ON c.Id=s.CinemaId JOIN dbo.Movies m ON m.Id=s.MovieId JOIN dbo.Rooms r ON r.Id=s.RoomId
                CROSS APPLY (VALUES(CONVERT(date,DATEADD(hour,1,s.StartAt)))) d(BusinessDate)
                CROSS APPLY (SELECT COUNT_BIG(*) TotalSeats FROM dbo.Seats t WHERE t.RoomId=r.Id) cap
                CROSS APPLY (SELECT COUNT_BIG(*) SoldSeats FROM dbo.TicketSeats t WHERE t.ShowtimeId=s.Id AND t.IsActive=1) sales
                """);
            migrationBuilder.Sql("""
                CREATE VIEW dbo.vw_AI_ProductSales AS
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,o.BusinessDate,DATEFROMPARTS(YEAR(o.BusinessDate),MONTH(o.BusinessDate),1) BusinessMonth,
                    p.Name ProductName,p.Category,p.IsCombo,SUM(i.Quantity) QuantitySold,SUM(i.LineTotal) FnBNetRevenue
                FROM dbo.OrderItems i JOIN dbo.Orders o ON o.Id=i.OrderId JOIN dbo.Cinemas c ON c.Id=o.CinemaId JOIN dbo.Products p ON p.Id=i.ProductId
                WHERE o.Status='Paid' AND i.Kind='Product' GROUP BY c.RegionId,c.Id,c.Name,o.BusinessDate,p.Id,p.Name,p.Category,p.IsCombo
                """);
            migrationBuilder.Sql("""
                CREATE VIEW dbo.vw_AI_OperationalExceptions AS
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,d.BusinessDate,DATEFROMPARTS(YEAR(d.BusinessDate),MONTH(d.BusinessDate),1) BusinessMonth,
                    e.Code EmployeeCode,e.FullName EmployeeName,CAST(NULL AS int) RefundCount,CAST(NULL AS decimal(18,0)) RefundTotal,
                    SUM(CASE WHEN a.Action='Reprint' THEN 1 ELSE 0 END) ReprintCount,CAST(NULL AS int) ManualCashDrawerCount
                FROM dbo.AuditLogs a JOIN dbo.Cinemas c ON c.Id=a.CinemaId JOIN dbo.Employees e ON e.Id=a.EmployeeId
                CROSS APPLY (VALUES(CONVERT(date,DATEADD(hour,1,a.CreatedAtUtc)))) d(BusinessDate)
                GROUP BY c.RegionId,c.Id,c.Name,d.BusinessDate,e.Code,e.FullName
                """);
            migrationBuilder.Sql("""
                CREATE ROLE CinemaAnalystReader;
                GRANT SELECT ON OBJECT::dbo.vw_AI_RevenueDaily TO CinemaAnalystReader;
                GRANT SELECT ON OBJECT::dbo.vw_AI_ShowtimeOccupancy TO CinemaAnalystReader;
                GRANT SELECT ON OBJECT::dbo.vw_AI_ProductSales TO CinemaAnalystReader;
                GRANT SELECT ON OBJECT::dbo.vw_AI_OperationalExceptions TO CinemaAnalystReader;
                """);
            migrationBuilder.CreateTable(
                name: "AiQueryLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ScopeId = table.Column<int>(type: "int", nullable: false),
                    NaturalPrompt = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    GeneratedSql = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DurationMs = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiQueryLogs", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF IS_ROLEMEMBER('CinemaAnalystReader','CinemaAiReader')=1 ALTER ROLE CinemaAnalystReader DROP MEMBER CinemaAiReader;
                DROP ROLE CinemaAnalystReader;
                DROP VIEW dbo.vw_AI_OperationalExceptions,dbo.vw_AI_ProductSales,dbo.vw_AI_ShowtimeOccupancy,dbo.vw_AI_RevenueDaily;
                """);
            migrationBuilder.DropTable(
                name: "AiQueryLogs");
        }
    }
}
