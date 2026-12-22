namespace PoliceBackend.Models;

// Ban ghi am tieng on nguoi dan gui kem bao cao. Luu thang trong database
// (khong luu o dia cua Render vi dia do bi xoa moi lan deploy) de lam bang chung.
public sealed class NoiseRecordingRecord
{
    // Trung voi Id cua vu viec (Incidents.Id).
    public Guid Id { get; set; }
    public string ContentType { get; set; } = "audio/mp4";
    public byte[] Data { get; set; } = [];
    public double DurationSeconds { get; set; }
    public string Metrics { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CreateNoiseReportRequest
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Address { get; set; }
    public string? Note { get; set; }
    public Guid? SubmissionId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public double DurationSeconds { get; set; }
    public double Laeq { get; set; }
    public double Lmax { get; set; }
    public double L90 { get; set; }
    public double DominantHz { get; set; }
    public double LowFrequencyShare { get; set; }
    public double CalibrationOffset { get; set; }
    // JSON mang muc on tung giay, vd [61.2, 63.0, ...]
    public string? Samples { get; set; }
    public string? Device { get; set; }
}

public sealed record NoiseMetrics(
    DateTimeOffset StartedAt,
    double DurationSeconds,
    double Laeq,
    double Lmax,
    double L90,
    double DominantHz,
    double LowFrequencyShare,
    double Limit,
    string Period,
    double ExceedBy,
    int SecondsOverLimit,
    double CalibrationOffset,
    double[] Samples,
    string? Device,
    string? Note);

public sealed record NoiseReportResponse(
    Guid IncidentId,
    NoiseMetrics Metrics,
    string ContentType,
    double DurationSeconds,
    int AudioBytes,
    string AudioUrl,
    string Disclaimer);
