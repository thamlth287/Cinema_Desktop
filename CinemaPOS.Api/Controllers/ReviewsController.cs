using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("api/manage/reviews"), Authorize(Roles = Roles.CinemaManager)]
public class ReviewsController(AppDbContext db, ReviewService service) : ControllerBase
{
    [HttpGet]
    public Task<List<ReviewRow>> List() => db.MovieReviews.Where(r => r.CinemaId == User.GetCinemaId())
        .OrderByDescending(r => r.Status == "PendingModeration").ThenByDescending(r => r.Id)
        .Select(r => new ReviewRow(r.Id, r.MovieId, r.Movie.Title, r.Rating, r.Content, r.Status,
            r.IsSpoiler, r.IsToxic, r.Sentiment, r.AiReason)).ToListAsync();

    [HttpPost("{id:int}")]
    public async Task<IActionResult> Decide(int id, ReviewDecision decision, CancellationToken ct)
    {
        var review = await db.MovieReviews.SingleOrDefaultAsync(r => r.Id == id && r.CinemaId == User.GetCinemaId(), ct);
        if (review == null) return NotFound();
        return await service.DecideAsync(review, decision.Publish, decision.IsSpoiler, ct)
            ? NoContent() : Conflict(new { message = "Đánh giá vừa thay đổi. Hãy tải lại danh sách trước khi duyệt." });
    }

    [HttpPost("summary/{movieId:int}")]
    public async Task<IActionResult> Refresh(int movieId, CancellationToken ct)
    {
        if (!await db.MovieReviews.AnyAsync(r => r.MovieId == movieId && r.CinemaId == User.GetCinemaId(), ct)) return NotFound();
        return await service.RefreshAsync(movieId, true, ct) ? NoContent() : Conflict(new { message = "Chưa có nguồn đánh giá phù hợp hoặc AI chưa cập nhật được bản tóm tắt." });
    }
}
