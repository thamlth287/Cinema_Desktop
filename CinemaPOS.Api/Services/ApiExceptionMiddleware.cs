using CinemaPOS.Shared.Dtos;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Chuẩn hóa lỗi hạ tầng (hủy request, deadlock SQL 1205, timeout SQL -2, xung đột cập nhật, lỗi bất ngờ)
/// để API trả về mã trạng thái đúng và thông báo JSON thân thiện thay vì dễ rơi vào lỗi 500 thô.
/// </summary>
public static class ApiExceptionMiddleware
{
    public static IApplicationBuilder UseApiExceptionHandling(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                if (!context.Response.HasStarted)
                    context.Response.StatusCode = 499;
            }
            catch (Exception ex) when (IsApiRequest(context.Request.Path))
            {
                var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("CinemaPOS.Api.Exceptions");
                var (status, message) = MapException(ex);
                if (status >= 500)
                    logger?.LogError(ex, "Lỗi máy chủ khi xử lý {Method} {Path}", context.Request.Method, context.Request.Path);
                else
                    logger?.LogWarning("Lỗi có thể thử lại ({Status}) khi xử lý {Method} {Path}: {Type}",
                        status, context.Request.Method, context.Request.Path, ex.GetType().Name);

                if (context.Response.HasStarted) throw;
                context.Response.Clear();
                context.Response.StatusCode = status;
                await context.Response.WriteAsJsonAsync(new AppMessageDto(message));
            }
        });

    private static bool IsApiRequest(PathString path) =>
        path.StartsWithSegments("/khach/api", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    public static (int StatusCode, string Message) MapException(Exception ex)
    {
        var sql = FindSqlException(ex);
        if (sql is not null)
        {
            return sql.Number switch
            {
                1205 => (StatusCodes.Status409Conflict, "Hệ thống đang xử lý giao dịch khác. Vui lòng thử lại."),
                -2 => (StatusCodes.Status503ServiceUnavailable, "Máy chủ dữ liệu đang bận. Vui lòng thử lại sau vài giây."),
                _ => (StatusCodes.Status503ServiceUnavailable, "Kết nối cơ sở dữ liệu tạm thời gián đoạn. Vui lòng thử lại."),
            };
        }

        if (ex is DbUpdateConcurrencyException)
            return (StatusCodes.Status409Conflict, "Dữ liệu vừa thay đổi. Vui lòng tải lại và thử lại.");

        return (StatusCodes.Status500InternalServerError, "Máy chủ gặp sự cố tạm thời. Vui lòng thử lại sau.");
    }

    private static SqlException? FindSqlException(Exception? ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
            if (current is SqlException sql) return sql;
        return null;
    }
}
