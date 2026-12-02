namespace CinemaPOS.Api.Entities;

public static class ProductCategories {
    public const string Popcorn = "Bắp";
    public const string Drink = "Nước";
    public const string Combo = "Combo";
    public const string Snack = "Snack";
    public const string Gift = "Quà";
}

public class Product {
    public int? OwnerCinemaId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public decimal Price { get; set; }
    public bool IsCombo { get; set; }
    public bool IsActive { get; set; } = true;       // quản lý rạp ẩn/hiện trên POS (MGR-04)
    public int SortOrder { get; set; }
    public List<ComboItem> ComboItems { get; set; } = new();
}

// POS-14: combo kiểm tra tồn theo từng thành phần (combo không có tồn riêng)
public class ComboItem {
    public int Id { get; set; }
    public int ComboId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public Product Product { get; set; } = null!;
}

// Tồn kho đủ bán theo từng rạp
public class ProductStock {
    public string? SaleName { get; set; }
    public string? SaleCategory { get; set; }
    public decimal? SalePrice { get; set; }
    public bool? IsVisible { get; set; }
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public int LowStockThreshold { get; set; } = 10;
    public Product Product { get; set; } = null!;
}
