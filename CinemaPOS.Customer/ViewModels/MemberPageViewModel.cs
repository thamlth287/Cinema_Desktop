using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.ViewModels;

// Keep only navigation state in history. A return visit always reads fresh data.
public sealed class MemberPageViewModel(MainViewModel main, string group, int order, MemberAction? pending)
    : PageViewModel(main)
{
    public MainViewModel Host => Main;
    public string Group { get; set; } = group;
    public int Order { get; } = order;
    public MemberAction? Pending { get; set; } = pending;
}
