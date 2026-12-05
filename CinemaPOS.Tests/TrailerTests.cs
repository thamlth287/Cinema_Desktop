using CinemaPOS.Api.Controllers;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.BackgroundJobs;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CinemaPOS.Tests;

public class TrailerTests
{
    // Poster tự động: cắt khung hình từ trailer bằng ffmpeg; không ghi đè poster có sẵn; máy không có ffmpeg thì bỏ qua êm
    [Fact]
    public async Task PosterIsCutFromTheTrailerOnceAndNeverOverwritesExistingPosters()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var missing = new PosterGenerator(Path.Combine(folder.FullName, "a"), "ffmpeg-khong-ton-tai");
            var trailer = Path.Combine(folder.FullName, "phim_thu_trailer.mp4");
            await File.WriteAllBytesAsync(trailer, [1, 2, 3]);
            Assert.False(await missing.EnsureAsync(trailer, default));
            Assert.False(Directory.Exists(Path.Combine(folder.FullName, "a", "phim_thu_trailer.jpg")));

            var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg",
                ["-nostdin", "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=duration=3:size=1280x720:rate=24", "-pix_fmt", "yuv420p", trailer])
                { UseShellExecute = false });
            await make!.WaitForExitAsync();
            Assert.Equal(0, make.ExitCode);
            var posters = Path.Combine(folder.FullName, "posters");
            var generator = new PosterGenerator(posters);
            Assert.True(await generator.EnsureAsync(trailer, default));   // trailer 3 giây: bỏ qua mốc 12 giây, lấy từ đầu
            var poster = Path.Combine(posters, "phim_thu_trailer.jpg");
            var bytes = await File.ReadAllBytesAsync(poster);
            Assert.Equal([0xFF, 0xD8], bytes[..2]);                         // JPEG
            Assert.False(await generator.EnsureAsync(trailer, default));  // đã có: không tạo lại

            await File.WriteAllBytesAsync(poster, [9]);                     // poster do người dùng tự đặt
            Assert.False(await new PosterGenerator(posters).EnsureAsync(trailer, default));
            Assert.Equal([9], await File.ReadAllBytesAsync(poster));
            Assert.Empty(Directory.GetFiles(posters, "*.tmp.jpg"));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Máy chạy test không có ffmpeg: phần tạo ảnh không kiểm thử được, phần bỏ qua êm đã kiểm ở trên
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task TrailerServesTheLinkedMovieFileWithSeeking()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        // Tự tạo file trailer tạm cạnh file chạy test, không phụ thuộc thư mục CinemaPOS.Data/Trailer
        var folder = Path.Combine(AppContext.BaseDirectory, "Trailer");
        Directory.CreateDirectory(folder);
        var fileName = $"test_{Guid.NewGuid():N}_trailer.mp4";
        await File.WriteAllBytesAsync(Path.Combine(folder, fileName), new byte[1024]);
        var movie = new Movie { TrailerFileName = fileName };
        var other = new Movie();
        db.AddRange(movie, other);
        await db.SaveChangesAsync();

        var movies = new MoviesController(db, new TrailerStorage(folder));
        var result = Assert.IsType<PhysicalFileResult>(await movies.Trailer(movie.Id, default));
        Assert.Equal(movie.TrailerFileName, Path.GetFileName(result.FileName));
        Assert.True(File.Exists(result.FileName));
        Assert.True(result.EnableRangeProcessing);
        Assert.IsType<NotFoundResult>(await movies.Trailer(other.Id, default));
        File.Delete(Path.Combine(folder, fileName));
    }

    [Fact]
    public async Task RunningJobLinksNewTrailerAndMakesItAvailableForPlayback()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var trailerFolder = folder.CreateSubdirectory(Path.Combine("CinemaPOS.Data", "Trailer")).FullName;
            var contentRoot = folder.CreateSubdirectory("CinemaPOS.Api").FullName;
            using var services = new ServiceCollection().AddDbContext<AppDbContext>(options =>
                options.UseSqlite($"Data Source={Path.Combine(folder.FullName, "movies.db")};Pooling=False"))
                .BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            var movie = new Movie { Title = "Đêm Ở Rạp" };
            var linked = new Movie { Title = "Bộ Phim Cũ", TrailerFileName = "custom.mp4" };
            db.AddRange(movie, linked, new Movie { Title = "Rạp Cũ" }, new Movie { Title = "Rap Cu" });
            await db.SaveChangesAsync();

            var storage = TrailerStorage.FromContentRoot(contentRoot);
            using var job = new TrailerSyncJob(services.GetRequiredService<IServiceScopeFactory>(),
                storage, NullLogger<TrailerSyncJob>.Instance);
            await job.StartAsync(default);
            try
            {
                await File.WriteAllBytesAsync(Path.Combine(trailerFolder, "bo_phim_cu_trailer.mp4"), [1]);
                await File.WriteAllBytesAsync(Path.Combine(trailerFolder, "rap_cu_trailer.mp4"), [1]);
                const string fileName = "dem_o_rap_trailer.mp4";
                await File.WriteAllBytesAsync(Path.Combine(trailerFolder, fileName), [1]);

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                while (await db.Movies.Where(m => m.Id == movie.Id)
                    .Select(m => m.TrailerFileName).SingleAsync(timeout.Token) is null)
                    await Task.Delay(100, timeout.Token);

                var controller = new MoviesController(db, storage);
                var result = Assert.IsType<PhysicalFileResult>(await controller.Trailer(movie.Id, default));
                Assert.Equal(Path.Combine(trailerFolder, fileName), result.FileName);
                Assert.Equal("custom.mp4", await db.Movies.Where(m => m.Id == linked.Id)
                    .Select(m => m.TrailerFileName).SingleAsync());
                Assert.Equal(2, await db.Movies.CountAsync(m => m.TrailerFileName == null));
            }
            finally
            {
                await job.StopAsync(default);
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
