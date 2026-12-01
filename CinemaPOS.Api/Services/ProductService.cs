using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public class ProductService(AppDbContext db)
{
    // Danh sách sản phẩm đang bán tại rạp, kèm số lượng còn bán được
    public async Task<List<ProductDto>> GetForCinemaAsync(int cinemaId)
    {
        var products = await db.Products
            .Where(p => p.IsActive)
            .Include(p => p.ComboItems).ThenInclude(ci => ci.Product)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .ToListAsync();
        var stock = await db.ProductStocks.Where(s => s.CinemaId == cinemaId)
            .ToDictionaryAsync(s => s.ProductId, s => s.Quantity);

        return products.Select(p => new ProductDto(
            p.Id, p.Code, p.Name, p.Category, p.Price, p.IsCombo,
            p.IsCombo ? string.Join(" + ", p.ComboItems.Select(ci => $"{ci.Quantity} {ci.Product.Name}")) : "",
            AvailableOf(p, stock))).ToList();
    }

    public static void AddStockRequirements(Dictionary<int, int> need, Product product, int quantity)
    {
        if (product.IsCombo)
        {
            foreach (var item in product.ComboItems)
                need[item.ProductId] = need.GetValueOrDefault(item.ProductId) + quantity * item.Quantity;
        }
        else
            need[product.Id] = need.GetValueOrDefault(product.Id) + quantity;
    }

    // Combo: số combo ráp được = min(tồn thành phần / số lượng cần)
    public static int AvailableOf(Product p, IReadOnlyDictionary<int, int> stock)
    {
        if (!p.IsCombo) return stock.GetValueOrDefault(p.Id, 0);
        if (p.ComboItems.Count == 0) return 0;
        return p.ComboItems.Min(ci => stock.GetValueOrDefault(ci.ProductId, 0) / Math.Max(ci.Quantity, 1));
    }
}
