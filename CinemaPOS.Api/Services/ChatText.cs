using System.Globalization;
using System.Text;

namespace CinemaPOS.Api.Services;

/// <summary>
/// So khớp tên phim, thể loại, rạp do khách gõ (hoặc LLM trích ra) với dữ liệu thật:
/// không phân biệt dấu ("biet doi ngan ha"), hoa thường, gõ thiếu chữ ("biet doi"), sai một ký tự ("ngan haa"),
/// viết liền ("bietdoinganha") hoặc viết tắt chữ cái đầu ("BDNH").
/// LLM vẫn là bên hiểu ngôn ngữ; lớp này chỉ giúp Backend tra đúng bản ghi khi tham số chưa khớp chính xác.
/// </summary>
public static class ChatText
{
    private static readonly HashSet<string> Filler = ["phim", "film", "movie", "bo", "cai", "nhe", "nha", "a", "ha"];

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        bool space = false;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var ch = c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c);
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); space = false; }
            else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Mức khớp 0–1 giữa cụm khách gõ và một tên trong hệ thống.</summary>
    public static double Score(string? query, string? candidate)
    {
        var q = Normalize(query);
        var c = Normalize(candidate);
        if (q.Length == 0 || c.Length == 0) return 0;
        if (c == q) return 1;
        if (c.Contains(q) || c.Replace(" ", "").Contains(q.Replace(" ", ""))) return 0.95;
        var cTokens = c.Split(' ');
        var qTokens = q.Split(' ').Where(t => !Filler.Contains(t)).ToList();
        if (qTokens.Count == 0) return 0;
        if (qTokens.Count == 1 && qTokens[0].Length >= 2 && qTokens[0] == string.Concat(cTokens.Select(t => t[0]))) return 0.9;
        int hits = qTokens.Count(t => cTokens.Any(x => x == t
            || (t.Length >= 3 && x.StartsWith(t, StringComparison.Ordinal))
            || (t.Length >= 4 && x.Length >= 4 && Distance(t, x) <= 1)));
        return 0.9 * hits / qTokens.Count;
    }

    public static bool Matches(string? query, string? candidate) => Score(query, candidate) >= 0.65;

    /// <summary>Lọc danh sách theo tên gần đúng; khớp tốt nhất lên trước, bỏ các bản ghi khớp kém hơn hẳn.</summary>
    public static List<T> Best<T>(IEnumerable<T> items, string? query, Func<T, string> name)
    {
        var scored = items.Select(i => (Item: i, Score: Score(query, name(i)))).Where(x => x.Score >= 0.65).ToList();
        if (scored.Count == 0) return [];
        var top = scored.Max(x => x.Score);
        return scored.Where(x => x.Score >= top - 0.2).OrderByDescending(x => x.Score).Select(x => x.Item).ToList();
    }

    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return 2;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
