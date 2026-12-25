using System.Collections.Concurrent;
using System.Text.Json;

namespace PoliceBackend.Services;

// Goi Face++ (Megvii) de tim khuon mat va so 2 khuon mat.
// Khoa lay tu FacePlusPlus:ApiKey / FacePlusPlus:ApiSecret (tren Render: FacePlusPlus__ApiKey, FacePlusPlus__ApiSecret)
// hoac FACEPP_API_KEY / FACEPP_API_SECRET.
public sealed class FacePlusPlusService(HttpClient httpClient, IConfiguration configuration, ILogger<FacePlusPlusService> logger)
{
    private const string DefaultBaseUrl = "https://api-us.faceplusplus.com/facepp/v3";
    private const string ChinaBaseUrl = "https://api-cn.faceplusplus.com/facepp/v3";

    // Khoa tao o faceplusplus.com.cn chi dung duoc o may chu Trung Quoc: tu thu va nho vung dung duoc.
    private static string? detectedBaseUrl;
    private const int MaxAttempts = 4;

    // face_token cua Face++ chi song 72 gio, nen giu trong bo nho toi da 70 gio.
    private static readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> TokenCache = new();

    public bool IsConfigured => ApiKey is not null && ApiSecret is not null;

    private string? ApiKey => Value("FacePlusPlus:ApiKey", "FACEPP_API_KEY");
    private string? ApiSecret => Value("FacePlusPlus:ApiSecret", "FACEPP_API_SECRET");

    private string BaseUrl
    {
        get
        {
            var configured = Value("FacePlusPlus:BaseUrl", "FACEPP_BASE_URL");
            if (configured is not null) return configured.TrimEnd('/');
            // Cau hinh cu chi luu dia chi compare day du.
            var compare = Value("FacePlusPlus:CompareEndpoint");
            if (compare is not null && compare.EndsWith("/compare", StringComparison.OrdinalIgnoreCase))
                return compare[..^"/compare".Length];
            return detectedBaseUrl ?? DefaultBaseUrl;
        }
    }

    // Nguong mac dinh: muc sai so 1/10.000 (1e-4) ma Face++ tra ve trong ket qua so mat.
    public double? ConfiguredThreshold => configuration.GetValue<double?>("FacePlusPlus:MatchThreshold")
        ?? configuration.GetValue<double?>("FacePlusPlus:ConfidenceThreshold");

    public async Task<FaceDetectResult> DetectAsync(byte[] image, CancellationToken ct)
    {
        using var root = await PostAsync("detect", new Dictionary<string, string>
        {
            ["image_base64"] = Convert.ToBase64String(image),
        }, ct);
        var faces = new List<DetectedFace>();
        if (root.RootElement.TryGetProperty("faces", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var face in list.EnumerateArray())
            {
                var token = face.TryGetProperty("face_token", out var t) ? t.GetString() : null;
                if (string.IsNullOrEmpty(token)) continue;
                int width = 0, height = 0;
                if (face.TryGetProperty("face_rectangle", out var rect))
                {
                    width = rect.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                    height = rect.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                }
                faces.Add(new DetectedFace(token, width, height));
            }
        }
        // Mat to nhat (gan camera nhat) dung dau.
        return new FaceDetectResult(faces.OrderByDescending(face => face.Width * face.Height).ToList());
    }

    // Lay face_token cho anh truy na; luu tam de lan sau khong phai gui lai anh.
    public async Task<string?> GetReferenceTokenAsync(string cacheKey, Func<Task<byte[]?>> loadImage, CancellationToken ct)
    {
        if (TokenCache.TryGetValue(cacheKey, out var cached) && cached.Expires > DateTimeOffset.UtcNow) return cached.Token;
        var bytes = await loadImage();
        if (bytes is null || bytes.Length == 0) return null;
        var detected = await DetectAsync(bytes, ct);
        var token = detected.Faces.FirstOrDefault()?.Token;
        if (token is null) return null;
        TokenCache[cacheKey] = (token, DateTimeOffset.UtcNow.AddHours(70));
        return token;
    }

    public static void ForgetReference(string cacheKeyPrefix)
    {
        foreach (var key in TokenCache.Keys.Where(key => key.StartsWith(cacheKeyPrefix, StringComparison.Ordinal)))
            TokenCache.TryRemove(key, out _);
    }

    public async Task<FaceCompareResult> CompareTokensAsync(string token1, string token2, CancellationToken ct)
    {
        using var root = await PostAsync("compare", new Dictionary<string, string>
        {
            ["face_token1"] = token1,
            ["face_token2"] = token2,
        }, ct);
        var confidence = root.RootElement.TryGetProperty("confidence", out var c) && c.TryGetDouble(out var cv) ? cv : 0;
        double threshold = ConfiguredThreshold ?? 0;
        if (threshold <= 0)
        {
            threshold = 69.101; // gia tri 1e-4 thuong gap, dung khi Face++ khong tra nguong
            if (root.RootElement.TryGetProperty("thresholds", out var thresholds) &&
                thresholds.TryGetProperty("1e-4", out var t) && t.TryGetDouble(out var tv))
                threshold = tv;
        }
        return new FaceCompareResult(Math.Round(confidence, 2), Math.Round(threshold, 2));
    }

