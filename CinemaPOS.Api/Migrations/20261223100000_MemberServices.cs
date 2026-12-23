using CinemaPOS.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CinemaPOS.Api.Migrations;

[DbContext(typeof(AppDbContext)), Migration("20261223100000_MemberServices")]
public sealed class MemberServices : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE Activities (
            Id int IDENTITY PRIMARY KEY, MemberId int NOT NULL, RecipientId int NULL,
            ReferenceId int NOT NULL, Quantity int NOT NULL, Kind nvarchar(24) NOT NULL,
            State nvarchar(32) NOT NULL, Details nvarchar(max) NOT NULL, SecretHash nvarchar(max) NULL,
            Token uniqueidentifier NOT NULL, CreatedUtc datetime2 NOT NULL, UntilUtc datetime2 NULL, UpdatedUtc datetime2 NULL
        );
        CREATE INDEX IX_Activities_MemberId_Kind ON Activities(MemberId, Kind);
        CREATE INDEX IX_Activities_Kind_State_ReferenceId ON Activities(Kind, State, ReferenceId);
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Activities");
}
