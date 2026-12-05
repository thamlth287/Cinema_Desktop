using System.Text;
using System.Text.RegularExpressions;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.BackgroundJobs;

public sealed class TrailerSyncJob(IServiceScopeFactory scopes, TrailerStorage storage, ILogger<TrailerSyncJob> log,
    PosterGenerator? posters = null) : BackgroundService
{
    private const string TrailerSuffix = "_trailer.mp4";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                await LinkTrailersAsync(ct);
                await CreateMissingPostersAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Unable to sync movie trailers from {Directory}", storage.DirectoryPath);
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task LinkTrailersAsync(CancellationToken ct)
    {
        if (!Directory.Exists(storage.DirectoryPath)) return;

        var files = Directory.EnumerateFiles(storage.DirectoryPath)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => name.EndsWith(TrailerSuffix, StringComparison.OrdinalIgnoreCase))
            .ToLookup(name => name[..^TrailerSuffix.Length], StringComparer.OrdinalIgnoreCase);
        if (files.Count == 0) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var movies = await db.Movies.Select(m => new { m.Id, m.Title, m.TrailerFileName }).ToListAsync(ct);
        foreach (var group in movies.GroupBy(m => TrailerKey(m.Title)))
        {
            if (group.Key.Length == 0 || group.Count() != 1) continue;
            var movie = group.First();
            var matches = files[group.Key];
            if (movie.TrailerFileName is not null || matches.Count() != 1) continue;

            var name = matches.First();
            try
            {
                // Wait for the copy to release the file before linking it.
                using var stream = File.Open(Path.Combine(storage.DirectoryPath, name), FileMode.Open, FileAccess.Read, FileShare.None);
                if (stream.Length == 0) continue;
            }
            catch (IOException)
            {
                continue;
            }

            await db.Movies.Where(m => m.Id == movie.Id && m.TrailerFileName == null)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.TrailerFileName, name), ct);
        }
    }

    /// <summary>Phim đã có trailer nhưng chưa có poster: tự cắt một khung hình từ trailer làm poster.</summary>
    private async Task CreateMissingPostersAsync(CancellationToken ct)
    {
        if (posters is null || !Directory.Exists(storage.DirectoryPath)) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var trailers = await db.Movies.Where(m => m.TrailerFileName != null).Select(m => m.TrailerFileName!).ToListAsync(ct);
        foreach (var name in trailers)
        {
            if (Path.GetFileName(name) != name) continue;   // chỉ nhận tên file trong thư mục trailer
            await posters.EnsureAsync(Path.Combine(storage.DirectoryPath, name), ct);
        }
    }

    private static string TrailerKey(string title)
    {
        var normalized = title.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var withoutAccents = Regex.Replace(normalized, @"\p{Mn}", "");
        return Regex.Replace(withoutAccents, "[^a-z0-9]+", "_").Trim('_');
    }
}
