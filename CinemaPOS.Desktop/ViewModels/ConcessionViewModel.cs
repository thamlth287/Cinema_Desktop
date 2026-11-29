using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Http;
using System.Windows.Data;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Ô sản phẩm trên lưới bán hàng
public class ProductTile(ProductDto p)
{
    public ProductDto Product { get; } = p;
    public string Name => Product.Name;
    public string PriceText => $"{Product.Price:N0} đ";
    public string Detail => Product.IsCombo ? Product.ComboDescription : Product.Category;
    public bool CanSell => Product.Available > 0;
    public string StockText => Product.Available <= 0 ? "Hết hàng"
        : Product.Available <= 10 ? $"Còn {Product.Available}" : "";
}

// Tab CON (POS-12 → POS-14): danh mục, tìm kiếm, bấm để thêm vào giỏ chung
public partial class ConcessionViewModel : ObservableObject
{
    private readonly ApiClient _api;

    public ObservableCollection<ProductTile> Products { get; } = new();
    public ICollectionView ProductsView { get; }
    public List<string> Categories { get; } = ["Tất cả", "Combo", "Bắp", "Nước", "Snack", "Quà"];

    // Giỏ dùng chung với tab BOX, được màn hình POS gán vào
    public CartViewModel? Cart { get; set; }

    [ObservableProperty] private string selectedCategory = "Tất cả";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool messageIsError;

    public ConcessionViewModel(ApiClient api)
    {
        _api = api;
        ProductsView = CollectionViewSource.GetDefaultView(Products);
        ProductsView.Filter = o => o is ProductTile t
            && (SelectedCategory == "Tất cả" || t.Product.Category == SelectedCategory)
            && (SearchText.Length == 0 || t.Name.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase));
    }

    partial void OnSelectedCategoryChanged(string value) => ProductsView.Refresh();
    partial void OnSearchTextChanged(string value) => ProductsView.Refresh();

    [RelayCommand]
    private void SelectCategory(string category) => SelectedCategory = category;

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            var list = await _api.GetProductsAsync();
            Products.Clear();
            foreach (var p in list) Products.Add(new ProductTile(p));
            Message = null;
        }
        catch (ApiException ex) { Show(ex.Message, true); }
        catch (HttpRequestException) { Show("Không tải được danh mục bắp nước.", true); }
    }

    [RelayCommand]
    private void Add(ProductTile tile)
    {
        if (Cart is null) return;
        if (!tile.CanSell) { Show($"{tile.Name} đã hết hàng.", true); return; }
        var err = Cart.AddProduct(tile.Product);
        if (err is null) Show($"Đã thêm {tile.Name} (trong giỏ: {Cart.QuantityInCart(tile.Product.Id)}).", false);
        else Show(err, true);
    }

    private void Show(string msg, bool isError) { Message = msg; MessageIsError = isError; }
}
