namespace CinemaPOS.Shared.Dtos;

public record MemberAction(string Action, int Id = 0, string Text = "", string Contact = "",
    string Name = "", string Address = "", string Tax = "", int Quantity = 0, string Category = "",
    Guid RequestId = default);
public record MemberRow(int Id, string Group, string Title, string Body, string[] Actions,
    string Section = "", string? WalletCode = null, string? WalletLabel = null);
public record MemberDashboard(string Summary, List<MemberRow> Rows, string? Message = null, int? ShowId = null);
