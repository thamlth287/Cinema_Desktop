using System.Diagnostics;
using System.Text.Json;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("api/analyst"), Authorize(Roles = Roles.CinemaManager + "," + Roles.RegionManager), EnableRateLimiting("Analyst")]
public class AnalystController(AppDbContext db, TextToSqlService analyst) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AnalystResult>> Ask(AnalystQuestion input, CancellationToken ct)
    {
        bool regional = User.IsInRole(Roles.RegionManager);
        var scope = regional ? User.GetRegionId() : User.GetCinemaId();
        if (scope is not > 0 || User.GetEmployeeId() is not int employee) return Forbid();
        var question = input.Question?.Trim();
        if (question is not { Length: > 0 and <= 600 }) return BadRequest(new { message = "Nhập câu hỏi từ 1 đến 600 ký tự." });
        var timer = Stopwatch.StartNew();
        var log = new AiQueryLog { EmployeeId = employee, ScopeId = scope.Value, Role = regional ? Roles.RegionManager : Roles.CinemaManager, NaturalPrompt = question };
        db.AiQueryLogs.Add(log);
        await db.SaveChangesAsync(ct);
        try
        {
            var (plan, cinema) = await analyst.PlanAsync(question,scope.Value,regional,ct,
                Clip(input.PreviousQuestion, 600), Clip(input.PreviousAnswer, 800));
            log.GeneratedSql = plan.Sql;
            var result = await analyst.ReadAsync(plan,regional,scope.Value,cinema,ct);
            log.GeneratedSql = result.Sql;
            log.Status = "Success";
            return Ok(await analyst.ExplainAsync(question, result, ct, timer.Elapsed));
        }
        catch (AnalystDenied ex) { log.Status = "Denied"; log.Reason = Trim(ex.Message); return BadRequest(new { message = ex.Message }); }
        catch (AnalystUnavailable ex) { log.Status = "Unavailable"; log.Reason = Trim(ex.Message); return StatusCode(503,new { message = ex.Message }); }
        catch (Exception ex) when (ex is SqlException or HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            bool timeout = ex is OperationCanceledException or SqlException { Number: -2 };
            log.Status = timeout ? "Timeout" : "Error";
            log.Reason = Trim(ex is SqlException sql ? $"SqlException {sql.Number}" : ex.GetType().Name);
            if (timeout) return StatusCode(504, new { message = log.GeneratedSql is null
                ? "Gemini phản hồi quá thời gian. Vui lòng thử lại."
                : "Truy vấn dữ liệu quá thời gian. Hãy thu hẹp khoảng ngày hoặc chọn một rạp." });
            return StatusCode(503,new { message = "Không thể hoàn tất phân tích. Hãy kiểm tra kết nối Gemini, SQL chỉ đọc hoặc thu hẹp câu hỏi." });
        }
        finally
        {
            log.DurationMs = (int)timer.ElapsedMilliseconds;
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private static string? Clip(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length <= max ? t : t[..max];
    }

    private static string Trim(string text) => text.Length <= 300 ? text : text[..300];
}
