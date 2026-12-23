namespace CinemaPOS.Api.Entities;

// MemberId owns the entry. ReferenceId identifies the order, show, card or parent case.
public sealed class MemberActivity
{
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int? RecipientId { get; set; }
    public int ReferenceId { get; set; }
    public int Quantity { get; set; }
    public string Kind { get; set; } = "";
    public string State { get; set; } = "";
    public string Details { get; set; } = "";
    public string? SecretHash { get; set; }
    public Guid Token { get; set; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? UntilUtc { get; set; }
    public DateTime? UpdatedUtc { get; set; }
}
