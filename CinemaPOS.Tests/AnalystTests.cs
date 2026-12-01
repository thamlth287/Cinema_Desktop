using System.Data;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Tests;

public class AnalystTests
{
    [Theory]
    [InlineData("SELECT EmployeeName FROM Employees")]
    [InlineData("SELECT NetRevenue FROM vw_AI_RevenueDaily; SELECT NetRevenue FROM vw_AI_RevenueDaily")]
    [InlineData("SELECT CinemaId FROM vw_AI_RevenueDaily WHERE RegionId=1")]
    [InlineData("UPDATE vw_AI_RevenueDaily SET NetRevenue=0")]
    [InlineData("SELECT EmployeeName FROM vw_AI_RevenueDaily")]
    [InlineData("SELECT SUM(NetRevenue), CinemaName FROM vw_AI_RevenueDaily")]
    public void RejectsStatementsOutsideTheReportingGrammar(string sql) =>
        Assert.Throws<AnalystDenied>(() => AnalystSql.Compile(sql, false));

    [Theory]
    [InlineData(true, "RegionId")]
    [InlineData(false, "CinemaId")]
    public void CapsRowsAndScopesBeforeGrouping(bool regional, string column)
    {
        var sql = AnalystSql.Compile("SELECT TOP 999 CinemaName, SUM(NetRevenue) FROM dbo.vw_AI_RevenueDaily GROUP BY CinemaName ORDER BY 2 DESC",regional);
        Assert.StartsWith("SELECT TOP (200)",sql);
        Assert.Contains($"WHERE [{column}] = @scope",sql);
        Assert.EndsWith("GROUP BY [CinemaName] ORDER BY 2 DESC",sql);
    }

    private sealed class SqlFactAttribute : FactAttribute
    {
        public SqlFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER")))
                Skip = "Requires a local SQL Server test instance.";
        }
    }

    [SqlFact]
    public async Task ReaderCanOnlySelectViewsAndTotalsMatchScopedDashboard()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaAnalystTest_" + Guid.NewGuid().ToString("N"), IntegratedSecurity = true, TrustServerCertificate = true };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs.ConnectionString).Options);
        try
        {
            await SeedData.InitializeAsync(db);
            var cinema = await db.Cinemas.FirstAsync(c => c.IsDemo);
            var ids = await db.Cinemas.Where(c => c.RegionId == cinema.RegionId).Select(c => c.Id).ToListAsync();
            var totals = await new ReportService(db).RevenueAsync(ids,DateOnly.MinValue,DateOnly.MaxValue);
            await db.Database.ExecuteSqlRawAsync("CREATE USER CinemaAiReader WITHOUT LOGIN; ALTER ROLE CinemaAnalystReader ADD MEMBER CinemaAiReader;");
            await using var conn = new SqlConnection(cs.ConnectionString);
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "EXECUTE AS USER='CinemaAiReader'";
            await cmd.ExecuteNonQueryAsync();
            cmd.CommandText = "SELECT ISNULL(HAS_PERMS_BY_NAME('dbo.Employees','OBJECT','SELECT'),0)";
            Assert.Equal(0,await cmd.ExecuteScalarAsync());
            foreach (var view in AnalystSql.Catalog)
            {
                cmd.CommandText = $"SELECT TOP (1) * FROM dbo.[{view.Name}]";
                using var reader = await cmd.ExecuteReaderAsync();
                Assert.True(reader.FieldCount > 0);
            }
            cmd.Parameters.Add("@from",SqlDbType.Date).Value = DateTime.MinValue;
            cmd.Parameters.Add("@until",SqlDbType.Date).Value = DateTime.MaxValue.Date;
            cmd.Parameters.Add("@cinema",SqlDbType.Int).Value = DBNull.Value;
            var scope = cmd.Parameters.Add("@scope",SqlDbType.Int);
            foreach (bool regional in new[] {false,true})
            {
                scope.Value = regional ? cinema.RegionId : cinema.Id;
                cmd.CommandText = AnalystSql.Compile("SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily",regional);
                Assert.Equal(regional ? totals.Values.Sum(r => r.NetRevenue) : totals[cinema.Id].NetRevenue, await cmd.ExecuteScalarAsync());
                scope.Value = -1;
                Assert.Equal(DBNull.Value,await cmd.ExecuteScalarAsync());
            }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
