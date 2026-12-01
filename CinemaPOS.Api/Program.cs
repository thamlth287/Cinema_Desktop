using System.Text;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.BackgroundJobs;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddDbContext<AppDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("Default")));

// ===== Đăng nhập bằng JWT =====
var jwtSection = builder.Configuration.GetSection("Jwt");
builder.Services.Configure<JwtSettings>(jwtSection);
var jwt = jwtSection.Get<JwtSettings>()!;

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
    });
builder.Services.AddAuthorization();

// ===== Nghiệp vụ POS =====
builder.Services.Configure<PosRules>(builder.Configuration.GetSection("Pos"));
builder.Services.AddScoped<SeatHoldService>();
builder.Services.AddScoped<PricingService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<PickupService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<BenefitService>();
builder.Services.AddHostedService<ReleaseExpiredHoldsJob>();

var app = builder.Build();

// Tạo/cập nhật database và nạp dữ liệu mẫu khi API khởi động
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await SeedData.InitializeAsync(db);
    if (app.Environment.IsDevelopment()) await DemoOnlineBooking.SeedAsync(db);
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Chỉ chuyển sang HTTPS khi chạy thật; lúc dev app WPF gọi qua http://localhost:5298
if (!app.Environment.IsDevelopment())
    app.UseHttpsRedirection();

app.UseAuthentication();   // đọc token → biết ai đang gọi
app.UseAuthorization();    // kiểm tra quyền theo [Authorize]

app.MapControllers();

app.Run();
