namespace CinemaPOS.Desktop.Services;

// Đọc từ mục "Api" và "Pos" trong appsettings.json
public class PosSettings
{
    public string ApiBaseUrl { get; set; } = "http://localhost:5298/";
    public int CinemaId { get; set; } = 1;
    public string TerminalCode { get; set; } = "POS-01";
}
