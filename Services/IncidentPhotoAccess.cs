using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace PoliceBackend.Services;

// Short-lived, file-scoped access keeps existing <img> consumers working without exposing uploads anonymously.
public static class IncidentPhotoAccess
{
    private static byte[] Key = RandomNumberGenerator.GetBytes(32);
    public static void Configure(byte[] signingKey) => Key = HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes("incident-photo-access-v1"));
    public static string Sign(string url)
    {
        if (!url.StartsWith("/uploads/", StringComparison.Ordinal)) return url;
        var expires = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 3600 + 2) * 3600;
        return $"{url}?expires={expires}&signature={Signature(url, expires)}";
    }
    public static bool IsValid(HttpRequest request)
    {
        var path = request.Path.Value ?? "";
        if (!long.TryParse(request.Query["expires"], out var expires) || expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return false;
        try { return CryptographicOperations.FixedTimeEquals(WebEncoders.Base64UrlDecode(request.Query["signature"].ToString()), WebEncoders.Base64UrlDecode(Signature(path, expires))); }
        catch (FormatException) { return false; }
    }
    private static string Signature(string path, long expires) => WebEncoders.Base64UrlEncode(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"{path}:{expires}")));
}
