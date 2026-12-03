using System.Text.Json;

namespace CinemaPOS.Api.Services;

internal static class GeminiResponse
{
    public static JsonElement Parts(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("candidates", out var candidates)
            || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() != 1)
            throw new JsonException("Thiếu kết quả Gemini duy nhất.");
        var candidate = candidates[0];
        if (candidate.ValueKind != JsonValueKind.Object || !candidate.TryGetProperty("finishReason", out var reason)
            || !reason.ValueEquals("STOP") || !candidate.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Object || !content.TryGetProperty("parts", out var parts)
            || parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0)
            throw new JsonException("Gemini chưa trả về kết quả hoàn chỉnh.");
        return parts;
    }

    public static T? ReadJson<T>(JsonElement root)
    {
        var parts = Parts(root).EnumerateArray().Where(p => !p.TryGetProperty("thought", out var thought)
            || thought.ValueKind != JsonValueKind.True);
        var text = string.Concat(parts.Select(p => p.GetProperty("text").GetString()));
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web);
    }
}
