using System.ComponentModel;
using System.Diagnostics;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Tự tạo poster cho phim từ trailer: cắt một khung hình tiêu biểu bằng ffmpeg và lưu
/// wwwroot/customer/posters/&lt;tên trailer&gt;.jpg (720×406, đúng quy ước Cổng khách và trợ lý chat đang đọc).
/// - Chỉ tạo khi chưa có file: poster do người dùng tự đặt không bao giờ bị ghi đè.
/// - Máy không có ffmpeg (hoặc sai đường dẫn Trailers:FfmpegPath) thì bỏ qua, trang vẫn hiện khối màu như trước.
/// - Mỗi trailer chỉ thử một lần mỗi lần chạy API để job 5 giây/lần không gọi ffmpeg liên tục.
/// </summary>
public sealed class PosterGenerator(string posterDirectory, string ffmpegPath = "ffmpeg", ILogger<PosterGenerator>? log = null)
{
    private readonly HashSet<string> attempted = new(StringComparer.OrdinalIgnoreCase);
    private bool unavailable;

    public string PosterDirectory => posterDirectory;

    public static string PosterName(string trailerFile) => Path.GetFileNameWithoutExtension(trailerFile) + ".jpg";

    /// <returns>true nếu vừa tạo poster mới.</returns>
    public async Task<bool> EnsureAsync(string trailerPath, CancellationToken ct)
    {
        var target = Path.Combine(posterDirectory, PosterName(trailerPath));
        if (File.Exists(target) || unavailable || !File.Exists(trailerPath)) return false;
        lock (attempted) if (!attempted.Add(target)) return false;
        Directory.CreateDirectory(posterDirectory);
        var temp = target + ".tmp.jpg";
        try
        {
            // Bỏ phần mở đầu (thường là màn đen/tên phim), lấy khung tiêu biểu nhất trong 2 giây; trailer ngắn thì lấy từ đầu
            foreach (var seek in new[] { "12", "0" })
            {
                if (!await RunAsync(["-nostdin", "-v", "error", "-y", "-ss", seek, "-i", trailerPath,
                        "-vf", "thumbnail=48,scale=720:406", "-frames:v", "1", "-q:v", "3", temp], ct)) continue;
                if (!File.Exists(temp) || new FileInfo(temp).Length == 0) continue;
                File.Move(temp, target);
                log?.LogInformation("Đã tạo poster {Poster} từ trailer.", Path.GetFileName(target));
                return true;
            }
            return false;
        }
        catch (IOException ex)
        {
            log?.LogWarning("Không lưu được poster {Poster}: {Message}", Path.GetFileName(target), ex.Message);
            return false;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
        }
    }

    private async Task<bool> RunAsync(string[] arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo(ffmpegPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        Process? process;
        try { process = Process.Start(start); }
        catch (Win32Exception)
        {
            unavailable = true;
            log?.LogInformation("Không tìm thấy ffmpeg ({Path}); bỏ qua tạo poster tự động. Cài ffmpeg hoặc đặt Trailers:FfmpegPath.", ffmpegPath);
            return false;
        }
        if (process is null) return false;
        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                if (ct.IsCancellationRequested) throw;
                return false;
            }
            if (process.ExitCode != 0) log?.LogDebug("ffmpeg lỗi: {Error}", await stderr);
            return process.ExitCode == 0;
        }
    }
}
