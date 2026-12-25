using Microsoft.EntityFrameworkCore;
using PoliceBackend.Models;

namespace PoliceBackend.Database;

public sealed class IncidentDbContext(DbContextOptions<IncidentDbContext> options) : DbContext(options)
{
    public DbSet<IncidentReviewRecord> IncidentReviews => Set<IncidentReviewRecord>();
    public DbSet<IncidentRecord> Incidents => Set<IncidentRecord>();
    public DbSet<AuditLogRecord> AuditLogs => Set<AuditLogRecord>();
    public DbSet<NewsRecord> News => Set<NewsRecord>();
    public DbSet<AccountProfileRecord> AccountProfiles => Set<AccountProfileRecord>();
    public DbSet<ChatMessageRecord> ChatMessages => Set<ChatMessageRecord>();
    public DbSet<IotDeviceRecord> IotDevices => Set<IotDeviceRecord>();
    public DbSet<IotCallAttemptRecord> IotCallAttempts => Set<IotCallAttemptRecord>();
    public DbSet<WantedPersonRecord> WantedPersons => Set<WantedPersonRecord>();
    public DbSet<PursuitCaseRecord> PursuitCases => Set<PursuitCaseRecord>();
    public DbSet<PursuitSightingRecord> PursuitSightings => Set<PursuitSightingRecord>();
    public DbSet<PursuitDispatchRecord> PursuitDispatches => Set<PursuitDispatchRecord>();
    public DbSet<TrafficCameraRecord> TrafficCameras => Set<TrafficCameraRecord>();
    public DbSet<StoredUploadRecord> StoredUploads => Set<StoredUploadRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var incident = modelBuilder.Entity<IncidentRecord>();
        incident.ToTable("Incidents");
        incident.HasKey(item => item.Id);
        incident.Property(i => i.PublicReviewStatus).HasMaxLength(20).IsRequired();
        incident.Property(i => i.PublicationVersion).IsConcurrencyToken();
        incident.Property(i => i.PublicDescription).HasMaxLength(1000);
        incident.Property(i => i.ReviewedByName).HasMaxLength(160);
        incident.Property(i => i.ReviewReason).HasMaxLength(1000);
        var review = modelBuilder.Entity<IncidentReviewRecord>();
        review.ToTable("IncidentReviews");
        review.HasKey(i => i.Id);
        review.Property(i => i.Decision).HasMaxLength(20).IsRequired();
        review.Property(i => i.ReviewerName).HasMaxLength(160).IsRequired();
        review.Property(i => i.PublicDescription).HasMaxLength(1000);
        review.Property(i => i.Reason).HasMaxLength(1000);
        review.HasIndex(i => new { i.IncidentId, i.Version }).IsUnique();
        incident.Property(item => item.AcceptedPoliceName).HasMaxLength(160);
        incident.Property(item => item.AcceptedPoliceUsername).HasMaxLength(254);

        incident.Property(item => item.Title)
            .HasMaxLength(160)
            .IsRequired();

        incident.Property(item => item.Detail)
            .HasMaxLength(4000)
            .IsRequired();

        incident.Property(item => item.Category)
            .HasMaxLength(120)
            .IsRequired();

        incident.Property(item => item.TimeLabel)
            .HasMaxLength(16)
            .IsRequired();

        incident.Property(item => item.District)
            .HasMaxLength(80)
            .IsRequired();

        incident.Property(item => item.Status)
            .HasMaxLength(64)
            .IsRequired();

        incident.Property(item => item.Source)
            .HasMaxLength(32)
            .IsRequired();

        incident.Property(item => item.ReporterName)
            .HasMaxLength(120)
            .IsRequired();

        incident.Property(item => item.ReporterPhone)
            .HasMaxLength(64)
            .IsRequired();

        incident.Property(item => item.LastUpdatedBy)
            .HasMaxLength(120)
            .IsRequired();

        incident.Property(item => item.ImageUrls)
            .IsRequired();

        incident.HasIndex(item => item.CreatedAt);
        incident.HasIndex(item => item.Status);
        incident.HasIndex(item => item.District);

        var auditLog = modelBuilder.Entity<AuditLogRecord>();
        auditLog.ToTable("AuditLogs");
        auditLog.HasKey(item => item.Id);

        auditLog.Property(item => item.Action)
            .HasMaxLength(80)
            .IsRequired();

        auditLog.Property(item => item.EntityType)
            .HasMaxLength(80)
            .IsRequired();

        auditLog.Property(item => item.EntityId)
            .HasMaxLength(120)
            .IsRequired();

        auditLog.Property(item => item.ActorUsername)
            .HasMaxLength(120)
            .IsRequired();

        auditLog.Property(item => item.ActorDisplayName)
            .HasMaxLength(160)
            .IsRequired();

        auditLog.Property(item => item.ActorRole)
            .HasMaxLength(32)
            .IsRequired();

