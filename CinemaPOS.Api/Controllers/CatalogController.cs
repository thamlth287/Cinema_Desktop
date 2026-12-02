using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("api/manage/catalog"), Authorize(Roles = Roles.CinemaManager)]
public class CatalogController(AppDbContext db) : ControllerBase
{
    private int CinemaId => User.GetCinemaId() ?? throw new UnauthorizedAccessException();
    private static bool ValidPrice(decimal price) => price >= 0 && price <= 999999999 && price == decimal.Truncate(price);
    private static bool ValidText(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max;

    [HttpGet("staff")]
    public async Task<List<StaffProfile>> Staff()
    {
        var now = DateTime.UtcNow;
        var grants = await db.PosAccessGrants.Where(g => !g.IsRevoked && g.ValidToUtc > now &&
                g.Employee.CinemaId == CinemaId && g.Terminal.CinemaId == CinemaId)
            .OrderBy(g => g.ValidFromUtc).Select(g => new { g.EmployeeId, g.Terminal.Code, g.ValidFromUtc, g.ValidToUtc }).ToListAsync();
        var shifts = grants.ToLookup(g => g.EmployeeId, g =>
            $"{g.Code} ({g.ValidFromUtc + SeedData.VnOffset:dd/MM/yy HH:mm} – {g.ValidToUtc + SeedData.VnOffset:dd/MM/yy HH:mm})");
        var employees = await db.Employees.Where(e => e.CinemaId == CinemaId && e.Role == Roles.Staff).OrderBy(e => e.Code)
            .Select(e => new StaffProfile(e.Id, e.Code, e.FullName, e.JobTitle, e.Phone, e.IsActive, "")).ToListAsync();
        return employees.Select(e => e with { Assignments = string.Join("\n", shifts[e.Id]) }).ToList();
    }

    [HttpPut("staff/{id:int}")]
    public async Task<IActionResult> SaveStaff(int id, SaveStaffProfile request)
    {
        var p = request.Profile;
        if (!ValidText(p.Code, 32) || !ValidText(p.FullName, 100) || !ValidText(p.JobTitle, 100) ||
            !ValidText(p.Phone, 30) || (id == 0 && string.IsNullOrWhiteSpace(request.Password)) ||
            (request.Password is { Length: > 0 } password && (password.Length < 8 || System.Text.Encoding.UTF8.GetByteCount(password) > 72)))
            return BadRequest(new ApiError("Kiểm tra mã, tên, chức danh, điện thoại và mật khẩu (tối thiểu 8 ký tự, tối đa 72 byte)."));
        Employee employee;
        if (id == 0)
        {
            employee = new() { CinemaId = CinemaId, Role = Roles.Staff, Code = p.Code.Trim().ToUpperInvariant() };
            db.Employees.Add(employee);
        }
        else
        {
            var existing = await db.Employees.SingleOrDefaultAsync(e => e.Id == id && e.CinemaId == CinemaId && e.Role == Roles.Staff);
            if (existing == null) return NotFound();
            employee = existing;
        }
        employee.FullName = p.FullName.Trim();
        employee.Phone = p.Phone.Trim();
        employee.JobTitle = p.JobTitle.Trim();
        employee.IsActive = p.IsActive;
        if (!string.IsNullOrEmpty(request.Password)) employee.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
        return await SaveAsync();
    }

    [HttpGet("products")]
    public async Task<List<CatalogItem>> Products()
    {
        var catalog = await new ProductService(db).LoadCatalogAsync(CinemaId);
        return catalog.Select(x => new CatalogItem(x.Product.Id, x.Product.Code, x.Product.Name, x.Product.Category,
            x.Product.Price, x.Available, x.Product.IsActive, x.Product.IsCombo, x.Components)).ToList();
    }

    [HttpPut("products/{id:int}")]
    public async Task<IActionResult> SaveProduct(int id, SaveCatalogItem input)
    {
        if (!ValidText(input.Code, 32) || !ValidText(input.Name, 120) || !ValidPrice(input.Price) || input.Quantity < 0)
            return BadRequest(new ApiError("Kiểm tra mã, tên, giá VND và số lượng tồn."));
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Product product;
        if (id == 0)
        {
            product = new() { OwnerCinemaId = CinemaId, Code = input.Code.Trim().ToUpperInvariant(), Name = input.Name.Trim(),
                Category = input.Category, Price = input.Price };
            db.Products.Add(product);
        }
        else
        {
            var existing = await db.Products.SingleOrDefaultAsync(p => p.Id == id && (p.OwnerCinemaId == null || p.OwnerCinemaId == CinemaId));
            if (existing == null) return NotFound();
            product = existing;
        }
        if (product.IsCombo ? input.Category != ProductCategories.Combo || input.Quantity.HasValue :
            input.Category is not (ProductCategories.Popcorn or ProductCategories.Drink or ProductCategories.Snack or ProductCategories.Gift))
            return BadRequest(new ApiError("Chọn nhóm hợp lệ. Tồn combo được tính theo thành phần."));
        var row = id == 0 ? null : await db.ProductStocks.SingleOrDefaultAsync(s => s.CinemaId == CinemaId && s.ProductId == id);
        if (row == null)
        {
            row = new() { CinemaId = CinemaId, Product = product };
            db.ProductStocks.Add(row);
        }
        if (input.Quantity is int qty)
        {
            if (row.Quantity != input.ExpectedQuantity) return Conflict(new ApiError("Tồn kho vừa thay đổi. Làm mới rồi nhập lại."));
            row.Quantity = qty;
        }
        row.SaleName = input.Name.Trim();
        row.SaleCategory = input.Category;
        row.SalePrice = input.Price;
        row.IsVisible = input.IsVisible;
        var result = await SaveAsync();
        if (result is NoContentResult) await tx.CommitAsync();
        return result;
    }

    [HttpGet("prices")]
    public async Task<List<TicketRate>> Prices()
    {
        var types = await db.TicketTypes.OrderBy(t => t.SortOrder).ToListAsync();
        var rates = (await db.TicketPrices.Where(p => p.CinemaId == CinemaId).ToListAsync())
            .ToDictionary(p => (p.TicketTypeId, p.SeatType, p.DayType));
        return (from t in types
                from seat in t.IsCouple ? new[] { "Couple" } : new[] { "Standard", "VIP" }
                from day in new[] { DayTypes.Weekday, DayTypes.Weekend }
                select new TicketRate(t.Id, t.Name, seat, day, rates.GetValueOrDefault((t.Id, seat, day))?.Price)).ToList();
    }

    [HttpPut("prices")]
    public async Task<IActionResult> SavePrice(TicketRate input)
    {
        var type = await db.TicketTypes.FindAsync(input.TicketTypeId);
        if (type == null || input.Price is not decimal price || !ValidPrice(price) ||
            input.DayType is not (DayTypes.Weekday or DayTypes.Weekend) ||
            (type.IsCouple ? input.SeatType != "Couple" : input.SeatType is not ("Standard" or "VIP")))
            return BadRequest(new ApiError("Loại vé, ghế, ngày hoặc mức giá không hợp lệ."));
        var row = await db.TicketPrices.SingleOrDefaultAsync(p => p.CinemaId == CinemaId && p.TicketTypeId == type.Id &&
            p.SeatType == input.SeatType && p.DayType == input.DayType);
        if (row == null)
        {
            row = new() { CinemaId = CinemaId, TicketTypeId = type.Id, SeatType = input.SeatType, DayType = input.DayType };
            db.TicketPrices.Add(row);
        }
        row.Price = price;
        return await SaveAsync();
    }

    private async Task<IActionResult> SaveAsync()
    {
        try { await db.SaveChangesAsync(); return NoContent(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        { return Conflict(new ApiError("Mã hoặc dòng cấu hình đã tồn tại. Vui lòng làm mới.")); }
    }
}
