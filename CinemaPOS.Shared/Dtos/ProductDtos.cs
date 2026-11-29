namespace CinemaPOS.Shared.Dtos;

// Sản phẩm bán ở tab CON (POS-12). Available = số lượng còn bán được tại rạp.
public record ProductDto(
    int Id,
    string Code,
    string Name,
    string Category,
    decimal Price,
    bool IsCombo,
    string ComboDescription,   // "1 Bắp L + 2 Coca M" — rỗng nếu không phải combo
    int Available);
