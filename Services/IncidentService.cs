using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Models;
using PoliceBackend.Services.Realtime;
using PoliceBackend.Utils;

namespace PoliceBackend.Services;

public sealed class IncidentService(IncidentAnalysisService analysisService)
{
    public IncidentAnalysisResponse Analyze(string? title, string? detail)
    {
        return analysisService.Analyze(title, detail).ToResponse();
    }

    public IncidentAssessment AnalyzeAssessment(string? title, string? detail)
    {
        return analysisService.Analyze(title, detail);
    }

    public async Task<IReadOnlyCollection<IncidentResponse>> GetIncidentsAsync(
        IncidentDbContext dbContext,
        IncidentQueryParameters parameters,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .ApplyFilters(parameters, analysisService.NormalizeStatus)
            .ApplySort(parameters.Sort)
            .ToListAsync(cancellationToken);

        return incidents
            .Select(item => item.ToResponse())
            .ToArray();
    }

    public async Task<IReadOnlyCollection<SupportIncidentResponse>> GetSupportIncidentsAsync(
        IncidentDbContext dbContext,
        string? status,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .ApplyFilters(
                new IncidentQueryParameters(null, status, null, null, null, null, "created_desc"),
                analysisService.NormalizeStatus)
            .ApplySort("created_desc")
            .ToListAsync(cancellationToken);

        var iotIds = incidents.Where(item => item.Source.StartsWith("iot")).Select(item => item.Id).ToArray();
        var attempts = iotIds.Length == 0
            ? []
            : await dbContext.IotCallAttempts.AsNoTracking()
                .Where(item => iotIds.Contains(item.IncidentId))
                .ToListAsync(cancellationToken);
        var attemptsByIncident = attempts.ToLookup(item => item.IncidentId);

        return incidents
            .Select(item => item.ToSupportResponse(attemptsByIncident[item.Id].ToArray()))
            .ToArray();
    }

    public async Task<SupportIncidentResponse?> GetSupportIncidentByIdAsync(
        IncidentDbContext dbContext,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        var incident = await dbContext.Incidents
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == incidentId, cancellationToken);

        if (incident is null)
        {
            return null;
        }