    private async Task<JsonDocument> PostAsync(string action, Dictionary<string, string> fields, CancellationToken ct)
    {
        var key = ApiKey;
        var secret = ApiSecret;
        if (key is null || secret is null)
            throw new FacePlusPlusException("not_configured", "Máy chủ chưa có khóa Face++ (FacePlusPlus__ApiKey, FacePlusPlus__ApiSecret).");

        var baseUrl = BaseUrl;
        var triedOtherRegion = false;
        for (var attempt = 1; ; attempt++)
        {
            // Face++ bao MISSING_ARGUMENTS khi .NET ghi name=api_key (khong ngoac kep) va boundary co ngoac kep,
            // nen tu ghi dung dang ma trinh duyet / curl van gui.
            var boundary = "----facepp" + Guid.NewGuid().ToString("N");
            using var content = new MultipartFormDataContent(boundary);
            // Ghi boundary khong dau ngoac kep (mot so may chu, ke ca Face++, khong doc duoc dang co ngoac).
            content.Headers.Remove("Content-Type");
            content.Headers.TryAddWithoutValidation("Content-Type", "multipart/form-data; boundary=" + boundary);
            AddField(content, "api_key", key);
            AddField(content, "api_secret", secret);
            foreach (var (name, value) in fields) AddField(content, name, value);

            string body;
            System.Net.HttpStatusCode status;
            try
            {
                using var response = await httpClient.PostAsync($"{baseUrl}/{action}", content, ct);
                status = response.StatusCode;
                body = await response.Content.ReadAsStringAsync(ct);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new FacePlusPlusException("timeout", "Face++ không trả lời kịp.");
            }
            catch (HttpRequestException networkError)
            {
                throw new FacePlusPlusException("network_error", $"Không kết nối được Face++: {networkError.Message}");
            }

            JsonDocument document;
            try { document = JsonDocument.Parse(body); }
            catch (JsonException) { throw new FacePlusPlusException("bad_response", $"Face++ trả về dữ liệu lạ (HTTP {(int)status})."); }

            if (!document.RootElement.TryGetProperty("error_message", out var errorElement))
            {
                if (triedOtherRegion) detectedBaseUrl = baseUrl;
                return document;
            }

            var error = errorElement.GetString() ?? "UNKNOWN";
            document.Dispose();
            // Khoa mien phi chi cho 1 yeu cau mot luc: cho mot chut roi thu lai.
            if (error.Contains("CONCURRENCY_LIMIT_EXCEEDED", StringComparison.OrdinalIgnoreCase) && attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(700 * attempt), ct);
                continue;
            }
            logger.LogWarning("Face++ {Action} loi: {Error}", action, error);
            if (error.Contains("AUTHENTICATION_ERROR", StringComparison.OrdinalIgnoreCase) && !triedOtherRegion
                && Value("FacePlusPlus:BaseUrl", "FACEPP_BASE_URL", "FacePlusPlus:CompareEndpoint") is null)
            {
                triedOtherRegion = true;
                baseUrl = baseUrl == ChinaBaseUrl ? DefaultBaseUrl : ChinaBaseUrl;
                logger.LogWarning("Face++ tu choi khoa, thu vung khac: {BaseUrl}", baseUrl);
                continue;
            }
            if (error.Contains("AUTHENTICATION_ERROR", StringComparison.OrdinalIgnoreCase))
                throw new FacePlusPlusException("authentication_failed", "Face++ từ chối khóa (AUTHENTICATION_ERROR) ở cả máy chủ quốc tế và Trung Quốc: kiểm tra FacePlusPlus__ApiKey / FacePlusPlus__ApiSecret trên Render.");
            if (error.Contains("INVALID_FACE_TOKEN", StringComparison.OrdinalIgnoreCase))
                throw new FacePlusPlusException("invalid_face_token", "Mã khuôn mặt đã hết hạn.");
            if (error.Contains("IMAGE", StringComparison.OrdinalIgnoreCase))
                throw new FacePlusPlusException("bad_image", $"Face++ không đọc được ảnh ({error}).");
            throw new FacePlusPlusException("api_error", $"Face++ báo lỗi: {error}");
        }
    }

    private static void AddField(MultipartFormDataContent content, string name, string value)
    {
        var part = new StringContent(value);
        part.Headers.ContentType = null;
        part.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
        content.Add(part);
    }

    private string? Value(params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = configuration[key];
            if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
        }
        return null;
    }
}

public sealed record DetectedFace(string Token, int Width, int Height);
public sealed record FaceDetectResult(IReadOnlyList<DetectedFace> Faces);
public sealed record FaceCompareResult(double Confidence, double Threshold);

public sealed class FacePlusPlusException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