        auditLog.Property(item => item.Summary)
            .HasMaxLength(280)
            .IsRequired();

        auditLog.Property(item => item.Detail)
            .HasMaxLength(2000)
            .IsRequired();

        auditLog.Property(item => item.IpAddress)
            .HasMaxLength(64)
            .IsRequired();

        auditLog.HasIndex(item => item.CreatedAt);
        auditLog.HasIndex(item => item.Action);
        auditLog.HasIndex(item => item.ActorRole);

        var news = modelBuilder.Entity<NewsRecord>();
        news.ToTable("News");
        news.HasKey(item => item.Id);

        news.Property(item => item.Title)
            .HasMaxLength(300)
            .IsRequired();

        news.Property(item => item.Summary)
            .HasMaxLength(1000)
            .IsRequired();

        news.Property(item => item.Content)
            .IsRequired();

        news.Property(item => item.ThumbnailUrl)
            .HasMaxLength(1000)
            .IsRequired();

        news.Property(item => item.Category)
            .HasMaxLength(100)
            .IsRequired();

        news.Property(item => item.Status)
            .HasMaxLength(50)
            .IsRequired();

        news.Property(item => item.CreatedBy)
            .HasMaxLength(100)
            .IsRequired();

        news.Property(item => item.UpdatedBy)
            .HasMaxLength(100)
            .IsRequired();

        news.HasIndex(item => item.PublishedAt);
        news.HasIndex(item => item.Status);
        news.HasIndex(item => item.IsFeatured);
        news.HasIndex(item => item.FeaturedOrder);
        news.HasIndex(item => item.Category);

        var chatMessage = modelBuilder.Entity<ChatMessageRecord>();
        chatMessage.ToTable("ChatMessages");
        chatMessage.HasKey(item => item.Id);

        chatMessage.Property(item => item.Role)
            .HasMaxLength(16)
            .IsRequired();

        chatMessage.Property(item => item.Content)
            .HasMaxLength(4000)
            .IsRequired();

        chatMessage.Property(item => item.Model)
            .HasMaxLength(200)
            .IsRequired();

        chatMessage.HasIndex(item => new { item.AccountId, item.CreatedAt });

        var accountProfile = modelBuilder.Entity<AccountProfileRecord>();
        accountProfile.ToTable("AccountProfiles");
        accountProfile.HasKey(item => item.Id);

        // Column keeps its old name so existing databases need no rename; it now holds "google:<sub>".
        accountProfile.Property(item => item.ExternalId)
            .HasColumnName("ClerkUserId")
            .HasMaxLength(120)
            .IsRequired();

        accountProfile.Property(item => item.AvatarUrl)
            .HasMaxLength(512);

        accountProfile.Property(item => item.PasswordHash)
            .HasMaxLength(512);

        accountProfile.Property(item => item.Email)
            .HasMaxLength(254)
            .IsRequired();

        accountProfile.Property(item => item.DisplayName)
            .HasMaxLength(160)
            .IsRequired();

        accountProfile.Property(item => item.Role)
            .HasMaxLength(32)
            .IsRequired();

        accountProfile.Property(item => item.Status)
            .HasMaxLength(32)
            .IsRequired();

        accountProfile.Property(item => item.DiditSessionId)
            .HasMaxLength(160);

        accountProfile.Property(item => item.DiditStatus)
            .HasMaxLength(64);

        accountProfile.HasIndex(item => item.ExternalId).IsUnique();
        accountProfile.HasIndex(item => item.Email);
        accountProfile.HasIndex(item => item.Role);
        accountProfile.HasIndex(item => item.DiditApproved);

        var storedUpload = modelBuilder.Entity<StoredUploadRecord>();
        storedUpload.ToTable("StoredUploads");
        storedUpload.HasKey(item => item.FileName);
        storedUpload.Property(item => item.FileName).HasMaxLength(80);
        storedUpload.Property(item => item.ContentType).HasMaxLength(64).IsRequired();
        storedUpload.Property(item => item.Bytes).IsRequired();

        var iotDevice = modelBuilder.Entity<IotDeviceRecord>();
        iotDevice.ToTable("IotDevices");
        iotDevice.HasKey(item => item.Id);
        iotDevice.Property(item => item.Name).HasMaxLength(120).IsRequired();
        iotDevice.Property(item => item.KeyHash).HasMaxLength(64).IsRequired();
        iotDevice.Property(item => item.Address).HasMaxLength(500).IsRequired();
        iotDevice.Property(item => item.ContactName).HasMaxLength(120).IsRequired();
        iotDevice.Property(item => item.ContactPhone).HasMaxLength(32).IsRequired();
        iotDevice.Property(item => item.LastResult).HasMaxLength(500);
        iotDevice.HasIndex(item => item.KeyHash).IsUnique();

