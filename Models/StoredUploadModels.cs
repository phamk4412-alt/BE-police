namespace PoliceBackend.Models;

// Ban sao anh trong database. O dia cua Render bi xoa moi lan deploy/khoi dong lai,
// nen /uploads/{ten file} se lay lai anh tu day khi file tren o dia khong con.
public sealed class StoredUploadRecord
{
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/jpeg";
    public byte[] Bytes { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
}