        var attempts = await dbContext.IotCallAttempts.AsNoTracking()
            .Where(item => item.IncidentId == incidentId)
            .ToListAsync(cancellationToken);
        return incident.ToSupportResponse(attempts);
    }

    public async Task<IncidentResponse?> GetIncidentByIdAsync(
        IncidentDbContext dbContext,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        var incident = await dbContext.Incidents
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == incidentId, cancellationToken);

        return incident?.ToResponse();
    }

    public bool TryBuildIncident(
        CreateIncidentRequest request,
        ActorSnapshot actor,
        out IncidentRecord? incident,
        out IncidentAssessment? assessment,
        out string? error)
    {
        incident = null;
        assessment = null;
        error = null;

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            error = "Can co tieu de vu viec.";
            return false;
        }

        if (!GeoLocationUtils.IsWithinCoverage(request.Latitude, request.Longitude))
        {
            error = "Toa do khong hop le hoac nam ngoai khu vuc ho tro.";
            return false;
        }

        assessment = AnalyzeAssessment(request.Title, request.Detail);
        var now = DateTimeOffset.UtcNow;
        var category = ResolveCategory(request, assessment);

        // SOS lac dien thoai chi chap nhan tu tai khoan Nguoi dan.
        var isShakeSos = string.Equals(actor.Role, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            && string.Equals(request.Emergency?.Trim(), "shake", StringComparison.OrdinalIgnoreCase);

        incident = new IncidentRecord
        {
            Id = Guid.NewGuid(),
            Title = request.Title.Trim(),
            Detail = request.Detail?.Trim() ?? string.Empty,
            Category = category,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            District = GeoLocationUtils.ResolveDistrict(request.Latitude, request.Longitude),
            TimeLabel = DateTimeOffset.Now.ToString("HH:mm", CultureInfo.InvariantCulture),
            // SOS giu trang thai Moi de nam trong nhom "Moi" va duoc Canh sat gan nhat nhan.
            Status = isShakeSos || !assessment.ShouldCallEmergency
                ? IncidentStatuses.MoiTiepNhan
                : IncidentStatuses.DangXacMinh,
            Source = isShakeSos
                ? IncidentSources.SosShake
                : string.Equals(actor.Role, AppRoles.Police, StringComparison.OrdinalIgnoreCase) ? "police" : "user",
            ReporterName = actor.DisplayName,
            ReporterPhone = actor.Username,
            LastUpdatedBy = actor.DisplayName,
            CreatedAt = now,
            UpdatedAt = now
        };

        return true;
    }

    private static string ResolveCategory(CreateIncidentRequest request, IncidentAssessment assessment)
    {
        if (string.IsNullOrWhiteSpace(request.Category))
        {
            return assessment.Category;
        }

        var category = request.Category.Trim();
        if (!IsOtherCategory(category))
        {
            return category;
        }

        return string.IsNullOrWhiteSpace(request.CustomCategory)
            ? assessment.Category
            : request.CustomCategory.Trim();
    }

    private static bool IsOtherCategory(string category)
    {
        return string.Equals(
            TextNormalizationUtils.RemoveDiacritics(category).Trim(),
            "Khac",
            StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryValidateImages(
        IReadOnlyCollection<IFormFile>? images,
        out string? error)
    {
        error = null;

        if (images is null || images.Count == 0)
        {
            return true;
        }

        if (images.Count > 3)
        {
            error = "Too many images. Chi duoc tai toi da 3 anh.";
            return false;
        }

        foreach (var image in images)
        {
            if (image.Length == 0)
            {
                error = "Tap tin anh rong.";
                return false;
            }

            if (image.Length > 5 * 1024 * 1024)
            {
                error = "Moi anh phai nho hon 5MB.";
                return false;
            }
        }

        return true;
    }

    // Tim Camera IoT dang hoat dong gan nhat theo toa do GPS cua bao cao SOS (chi phan hinh anh/thong tin, chua lam loa).
    public static async Task<SosIotCameraResponse?> FindNearestActiveIotCameraAsync(
        IncidentDbContext dbContext,
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var devices = await dbContext.IotDevices.AsNoTracking()
            .Where(d => d.IsActive)
            .ToListAsync(cancellationToken);

        var nearest = devices
            .Where(d => double.IsFinite(d.Latitude) && double.IsFinite(d.Longitude)
                && Math.Abs(d.Latitude) <= 90 && Math.Abs(d.Longitude) <= 180
                && !(d.Latitude == 0 && d.Longitude == 0))
            .Select(d => new
            {
                Device = d,
                DistanceKm = GeoLocationUtils.CalculateDistanceKm(latitude, longitude, d.Latitude, d.Longitude)
            })
            .OrderBy(x => x.DistanceKm)
            .FirstOrDefault();

        if (nearest is null) return null;

        // Lay anh gan nhat cua Camera IoT nay (neu da tung gui len he thong).
        var deviceIdText = nearest.Device.Id.ToString("D");
        var latestIotIncident = (await dbContext.Incidents.AsNoTracking()
                .Where(i => i.Source.StartsWith("iot") && i.ImageUrls != string.Empty)
                .OrderByDescending(i => i.CreatedAt)
                .Take(30)
                .ToListAsync(cancellationToken))
            .FirstOrDefault(i => i.CaptureMetadata?.Contains(deviceIdText, StringComparison.OrdinalIgnoreCase) == true);

        var latestImageUrl = latestIotIncident?.ImageUrls
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();

        return new SosIotCameraResponse(
            nearest.Device.Id,
            nearest.Device.Name,
            nearest.Device.Address,
            nearest.Device.Latitude,
            nearest.Device.Longitude,
            Math.Round(nearest.DistanceKm, 2),
            nearest.Device.IsActive,
            nearest.Device.LastSeenAt,
            latestImageUrl);
    }

    /// <summary>
    /// Chon Cong an gan nhat (#1) dang chia se GPS hop le tai thoi diem tao vu.
    /// Uu tien nhom dang online trong PoliceOnlineService neu co it nhat 1 nguoi vua online vua co GPS hop le.
    /// </summary>
    public static async Task<(Guid? PoliceId, string? Username, string? DisplayName, double? DistanceKm)> SelectPrimaryPoliceAsync(
        IncidentDbContext dbContext,
        PolicePresenceService policePresenceService,
        PoliceOnlineService policeOnlineService,
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var activeLocations = policePresenceService.GetActiveLocations()
            .Where(item => double.IsFinite(item.Latitude) && double.IsFinite(item.Longitude)
                && Math.Abs(item.Latitude) <= 90 && Math.Abs(item.Longitude) <= 180
                && !(item.Latitude == 0 && item.Longitude == 0)
                && !string.IsNullOrWhiteSpace(item.Username))
            .ToArray();

        if (activeLocations.Length == 0)
            return (null, null, null, null);

        var lookupKeys = activeLocations
            .Select(item => item.Username.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var profiles = (await dbContext.AccountProfiles.AsNoTracking()
                .Select(a => new { a.Id, a.Email, a.Role, a.DisplayName })
                .ToListAsync(cancellationToken))
            .Where(a => string.Equals(a.Role, AppRoles.Police, StringComparison.OrdinalIgnoreCase)
                && (lookupKeys.Contains(a.Email.Trim()) || lookupKeys.Contains(a.Id.ToString("D"))))
            .ToList();

        var profileByKey = new Dictionary<string, (Guid Id, string DisplayName)>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            profileByKey[profile.Email.Trim()] = (profile.Id, profile.DisplayName);
            profileByKey[profile.Id.ToString("D")] = (profile.Id, profile.DisplayName);
        }

        var onlineIds = policeOnlineService.GetOnline().Select(o => o.AccountId).ToHashSet();

        var candidates = activeLocations
            .Select(loc =>
            {
                var key = loc.Username.Trim();
                if (!profileByKey.TryGetValue(key, out var profile)) return null;
                var distanceKm = GeoLocationUtils.CalculateDistanceKm(latitude, longitude, loc.Latitude, loc.Longitude);
                return new
                {
                    profile.Id,
                    Username = loc.Username,
                    DisplayName = string.IsNullOrWhiteSpace(loc.DisplayName) ? profile.DisplayName : loc.DisplayName,
                    DistanceKm = distanceKm,
                    IsOnline = onlineIds.Contains(profile.Id),
                };
            })
            .Where(x => x is not null)
            .Select(x => x!)
            .ToArray();

        if (candidates.Length == 0)
            return (null, null, null, null);

        var pool = candidates.Any(c => c.IsOnline)
            ? candidates.Where(c => c.IsOnline)
            : candidates;

        var primary = pool
            .OrderBy(c => c.DistanceKm)
            .ThenBy(c => c.Id)
            .First();

        return (primary.Id, primary.Username, primary.DisplayName, Math.Round(primary.DistanceKm, 2));
    }

    public async Task BroadcastCreatedAsync(
        IHubContext<IncidentHub> hubContext,
        IncidentRecord incident,
        PriorityDispatchRegistration? priorityDispatch = null,
        CancellationToken cancellationToken = default)
    {
        var basePayload = incident.ToResponse();
        if (priorityDispatch is not null
            && priorityDispatch.Phase == PriorityDispatchPhases.PrimaryExclusive
            && priorityDispatch.PrimaryPoliceId is Guid primaryPoliceId)
        {
            var primaryPayload = basePayload with
            {
                DispatchPhase = priorityDispatch.Phase,
                IsPriorityForMe = true,
                PriorityExpiresAt = priorityDispatch.PriorityExpiresAtUtc,
                DispatchWindowExpiresAt = priorityDispatch.DispatchWindowExpiresAtUtc,
                ServerNow = priorityDispatch.CreatedAtUtc,
                DeclinedByMe = false,
            };

            // 0s..10s: chi day payload cho group ca nhan cua Cong an #1 (khong day vao police-all / incident-staff).
            await hubContext.Clients.Group(IncidentHub.PoliceGroup(primaryPoliceId))
                .SendAsync("IncidentCreated", primaryPayload, cancellationToken);
            await hubContext.Clients.Group(IncidentHub.PoliceGroup(primaryPoliceId))
                .SendAsync("PriorityDispatchAssigned", new
                {
                    incident = primaryPayload,
                    incidentId = incident.Id,
                    phase = priorityDispatch.Phase,
                    isPriorityForMe = true,
                    distanceKm = priorityDispatch.PrimaryDistanceKm,
                    priorityExpiresAt = priorityDispatch.PriorityExpiresAtUtc,
                    dispatchWindowExpiresAt = priorityDispatch.DispatchWindowExpiresAtUtc,
                    serverNow = priorityDispatch.CreatedAtUtc,
                }, cancellationToken);

            // Admin, Ho tro va chu bao cao van nhan ngay o giay 0.
            await hubContext.Clients.Groups(IncidentHub.AdminSupportGroup, "incident-owner:" + incident.ReporterPhone)
                .SendAsync("IncidentCreated", basePayload, cancellationToken);
        }
        else
        {
            var broadcastPayload = priorityDispatch is null
                ? basePayload
                : basePayload with
                {
                    DispatchPhase = priorityDispatch.Phase,
                    IsPriorityForMe = false,
                    PriorityExpiresAt = priorityDispatch.PriorityExpiresAtUtc,
                    DispatchWindowExpiresAt = priorityDispatch.DispatchWindowExpiresAtUtc,
                    ServerNow = priorityDispatch.CreatedAtUtc,
                    DeclinedByMe = false,
                };

            await hubContext.Clients.Groups("incident-staff", "incident-owner:" + incident.ReporterPhone)
                .SendAsync("IncidentCreated", broadcastPayload, cancellationToken);

            if (priorityDispatch is not null)
            {
                await hubContext.Clients.Group(IncidentHub.PoliceAllGroup).SendAsync("PriorityDispatchExpanded", new
                {
                    incidentId = incident.Id,
                    phase = priorityDispatch.Phase,
                    dispatchWindowExpiresAt = priorityDispatch.DispatchWindowExpiresAtUtc,
                    serverNow = priorityDispatch.CreatedAtUtc,
                    reason = "broadcast",
                }, cancellationToken);
            }
        }

        await hubContext.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, cancellationToken);
        await hubContext.Clients.All.SendAsync("PublicIncidentsChanged", cancellationToken);
    }

    public bool CanUpdateIncidentStatus(string role, string status)
    {
        return analysisService.CanUpdateIncidentStatus(role, status);
    }

    public string NormalizeStatus(string? status)
    {
        return analysisService.NormalizeStatus(status);
    }

    public async Task<UpdateIncidentStatusResult?> UpdateIncidentStatusAsync(
        IncidentDbContext dbContext,
        IHubContext<IncidentHub> hubContext,
        Guid incidentId,
        UpdateIncidentStatusRequest request,
        ActorSnapshot actor,
        CancellationToken cancellationToken = default)
    {
        var incident = await dbContext.Incidents.FirstOrDefaultAsync(
            item => item.Id == incidentId,
            cancellationToken);

        if (incident is null)
        {
            return null;
        }

        IncidentReviewService.ApplyProcessingTransition(incident, NormalizeStatus(request.Status), DateTimeOffset.UtcNow);
        incident.LastUpdatedBy = actor.DisplayName;
        incident.UpdatedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);
        var payload = incident.ToResponse();
        await hubContext.Clients.Groups("incident-staff", "incident-owner:" + incident.ReporterPhone).SendAsync("IncidentUpdated", payload, cancellationToken);
        await hubContext.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { incident.Id }, cancellationToken);
        await hubContext.Clients.All.SendAsync("PublicIncidentsChanged", cancellationToken);

        return new UpdateIncidentStatusResult("Da cap nhat trang thai.", payload);
    }

    public async Task<IncidentResponse?> DeleteIncidentAsync(
        IncidentDbContext dbContext,
        IHubContext<IncidentHub> hubContext,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        var incident = await dbContext.Incidents.FirstOrDefaultAsync(
            item => item.Id == incidentId,
            cancellationToken);

        if (incident is null)
        {
            return null;
        }

        try
        {
            var payload = incident.ToResponse();
            
            // Delete the incident from database
            dbContext.Incidents.Remove(incident);
            await dbContext.SaveChangesAsync(cancellationToken);
            
            // Detach the entity to avoid tracking issues
            dbContext.Entry(incident).State = EntityState.Detached;
            
            // Send SignalR notification after successful database deletion
            await hubContext.Clients.Groups("incident-staff", "incident-owner:" + incident.ReporterPhone).SendAsync("IncidentDeleted", new { id = incidentId }, cancellationToken);
            await hubContext.Clients.Group("support-reports").SendAsync("SupportReportsChanged", new { id = incidentId }, cancellationToken);
            await hubContext.Clients.All.SendAsync("PublicIncidentsChanged", cancellationToken);

            return payload;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Loi khi xoa vu viec {incidentId}: {ex.Message}", ex);
        }
    }

    public async Task<IReadOnlyCollection<IncidentResponse>> GetReportHistoryAsync(
        IncidentDbContext dbContext,
        ActorSnapshot actor,
        int? limit,
        CancellationToken cancellationToken = default)
    {
        var take = Math.Clamp(limit ?? 25, 1, 100);

        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .Where(item => item.ReporterPhone == actor.Username)
            .OrderByDescending(item => item.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

        return incidents
            .Select(item => item.ToResponse())
            .ToArray();
    }

    public bool TryResolveLocation(string rawLocation, out LocationResolutionResponse? response)
    {
        response = null;
        if (!GeoLocationUtils.TryParseLocation(rawLocation, out var latitude, out var longitude))
        {
            return false;
        }

        response = new LocationResolutionResponse(
            latitude,
            longitude,
            GeoLocationUtils.ResolveDistrict(latitude, longitude),
            GeoLocationUtils.IsWithinCoverage(latitude, longitude));

        return true;
    }

    public async Task<IReadOnlyCollection<NearbyAlertResponse>> GetNearbyAlertsAsync(
        IncidentDbContext dbContext,
        double latitude,
        double longitude,
        double radiusKm,
        int? limit,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .Where(item => item.Source != "iot")
            .OrderByDescending(item => item.CreatedAt)
            .ToListAsync(cancellationToken);

        var take = Math.Clamp(limit ?? 20, 1, 100);

        return incidents
            .Select(item => new NearbyAlertResponse(
                item.Id,
                item.Title,
                item.Category,
                item.Status,
                item.District,
                item.Latitude,
                item.Longitude,
                Math.Round(GeoLocationUtils.CalculateDistanceKm(latitude, longitude, item.Latitude, item.Longitude), 2),
                item.CreatedAt))
            .Where(item => item.DistanceKm <= radiusKm)
            .OrderBy(item => item.DistanceKm)
            .ThenByDescending(item => item.CreatedAt)
            .Take(take)
            .ToArray();
    }

    public async Task<IReadOnlyCollection<HotspotResponse>> GetHotspotsAsync(
        IncidentDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .Where(item => !string.Equals(item.Status, IncidentStatuses.DaXuLy, StringComparison.OrdinalIgnoreCase))
            .ToListAsync(cancellationToken);

        return incidents
            .GroupBy(item => item.District)
            .Select(group => new HotspotResponse(
                group.Key,
                group.Count(),
                group.Any(item => item.Status == IncidentStatuses.MoiTiepNhan)
                    ? "Tang cuong tiep nhan, xac minh cac bao cao moi."
                    : "Duy tri giam sat va bo tri don vi co dong khi can."))
            .OrderByDescending(item => item.OpenIncidentCount)
            .Take(10)
            .ToArray();
    }

    public async Task<IReadOnlyCollection<PatrolVehicleResponse>> GetPatrolVehiclesAsync(
        IncidentDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var hotspots = await GetHotspotsAsync(dbContext, cancellationToken);
        if (hotspots.Count == 0)
        {
            return
            [
                new PatrolVehicleResponse(
                    "PX-01",
                    "TP.HCM",
                    "San sang",
                    0,
                    10,
                    "Duy tri tuan tra co ban tai khu vuc trung tam.")
            ];
        }

        return hotspots
            .Select((hotspot, index) => new PatrolVehicleResponse(
                $"PX-{index + 1:00}",
                hotspot.District,
                hotspot.OpenIncidentCount > 0 ? "Dang co dong" : "Dang tuan tra",
                hotspot.OpenIncidentCount,
                hotspot.OpenIncidentCount * 10,
                hotspot.RecommendedAction))
            .Take(5)
            .ToArray();
    }

    public async Task<IReadOnlyCollection<DispatchQueueItemResponse>> GetDispatchBoardAsync(
        IncidentDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .Where(item => !string.Equals(item.Status, IncidentStatuses.DaXuLy, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.CreatedAt)
            .Take(25)
            .ToListAsync(cancellationToken);

        return incidents
            .Select(item => new DispatchQueueItemResponse(
                item.Id,
                item.Title,
                item.Status,
                item.District,
                item.ReporterName,
                item.CreatedAt,
                item.Status == IncidentStatuses.MoiTiepNhan
                    ? "Lien he nguoi bao cao va xac minh thong tin."
                    : "Theo doi tien do xu ly va cap nhat trang thai."))
            .ToArray();
    }

    public async Task<SupportCenterOverviewResponse> GetSupportCenterOverviewAsync(
        IncidentDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var dispatchBoard = await GetDispatchBoardAsync(dbContext, cancellationToken);
        var hotspots = await GetHotspotsAsync(dbContext, cancellationToken);

        return new SupportCenterOverviewResponse(
            PendingCalls: dispatchBoard.Count(item => item.Status == IncidentStatuses.MoiTiepNhan),
            ActiveDispatches: dispatchBoard.Count(item =>
                item.Status == IncidentStatuses.DangXacMinh || item.Status == IncidentStatuses.DaDieuPhoi),
            ActiveIncidentCount: dispatchBoard.Count,
            Hotspots: hotspots);
    }

    public async Task<AdminStatisticsResponse> GetStatisticsAsync(
        IncidentDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var incidents = await dbContext.Incidents
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var auditLogCount = await dbContext.AuditLogs.CountAsync(cancellationToken);

        var byStatus = incidents
            .GroupBy(item => item.Status)
            .Select(group => new MetricCountResponse(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ToArray();

        var byDistrict = incidents
            .GroupBy(item => item.District)
            .Select(group => new MetricCountResponse(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .Take(10)
            .ToArray();

        return new AdminStatisticsResponse(
            TotalIncidents: incidents.Count,
            OpenIncidents: incidents.Count(item => !string.Equals(item.Status, IncidentStatuses.DaXuLy, StringComparison.OrdinalIgnoreCase)),
            ResolvedIncidents: incidents.Count(item => string.Equals(item.Status, IncidentStatuses.DaXuLy, StringComparison.OrdinalIgnoreCase)),
            ByStatus: byStatus,
            ByDistrict: byDistrict,
            AuditLogCount: auditLogCount);
    }
}
