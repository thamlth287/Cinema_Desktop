using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class ManualCashDrawer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER VIEW dbo.vw_AI_OperationalExceptions AS
                WITH events AS (
                 SELECT a.CinemaId,a.EmployeeId,CONVERT(date,DATEADD(hour,1,a.CreatedAtUtc)) BusinessDate,
                  CASE WHEN a.Action='Reprint' THEN 1 ELSE 0 END Reprints,CASE WHEN a.Action='ManualCashDrawerOpen' THEN 1 ELSE 0 END DrawerOpens,0 Refunds,CAST(0 AS decimal(18,0)) Amount FROM dbo.AuditLogs a
                 UNION ALL SELECT o.CinemaId,r.RequestedBy,r.BusinessDate,0,0,1,r.Amount FROM dbo.Refunds r JOIN dbo.Orders o ON o.Id=r.OrderId WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,a.BusinessDate,DATEFROMPARTS(YEAR(a.BusinessDate),MONTH(a.BusinessDate),1) BusinessMonth,
                 e.Code EmployeeCode,e.FullName EmployeeName,SUM(a.Refunds) RefundCount,SUM(a.Amount) RefundTotal,SUM(a.Reprints) ReprintCount,SUM(a.DrawerOpens) ManualCashDrawerCount
                FROM events a JOIN dbo.Cinemas c ON c.Id=a.CinemaId JOIN dbo.Employees e ON e.Id=a.EmployeeId
                GROUP BY c.RegionId,c.Id,c.Name,a.BusinessDate,e.Code,e.FullName
                """);
            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "AuditLogs",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "AuditLogs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM dbo.AuditLogs WHERE OrderId IS NULL OR Reason IS NOT NULL) THROW 51000, 'Rollback would discard cash drawer audit information.', 1;");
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
            migrationBuilder.DropColumn(
                name: "Reason",
                table: "AuditLogs");

            migrationBuilder.AlterColumn<int>(
                name: "OrderId",
                table: "AuditLogs",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}
