using CinemaPOS.Shared.Dtos;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public static class MemberWallet
{
    public static async Task<List<WalletOption>> Options(AppDbContext db, int member, DateTime now)
    {
        var rewards = await db.Activities.AsNoTracking()
            .Where(a => a.MemberId == member && a.Kind == "Reward")
            .Select(a => a.Details).ToListAsync();
        var codes = rewards.Select(text => text.Split(' ')[0]).Distinct().ToArray();
        var vouchers = await db.BenefitCodes.AsNoTracking()
            .Where(b => codes.Contains(b.Code) && b.IsActive && b.ValidFromUtc <= now && b.ValidToUtc >= now
                && (b.MaxUses == null || b.UsedCount < b.MaxUses))
            .OrderBy(b => b.ValidToUtc).ToListAsync();
        var cards = await db.GiftCards.AsNoTracking()
            .Where(g => g.IsActive && g.Balance > 0 && g.ExpiresAtUtc > now &&
                db.Activities.Any(a => a.Kind == "Gift" && a.RecipientId == member &&
                    a.ReferenceId == g.Id && a.State == "Đã kích hoạt"))
            .OrderBy(g => g.ExpiresAtUtc).ToListAsync();
        return vouchers.Select(b => new WalletOption(b.Code,
                $"Giảm {b.Value:N0} đ · hạn {b.ValidToUtc + SeedData.VnOffset:dd/MM/yyyy} · {b.Code[^Math.Min(4,b.Code.Length)..]}"))
            .Concat(cards.Select(g => new WalletOption(g.Code,
                $"Thẻ quà tặng · {g.Balance:N0} đ · hạn {g.ExpiresAtUtc + SeedData.VnOffset:dd/MM/yyyy} · {g.Code[^Math.Min(4,g.Code.Length)..]}")))
            .ToList();
    }

    public static MemberActivity Notice(int member, string text) =>
        new() { MemberId = member, Kind = "Notice", State = "Chưa đọc", Details = text };

    public static async Task<decimal> Spend(AppDbContext db, int member, DateTime now)
    {
        var start = now.AddYears(-1);
        return (await db.Orders.Where(o => o.MemberId == member && o.Status == OrderStatus.Paid && o.CreatedAtUtc >= start)
            .Select(o => o.NetAmount).ToListAsync()).Sum();
    }

    public static (string Name, decimal Factor, decimal Gap) Tier(decimal spend, IConfiguration? settings)
    {
        var gold = settings?.GetValue<decimal>("Membership:Gold", 5000000m) ?? 5000000m;
        var diamond = settings?.GetValue<decimal>("Membership:Diamond", 15000000m) ?? 15000000m;
        return spend >= diamond ? ("Kim cương", 2m, 0m)
            : spend >= gold ? ("Vàng", 1.5m, diamond - spend) : ("Bạc", 1m, gold - spend);
    }

    public sealed class Lot(MemberPointEntry entry, int days)
    {
        public int? Order { get; } = entry.OrderId;
        public DateTime End { get; } = entry.CreatedAtUtc.AddDays(days);
        public int Left { get; set; } = entry.Points;
    }

    // Replay in ledger order. A refund removes its own lot first, even when a
    // different lot expires earlier. Spent points become debt against later income.
    public static List<Lot> Replay(IEnumerable<MemberPointEntry> history, int days)
    {
        var lots = new List<Lot>();
        int debt = 0;
        foreach (var e in history.OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id))
        {
            if (e.Points > 0)
            {
                var used = Math.Min(debt, e.Points);
                debt -= used;
                lots.Add(new(e, days) { Left = e.Points - used });
                continue;
            }
            var due = -e.Points;
            foreach (var lot in lots.OrderByDescending(l => e.OrderId != null && l.Order == e.OrderId))
            {
                int take = Math.Min(lot.Left, due);
                lot.Left -= take;
                due -= take;
                if (due == 0) break;
            }
            debt += due;
        }
        return lots.Where(l => l.Left > 0).ToList();
    }

    public static async Task<List<Lot>> Expire(AppDbContext db, Member member, DateTime now, int days)
    {
        var entries = await db.MemberPointEntries.Where(e => e.MemberId == member.Id).ToListAsync();
        var opening = member.Points - entries.Sum(e => e.Points);
        if (opening > 0)
        {
            var seed = new MemberPointEntry { MemberId = member.Id, Points = opening, CreatedAtUtc = member.CreatedAtUtc, Reason = "Số dư đầu kỳ" };
            db.MemberPointEntries.Add(seed);
            entries.Add(seed);
        }
        var lots = Replay(entries, days);
        foreach (var lot in lots.Where(l => l.End <= now))
        {
            member.Points -= lot.Left;
            db.MemberPointEntries.Add(new() { MemberId = member.Id, OrderId = lot.Order, Points = -lot.Left,
                CreatedAtUtc = now, Reason = "EXPIRE" });
            db.Activities.Add(Notice(member.Id, $"{lot.Left} điểm đã hết hạn."));
        }
        await db.SaveChangesAsync();
        return lots.Where(l => l.End > now).ToList();
    }
}
