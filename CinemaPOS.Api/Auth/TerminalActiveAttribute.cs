using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Auth;

// TC-13: máy POS bị khóa thì mọi giao dịch mới bị chặn ngay ở API (trả 423 Locked)
// MGR-06: phiên đã bị đăng xuất từ xa cũng nhận 423; máy đang tạm ngưng nhận đơn thì chặn đơn mới (409).
public class TerminalActiveAttribute : Attribute, IAsyncActionFilter
{
    /// <summary>Hành động tạo đơn mới (giữ ghế, thanh toán): bị chặn khi quản lý tạm ngưng nhận đơn.</summary>
    public bool NewOrder { get; set; }

    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        if (ctx.HttpContext.User.GetTerminalId() is int terminalId)
        {
            var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var terminal = await db.PosTerminals.Where(t => t.Id == terminalId)
                .Select(t => new { t.Status, t.AcceptingOrders, t.SessionsRevokedAtUtc }).FirstOrDefaultAsync();
            var status = terminal?.Status;
            if (TerminalAccess.IsRevoked(ctx.HttpContext.User, terminal?.SessionsRevokedAtUtc))
            {
                ctx.Result = new ObjectResult(new ApiError(TerminalAccess.RevokedMessage))
                    { StatusCode = StatusCodes.Status423Locked };
                return;
            }
            if (status == TerminalStatus.Locked)
            {
                ctx.Result = new ObjectResult(new ApiError("Máy POS đã bị quản lý rạp khóa. Không thể tạo giao dịch mới."))
                    { StatusCode = StatusCodes.Status423Locked };
                return;
            }
            if (status is null || ctx.HttpContext.User.GetEmployeeId() is not int employeeId
                || !await TerminalAccess.CurrentGrants(db, terminalId, employeeId, DateTime.UtcNow).AnyAsync())
            {
                ctx.Result = new ObjectResult(new ApiError(TerminalAccess.DeniedMessage))
                    { StatusCode = StatusCodes.Status423Locked };
                return;
            }
            if (NewOrder && terminal is { AcceptingOrders: false })
            {
                ctx.Result = new ConflictObjectResult(new ApiError(TerminalAccess.PausedMessage));
                return;
            }
        }
        await next();
    }
}
