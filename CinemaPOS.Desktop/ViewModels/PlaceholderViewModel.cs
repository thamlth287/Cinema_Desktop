using CommunityToolkit.Mvvm.ComponentModel;

namespace CinemaPOS.Desktop.ViewModels;

// Màn hình tạm cho các phần sẽ làm ở sprint sau
public class PlaceholderViewModel(string title, string message) : ObservableObject
{
    public string Title { get; } = title;
    public string Message { get; } = message;
}
