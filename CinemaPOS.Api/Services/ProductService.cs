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
        var catalog = await LoadCatalogAsync(cinemaId);
        return catalog.Where(x => x.Product.IsActive).Select(x => new ProductDto(x.Product.Id, x.Product.Code,
            x.Product.Name, x.Product.Category, x.Product.Price, x.Product.IsCombo, x.Components, x.Available)).ToList();
    }

    internal async Task<List<(Product Product, int Available, string Components)>> LoadCatalogAsync(int cinemaId)
    {
        var products = await db.Products.AsNoTracking()
            .Where(p => p.OwnerCinemaId == null || p.OwnerCinemaId == cinemaId)
            .Include(p => p.ComboItems)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .ToListAsync();
        var settings = await db.ProductStocks.AsNoTracking().Where(s => s.CinemaId == cinemaId).ToDictionaryAsync(s => s.ProductId);
        foreach (var p in products)
        {
            if (!settings.TryGetValue(p.Id, out var row)) continue;
            p.Name = row.SaleName ?? p.Name;
            p.Category = row.SaleCategory ?? p.Category;
            p.Price = row.SalePrice ?? p.Price;
            p.IsActive = row.IsVisible ?? p.IsActive;
        }
        var names = products.ToDictionary(p => p.Id, p => p.Name);
        var stock = settings.ToDictionary(x => x.Key, x => x.Value.Quantity);
        return products.Select(p => (p, AvailableOf(p, stock),
            string.Join(" + ", p.ComboItems.Select(i => $"{i.Quantity} {names[i.ProductId]}")))).ToList();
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
