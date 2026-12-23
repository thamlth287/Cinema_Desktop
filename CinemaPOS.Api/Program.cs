using System.Text;
using System.Threading.RateLimiting;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.BackgroundJobs;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddRazorPages();
if (builder.Environment.IsDevelopment())
    builder.Configuration["CustomerPortal:PasswordHashes:TV0001"] ??=
        BCrypt.Net.BCrypt.HashPassword("CinemaDemo26!");
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

// ===== Đăng nhập bằng JWT =====
var jwtSection = builder.Configuration.GetSection("Jwt");
builder.Services.Configure<JwtSettings>(jwtSection);
var jwt = jwtSection.Get<JwtSettings>()!;
// Khóa ký JWT không nằm trong appsettings.json: Development dùng khóa trong appsettings.Development.json,
// môi trường khác phải đặt biến môi trường Jwt__Key (hoặc user-secrets) dài ít nhất 32 byte.
if (string.IsNullOrWhiteSpace(jwt.Key) || Encoding.UTF8.GetByteCount(jwt.Key) < 32
    || (!builder.Environment.IsDevelopment() && jwt.Key.StartsWith("DEV-ONLY", StringComparison.Ordinal)))
    throw new InvalidOperationException(
        "Chưa cấu hình khóa JWT an toàn. Đặt biến môi trường Jwt__Key (ít nhất 32 ký tự) trước khi chạy API.");

builder.Services.AddScoped<TokenService>();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opt =>
    {
        opt.MapInboundClaims = false;   // giữ nguyên tên claim ngắn: role, cinemaId...
        opt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            RoleClaimType = AppClaims.Role,
            NameClaimType = AppClaims.Name,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    })
    .AddCookie("CustomerPortal", opt =>
    {
        opt.Cookie.Name = "CinemaPOS.Customer";
        opt.Cookie.Path = "/khach";
        opt.LoginPath = "/khach";
        opt.Cookie.SameSite = SameSiteMode.Lax;
        opt.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        opt.ExpireTimeSpan = TimeSpan.FromMinutes(15);
        opt.SlidingExpiration = false;
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("Analyst", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.User.GetEmployeeId() ?? 0,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) }));
    // Chatbot: 20 tin nhắn/phút theo IP. Không đếm theo phiên khách vì phiên khách tạo mới được bất kỳ lúc nào.
    // Số lần gọi LLM (một tin nhắn có thể chạy nhiều bước) được giới hạn riêng bằng ChatLlmBudget.
    options.AddPolicy("BookingChat", context => HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) })
        : RateLimitPartition.GetNoLimiter("browse"));
    // App khách trên desktop: giữ/bỏ ghế theo từng cú bấm nên hạn mức cao hơn; đăng nhập/đăng ký vẫn 10 lần/phút
    options.AddPolicy("CustomerApp", context => HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) })
        : RateLimitPartition.GetNoLimiter("browse"));
    options.AddPolicy("CustomerAppLogin", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("CustomerLogin", context =>
        HttpMethods.IsPost(context.Request.Method)
        && (string.Equals(context.Request.Query["handler"], "Login", StringComparison.OrdinalIgnoreCase)
            || string.Equals(context.Request.Query["handler"], "Register", StringComparison.OrdinalIgnoreCase)
            || string.Equals(context.Request.Query["handler"], "Guest", StringComparison.OrdinalIgnoreCase))
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1),
                })
            : RateLimitPartition.GetNoLimiter("browse"));
    options.OnRejected = async (context, cancellationToken) =>
        await context.HttpContext.Response.WriteAsync(
            "Bạn đã gửi quá nhiều yêu cầu. Hãy thử lại sau một phút.", cancellationToken);
});

// ===== Nghiệp vụ POS =====
builder.Services.Configure<PosRules>(builder.Configuration.GetSection("Pos"));
builder.Services.AddScoped<SeatHoldService>();
builder.Services.AddScoped<PricingService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<PickupService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddScoped<BenefitService>();
builder.Services.AddScoped<MemberAccountService>();
// Quên mật khẩu (OTP qua số điện thoại) và đổi mật khẩu cho thành viên. Kênh gửi OTP chọn bằng PasswordReset:Sender:
// "Dev" = miễn phí, không gửi SMS (mã ghi ra log, app hiện mã khi chạy Development); "Telegram" = Telegram Gateway.
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<QrPaymentSessionStore>();
var passwordReset = builder.Configuration.GetSection("PasswordReset").Get<PasswordResetOptions>() ?? new PasswordResetOptions();
builder.Services.AddSingleton(passwordReset);
if (string.Equals(passwordReset.Sender, "Telegram", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddHttpClient<IOtpSender, TelegramOtpSender>(client => client.Timeout = TimeSpan.FromSeconds(10));
else
    builder.Services.AddSingleton<IOtpSender, DevOtpSender>();
builder.Services.AddScoped<PasswordOtpService>();
// ===== AI Orchestration (SRS v3 mục 6.3): mọi lời gọi LLM đi qua LlmGateway =====
builder.Services.AddHttpClient<LlmGateway>(client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<BookingChatPlanner>();
builder.Services.AddScoped<BookingChatService>();
builder.Services.AddScoped<BookingChatComposer>();
builder.Services.AddScoped<BookingChatAgent>();
builder.Services.AddScoped<ChatConversationService>();
builder.Services.AddSingleton<ChatLlmBudget>();
builder.Services.AddScoped<TextToSqlService>();
builder.Services.AddScoped<ReviewService>();
builder.Services.AddSingleton<ReviewModerationQueue>();
builder.Services.AddHostedService<ReleaseExpiredHoldsJob>();
builder.Services.AddHostedService<PendingReviewModerationJob>();
builder.Services.AddSingleton(TrailerStorage.FromContentRoot(builder.Environment.ContentRootPath));
builder.Services.AddSingleton(sp => new PosterGenerator(
    Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "customer", "posters"),
    builder.Configuration["Trailers:FfmpegPath"] is { Length: > 0 } ffmpeg ? ffmpeg : "ffmpeg",
    sp.GetRequiredService<ILogger<PosterGenerator>>()));
builder.Services.AddHostedService<TrailerSyncJob>();

// Nén JSON và HTML (Brotli/Gzip): dữ liệu phim, lịch chiếu, sơ đồ ghế nhẹ hơn khi app khách gọi qua tunnel/Internet.
// Không nén video trailer và luồng chat NDJSON (không nằm trong danh sách MIME mặc định).
builder.Services.AddResponseCompression();

var app = builder.Build();

// Tạo/cập nhật database và nạp dữ liệu mẫu khi API khởi động
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var seedDemo = app.Configuration.GetValue("SeedDemoData", app.Environment.IsDevelopment());
    await SeedData.InitializeAsync(db, seedDemo);
    if (seedDemo)
    {
        await DemoOnlineBooking.SeedAsync(db);
        await DemoReviews.SeedAsync(db);
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Chỉ chuyển sang HTTPS khi chạy thật; lúc dev app WPF gọi qua http://localhost:5298
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

app.UseApiExceptionHandling();
app.UseResponseCompression();
app.UseAuthentication();   // đọc token → biết ai đang gọi
app.UseAuthorization();    // kiểm tra quyền theo [Authorize]

app.UseStaticFiles();
app.UseRateLimiter();
app.MapControllers();
app.MapRazorPages();

app.Run();
