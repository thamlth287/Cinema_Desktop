using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class SpecV3DataModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ChatSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MemberId = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastActivityAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MessageCount = table.Column<int>(type: "int", nullable: false),
                    LlmCallCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatSessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GiftCardSales",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GiftCardId = table.Column<int>(type: "int", nullable: false),
                    CinemaId = table.Column<int>(type: "int", nullable: false),
                    TerminalId = table.Column<int>(type: "int", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GiftCardSales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GiftCardSales_GiftCards_GiftCardId",
                        column: x => x.GiftCardId,
                        principalTable: "GiftCards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MovieReviewSummaries",
                columns: table => new
                {
                    MovieId = table.Column<int>(type: "int", nullable: false),
                    ProsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ConsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OverallSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ReviewedCountAtGen = table.Column<int>(type: "int", nullable: false),
                    LastGeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovieReviewSummaries", x => x.MovieId);
                    table.ForeignKey(
                        name: "FK_MovieReviewSummaries_Movies_MovieId",
                        column: x => x.MovieId,
                        principalTable: "Movies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Chép bản tóm tắt AI đang cache ở bảng Movies sang MovieReviewSummaries trước khi bỏ cột cũ
            migrationBuilder.Sql("""
                INSERT INTO dbo.MovieReviewSummaries (MovieId, ProsJson, ConsJson, OverallSummary, ReviewedCountAtGen, LastGeneratedAt)
                SELECT m.Id, ISNULL(JSON_QUERY(m.ReviewSummaryJson, '$.Pros'), '[]'), ISNULL(JSON_QUERY(m.ReviewSummaryJson, '$.Cons'), '[]'),
                       LEFT(ISNULL(JSON_VALUE(m.ReviewSummaryJson, '$.Overall'), ''), 1000), m.SummarizedReviewCount,
                       ISNULL(m.SummaryGeneratedAtUtc, SYSUTCDATETIME())
                FROM dbo.Movies m WHERE m.ReviewSummaryJson IS NOT NULL AND ISJSON(m.ReviewSummaryJson) = 1
                """);

            migrationBuilder.DropColumn(
                name: "ReviewSummaryJson",
                table: "Movies");

            migrationBuilder.DropColumn(
                name: "SummarizedReviewCount",
                table: "Movies");

            migrationBuilder.DropColumn(
                name: "SummaryGeneratedAtUtc",
                table: "Movies");

            // Mỗi CartId đã có tin nhắn trở thành một ChatSession trước khi thêm khóa ngoại
            migrationBuilder.Sql("""
                INSERT INTO dbo.ChatSessions (Id, MemberId, CreatedAtUtc, LastActivityAtUtc, MessageCount, LlmCallCount)
                SELECT CartId, NULL, MIN(CreatedAtUtc), MAX(CreatedAtUtc), COUNT(*), 0
                FROM dbo.ChatMessages GROUP BY CartId
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ChatSessions_MemberId",
                table: "ChatSessions",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_GiftCardSales_CinemaId_BusinessDate",
                table: "GiftCardSales",
                columns: new[] { "CinemaId", "BusinessDate" });

            migrationBuilder.CreateIndex(
                name: "IX_GiftCardSales_GiftCardId",
                table: "GiftCardSales",
                column: "GiftCardId");

            migrationBuilder.CreateIndex(
                name: "IX_GiftCardSales_ProviderReference",
                table: "GiftCardSales",
                column: "ProviderReference",
                unique: true,
                filter: "[ProviderReference] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_ChatMessages_ChatSessions_CartId",
                table: "ChatMessages",
                column: "CartId",
                principalTable: "ChatSessions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Spec 8.2: Orders.Channel để báo cáo và Text-to-SQL tách được kênh tại quầy / Web / Chatbot
            migrationBuilder.Sql(RevenueView(withChannel: true));
            migrationBuilder.Sql(ProductView(withChannel: true));
        }

        private static string RevenueView(bool withChannel)
        {
            string channel = withChannel ? "m.Channel," : "";
            string select = withChannel ? "o.Channel," : "";
            return $"""
                ALTER VIEW dbo.vw_AI_RevenueDaily AS
                WITH movements AS (
                  SELECT o.CinemaId,o.BusinessDate,{select}o.TicketAmount,o.ProductAmount,o.DiscountAmount,o.NetAmount,CAST(0 AS decimal(18,0)) RefundAmount,1 PaidCount
                  FROM dbo.Orders o WHERE o.Status='Paid' OR EXISTS(SELECT 1 FROM dbo.Refunds r WHERE r.OrderId=o.Id AND r.Status='Approved')
                  UNION ALL
                  SELECT o.CinemaId,r.BusinessDate,{select}-o.TicketAmount,-o.ProductAmount,-o.DiscountAmount,-r.Amount,r.Amount,0
                  FROM dbo.Refunds r JOIN dbo.Orders o ON o.Id=r.OrderId WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,c.IsDemo IsDemoData,m.BusinessDate,{channel}
                 DATEFROMPARTS(YEAR(m.BusinessDate),MONTH(m.BusinessDate),1) BusinessMonth,
                 SUM(m.TicketAmount) TicketRevenue,SUM(m.ProductAmount) FnBRevenue,SUM(m.DiscountAmount) DiscountAmount,
                 SUM(m.RefundAmount) RefundAmount,SUM(m.NetAmount) NetRevenue,SUM(CONVERT(bigint,m.PaidCount)) PaidOrderCount
                FROM movements m JOIN dbo.Cinemas c ON c.Id=m.CinemaId GROUP BY c.RegionId,c.Id,c.Name,c.IsDemo,{channel}m.BusinessDate
                """;
        }

        private static string ProductView(bool withChannel)
        {
            string channel = withChannel ? "m.Channel," : "";
            string select = withChannel ? "o.Channel," : "";
            return $"""
                ALTER VIEW dbo.vw_AI_ProductSales AS
                WITH movements AS (
                 SELECT o.Id,o.CinemaId,o.BusinessDate,{select}1 Sign FROM dbo.Orders o WHERE o.Status='Paid' OR EXISTS(SELECT 1 FROM dbo.Refunds r WHERE r.OrderId=o.Id AND r.Status='Approved')
                 UNION ALL SELECT o.Id,o.CinemaId,r.BusinessDate,{select}-1 FROM dbo.Orders o JOIN dbo.Refunds r ON r.OrderId=o.Id WHERE r.Status='Approved'
                )
                SELECT c.RegionId,c.Id CinemaId,c.Name CinemaName,m.BusinessDate,DATEFROMPARTS(YEAR(m.BusinessDate),MONTH(m.BusinessDate),1) BusinessMonth,{channel}
                 p.Name ProductName,p.Category,p.IsCombo,SUM(m.Sign*i.Quantity) QuantitySold,SUM(m.Sign*i.LineTotal) FnBNetRevenue
                FROM movements m JOIN dbo.OrderItems i ON i.OrderId=m.Id JOIN dbo.Products p ON p.Id=i.ProductId JOIN dbo.Cinemas c ON c.Id=m.CinemaId
                WHERE i.Kind='Product' GROUP BY c.RegionId,c.Id,c.Name,m.BusinessDate,{channel}p.Id,p.Name,p.Category,p.IsCombo
                """;
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RevenueView(withChannel: false));
            migrationBuilder.Sql(ProductView(withChannel: false));

            migrationBuilder.DropForeignKey(
                name: "FK_ChatMessages_ChatSessions_CartId",
                table: "ChatMessages");

            migrationBuilder.DropTable(
                name: "ChatSessions");

            migrationBuilder.DropTable(
                name: "GiftCardSales");

            migrationBuilder.DropTable(
                name: "MovieReviewSummaries");

            migrationBuilder.AddColumn<string>(
                name: "ReviewSummaryJson",
                table: "Movies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SummarizedReviewCount",
                table: "Movies",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SummaryGeneratedAtUtc",
                table: "Movies",
                type: "datetime2",
                nullable: true);
        }
    }
}
