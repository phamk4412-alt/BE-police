using Microsoft.EntityFrameworkCore;
using PoliceBackend.Database;

namespace PoliceBackend.Services;

// Khi file /uploads/... khong con tren o dia (Render xoa o dia moi lan deploy), lay ban sao trong database.
public static class StoredUploadFiles
{
    public static string ContentTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".heic" => "image/heic",
        _ => "image/jpeg",
    };

    public static async Task<bool> TryServeAsync(HttpContext context, IWebHostEnvironment environment)
    {
        var fileName = Path.GetFileName(context.Request.Path.Value ?? string.Empty);
        if (string.IsNullOrEmpty(fileName) || fileName.Length > 80) return false;
        var uploadRoot = Path.Combine(environment.ContentRootPath, "wwwroot", "uploads");
        if (File.Exists(Path.Combine(uploadRoot, fileName))) return false;

        var dbContext = context.RequestServices.GetRequiredService<IncidentDbContext>();
        var stored = await dbContext.StoredUploads.AsNoTracking()
            .FirstOrDefaultAsync(item => item.FileName == fileName, context.RequestAborted);
        if (stored is null) return false;

        try
        {
            // Ghi lai ra o dia de lan sau phuc vu nhanh nhu file thuong.
            Directory.CreateDirectory(uploadRoot);
            await File.WriteAllBytesAsync(Path.Combine(uploadRoot, fileName), stored.Bytes, context.RequestAborted);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }

        context.Response.ContentType = stored.ContentType;
        context.Response.Headers.CacheControl = "private, max-age=3600";
        context.Response.ContentLength = stored.Bytes.Length;
        await context.Response.Body.WriteAsync(stored.Bytes, context.RequestAborted);
        return true;
    }

    // Dua lai anh cho bao cao cu da mat file (anh goc lay tu may chup). Chi duoc dung cho ten file
    // dang nam trong mot bao cao va chua co ban sao trong database, nen khong ghi de bang chung da luu.
    public static async Task<IResult> RestoreMissingAsync(
        string fileName,
        HttpContext context,
        IWebHostEnvironment environment,
        IncidentDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (fileName != Path.GetFileName(fileName) || fileName.Length > 80 || !fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new { message = "Tên file không hợp lệ." });
        var url = "/uploads/" + fileName;
        var referenced = await dbContext.Incidents.AsNoTracking().AnyAsync(item => item.ImageUrls.Contains(url), cancellationToken);
        if (!referenced) return Results.NotFound(new { message = "Không có báo cáo nào dùng ảnh này." });
        if (await dbContext.StoredUploads.AnyAsync(item => item.FileName == fileName, cancellationToken))
            return Results.Conflict(new { message = "Ảnh này vẫn còn, không cần đưa lại." });

        using var buffer = new MemoryStream();
        await context.Request.Body.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        if (bytes.Length == 0 || bytes.Length > 3 * 1024 * 1024 || IncidentPhotoMetadata.GetExtension(bytes) != ".jpg")
            return Results.BadRequest(new { message = "Cần gửi 1 ảnh JPEG, tối đa 3MB." });

        dbContext.StoredUploads.Add(new Models.StoredUploadRecord
        {
            FileName = fileName, ContentType = "image/jpeg", Bytes = bytes, CreatedAt = DateTimeOffset.UtcNow,
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        try { File.Delete(Path.Combine(environment.ContentRootPath, "wwwroot", "uploads", fileName)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return Results.Ok(new { restored = fileName, bytes = bytes.Length });
    }
}