        var iotCall = modelBuilder.Entity<IotCallAttemptRecord>();
        iotCall.ToTable("IotCallAttempts");
        iotCall.HasKey(item => item.Id);
        iotCall.Property(item => item.Outcome).HasMaxLength(16).IsRequired();
        iotCall.Property(item => item.Note).HasMaxLength(500).IsRequired();
        iotCall.Property(item => item.SupportName).HasMaxLength(160).IsRequired();
        iotCall.HasIndex(item => new { item.IncidentId, item.CreatedAt });

        ConfigurePursuit(modelBuilder);

    }

    // He thong truy bat nhanh (bang tao bang PursuitSchema).
    private static void ConfigurePursuit(ModelBuilder modelBuilder)
    {
        var eWantedPersons = modelBuilder.Entity<WantedPersonRecord>();
        eWantedPersons.ToTable("WantedPersons");
        eWantedPersons.HasKey(item => item.Id);
        eWantedPersons.Property(item => item.FullName).HasMaxLength(160).IsRequired();
        eWantedPersons.Property(item => item.Alias).HasMaxLength(160).IsRequired();
        eWantedPersons.Property(item => item.Gender).HasMaxLength(16).IsRequired();
        eWantedPersons.Property(item => item.Crime).HasMaxLength(500).IsRequired();
        eWantedPersons.Property(item => item.DangerLevel).HasMaxLength(16).IsRequired();
        eWantedPersons.Property(item => item.Features).HasMaxLength(1000).IsRequired();
        eWantedPersons.Property(item => item.LastKnownArea).HasMaxLength(300).IsRequired();
        eWantedPersons.Property(item => item.PhotoUrl).HasMaxLength(1000);
        eWantedPersons.Property(item => item.SourceNote).HasMaxLength(500).IsRequired();

        var ePursuitCases = modelBuilder.Entity<PursuitCaseRecord>();
        ePursuitCases.ToTable("PursuitCases");
        ePursuitCases.HasKey(item => item.Id);
        ePursuitCases.Property(item => item.Title).HasMaxLength(200).IsRequired();
        ePursuitCases.Property(item => item.Description).HasMaxLength(2000).IsRequired();
        ePursuitCases.Property(item => item.Status).HasMaxLength(16).IsRequired();
        ePursuitCases.Property(item => item.CreatedBy).HasMaxLength(160).IsRequired();

        var ePursuitSightings = modelBuilder.Entity<PursuitSightingRecord>();
        ePursuitSightings.ToTable("PursuitSightings");
        ePursuitSightings.HasKey(item => item.Id);
        ePursuitSightings.Property(item => item.ReporterUsername).HasMaxLength(160).IsRequired();
        ePursuitSightings.Property(item => item.ReporterName).HasMaxLength(160).IsRequired();
        ePursuitSightings.Property(item => item.Direction).HasMaxLength(120).IsRequired();
        ePursuitSightings.Property(item => item.Note).HasMaxLength(1000).IsRequired();
        ePursuitSightings.Property(item => item.PhotoUrl).HasMaxLength(300);
        ePursuitSightings.Property(item => item.Mode).HasMaxLength(16).IsRequired();
        ePursuitSightings.Property(item => item.Status).HasMaxLength(16).IsRequired();
        ePursuitSightings.Property(item => item.ReviewedBy).HasMaxLength(160);
        ePursuitSightings.HasIndex(item => new { item.Status, item.CreatedAt });
        ePursuitSightings.HasIndex(item => new { item.CaseId, item.CreatedAt });

        var ePursuitDispatches = modelBuilder.Entity<PursuitDispatchRecord>();
        ePursuitDispatches.ToTable("PursuitDispatches");
        ePursuitDispatches.HasKey(item => item.Id);
        ePursuitDispatches.Property(item => item.PoliceUsername).HasMaxLength(160).IsRequired();
        ePursuitDispatches.Property(item => item.PoliceName).HasMaxLength(160).IsRequired();
        ePursuitDispatches.Property(item => item.Note).HasMaxLength(500).IsRequired();
        ePursuitDispatches.Property(item => item.Status).HasMaxLength(16).IsRequired();
        ePursuitDispatches.Property(item => item.AssignedBy).HasMaxLength(160).IsRequired();
        ePursuitDispatches.HasIndex(item => new { item.CaseId });
        ePursuitDispatches.HasIndex(item => new { item.PoliceUsername, item.Status });

        var eTrafficCameras = modelBuilder.Entity<TrafficCameraRecord>();
        eTrafficCameras.ToTable("TrafficCameras");
        eTrafficCameras.HasKey(item => item.Id);
        eTrafficCameras.Property(item => item.Name).HasMaxLength(160).IsRequired();
        eTrafficCameras.Property(item => item.SnapshotUrl).HasMaxLength(1000);
        eTrafficCameras.Property(item => item.PageUrl).HasMaxLength(1000);
        eTrafficCameras.Property(item => item.Source).HasMaxLength(300).IsRequired();
    }
}
