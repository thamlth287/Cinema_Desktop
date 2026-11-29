using System.Collections.ObjectModel;
using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Hộp thoại phím Member: tra cứu bằng SĐT/mã, hoặc Quick Membership (tạo nhanh)
public partial class MemberViewModel(ApiClient api) : ObservableObject
{
    public ObservableCollection<MemberDto> Results { get; } = new();
    public MemberDto? Selected { get; private set; }
    public event Action<bool>? RequestClose;

    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private MemberDto? selectedResult;
    [ObservableProperty] private string? message;

    // Quick Membership
    [ObservableProperty] private string newName = "";
    [ObservableProperty] private string newPhone = "";
    [ObservableProperty] private string newEmail = "";

    [RelayCommand]
    private async Task SearchAsync()
    {
        Message = null;
        if (SearchText.Trim().Length < 3) { Message = "Nhập ít nhất 3 số điện thoại hoặc mã thành viên."; return; }
        try
        {
            var list = await api.SearchMembersAsync(SearchText);
            Results.Clear();
            foreach (var m in list) Results.Add(m);
            SelectedResult = Results.FirstOrDefault();
            if (Results.Count == 0) Message = "Không tìm thấy. Có thể tạo nhanh ở bên phải.";
        }
        catch (ApiException ex) { Message = ex.Message; }
        catch (HttpRequestException) { Message = "Mất kết nối API."; }
    }

    [RelayCommand]
    private void Choose()
    {
        if (SelectedResult is null) { Message = "Chọn một thành viên."; return; }
        Selected = SelectedResult;
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        Message = null;
        try
        {
            Selected = await api.QuickMemberAsync(new QuickMemberRequest(NewName, NewPhone, NewEmail));
            RequestClose?.Invoke(true);
        }
        catch (ApiException ex) { Message = ex.Message; }       // trùng SĐT, SĐT sai...
        catch (HttpRequestException) { Message = "Mất kết nối API."; }
    }
}
