using System.Text.Json;
using System.Text.RegularExpressions;
using PoliceBackend.Models;

namespace PoliceBackend.Services;

// Gui anh camera cho LM Studio (model nhin duoc anh, vd qwen3-vl-8b) va hoi co nguy hiem khong.
public sealed partial class IotDangerAnalyzer(LmStudioService lmStudio, ILogger<IotDangerAnalyzer> logger)
{
    private const string SystemPrompt =
        "Bạn là hệ thống an ninh phân tích ảnh từ camera giám sát gắn cảm biến radar. " +
        "Chỉ trả lời bằng MỘT đối tượng JSON, không giải thích thêm, theo dạng: " +
        "{\"dangerous\": true hoặc false, \"summary\": \"mô tả ngắn bằng tiếng Việt, tối đa 2 câu\"}. " +
        "dangerous = true khi ảnh có dấu hiệu nguy hiểm: cầm hung khí (dao, súng, gậy), đánh nhau, " +
        "người ngã/bất tỉnh, cháy/khói, đột nhập (trèo tường, phá khóa, che mặt lén lút), trộm cắp. " +
        "Người đi qua bình thường, ảnh tối/mờ không thấy rõ điều gì bất thường thì dangerous = false.";

    public async Task<IotDangerAssessment> AnalyzeAsync(byte[] jpeg, bool isSecondLook, CancellationToken cancellationToken)
    {
        var question = isSecondLook
            ? "Đây là ảnh chụp lại lần 2 vài giây sau, để kiểm tra lại. Ảnh này có nguy hiểm không?"
            : "Radar vừa phát hiện có người. Ảnh này có nguy hiểm không?";
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg);

        try
        {
            var model = await lmStudio.ResolveModelAsync(cancellationToken);
            var answer = await lmStudio.ChatAsync(
                model,
                SystemPrompt,
                [new LmStudioTurn("user", question, dataUrl)],
                cancellationToken);
            return Parse(answer);
        }
        catch (LmStudioException error)
        {
            logger.LogWarning(error, "LM Studio could not analyze IoT image.");
            // Khong dua loi ky thuat (ngrok, cong...) cua tro ly chat vao canh bao; Ho tro chi can biet AI chua xem anh.
            return new IotDangerAssessment(false, "AI trên máy chủ chưa kết nối được LM Studio", AiAvailable: false);
        }
    }

    public static IotDangerAssessment Parse(string answer)
    {
        var json = JsonObject().Match(answer);
        if (json.Success)
        {
            try
            {
                using var document = JsonDocument.Parse(json.Value);
                var root = document.RootElement;
                var dangerous = root.TryGetProperty("dangerous", out var flag) &&
                    (flag.ValueKind == JsonValueKind.True ||
                     (flag.ValueKind == JsonValueKind.String && flag.GetString()?.Trim().ToLowerInvariant() is "true" or "co" or "có"));
                var summary = root.TryGetProperty("summary", out var text) && text.ValueKind == JsonValueKind.String
                    ? text.GetString() ?? string.Empty
                    : string.Empty;
                return new IotDangerAssessment(dangerous, Shorten(summary), AiAvailable: true);
            }
            catch (JsonException)
            {
                // Model tra ve JSON hong: doan theo chu ben duoi.
            }
        }

        var lower = answer.ToLowerInvariant();
        var guess = lower.Contains("\"dangerous\": true") || lower.Contains("nguy hiểm") && !lower.Contains("không nguy hiểm");
        return new IotDangerAssessment(guess, Shorten(answer), AiAvailable: true);
    }

    // Thiet bi (vd script tren laptop) da tu cho AI xem anh va gui kem ket qua.
    public static IotDangerAssessment FromDevice(string summary, bool dangerous) =>
        new(dangerous, Shorten(summary), AiAvailable: true);

    private static string Shorten(string text)
    {
        var clean = text.Trim();
        return clean.Length <= 450 ? clean : clean[..450] + "…";
    }

    [GeneratedRegex(@"\{[\s\S]*\}")]
    private static partial Regex JsonObject();
}
