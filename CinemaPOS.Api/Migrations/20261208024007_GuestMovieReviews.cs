using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class GuestMovieReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey("FK_MovieReviews_Members_MemberId", "MovieReviews");
            migrationBuilder.DropIndex("IX_MovieReviews_MemberId", "MovieReviews");

            migrationBuilder.DropIndex(
                name: "IX_MovieReviews_MovieId_MemberId",
                table: "MovieReviews");

            migrationBuilder.AlterColumn<int>(
                name: "MemberId",
                table: "MovieReviews",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<Guid>(
                name: "GuestCartId",
                table: "MovieReviews",
                type: "uniqueidentifier",
                nullable: true);

            // SQL Server phải biên dịch điều kiện lọc sau khi cột mới đã tồn tại.
            migrationBuilder.Sql("""
                EXEC(N'CREATE UNIQUE INDEX [IX_MovieReviews_MovieId_GuestCartId]
                    ON [MovieReviews] ([MovieId], [GuestCartId]) WHERE [GuestCartId] IS NOT NULL');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_MovieReviews_MovieId_MemberId",
                table: "MovieReviews",
                columns: new[] { "MovieId", "MemberId" },
                unique: true,
                filter: "[MemberId] IS NOT NULL");

            migrationBuilder.CreateIndex("IX_MovieReviews_MemberId", "MovieReviews", "MemberId");
            migrationBuilder.AddForeignKey("FK_MovieReviews_Members_MemberId", "MovieReviews", "MemberId",
                "Members", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [MovieReviews] WHERE [MemberId] IS NULL)
                    THROW 51000, 'Cannot roll back GuestMovieReviews while guest reviews exist.', 1;
                """);

            migrationBuilder.DropForeignKey("FK_MovieReviews_Members_MemberId", "MovieReviews");
            migrationBuilder.DropIndex("IX_MovieReviews_MemberId", "MovieReviews");

            migrationBuilder.DropIndex(
                name: "IX_MovieReviews_MovieId_GuestCartId",
                table: "MovieReviews");

            migrationBuilder.DropIndex(
                name: "IX_MovieReviews_MovieId_MemberId",
                table: "MovieReviews");

            migrationBuilder.DropColumn(
                name: "GuestCartId",
                table: "MovieReviews");

            migrationBuilder.AlterColumn<int>(
                name: "MemberId",
                table: "MovieReviews",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovieReviews_MovieId_MemberId",
                table: "MovieReviews",
                columns: new[] { "MovieId", "MemberId" },
                unique: true);

            migrationBuilder.CreateIndex("IX_MovieReviews_MemberId", "MovieReviews", "MemberId");
            migrationBuilder.AddForeignKey("FK_MovieReviews_Members_MemberId", "MovieReviews", "MemberId",
                "Members", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        }
    }
}
