namespace PoliceBackend.Database;

// Bang cho he thong truy bat nhanh. DDL them moi, chay lai nhieu lan khong loi (giong IotSchema).
public static class PursuitSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[WantedPersons]', N'U') IS NULL
BEGIN
    CREATE TABLE [WantedPersons] (
        [Id] uniqueidentifier NOT NULL,
        [FullName] nvarchar(160) NOT NULL,
        [Alias] nvarchar(160) NOT NULL,
        [BirthYear] int NULL,
        [Gender] nvarchar(16) NOT NULL,
        [Crime] nvarchar(500) NOT NULL,
        [DangerLevel] nvarchar(16) NOT NULL,
        [Features] nvarchar(1000) NOT NULL,
        [LastKnownArea] nvarchar(300) NOT NULL,
        [PhotoUrl] nvarchar(1000) NULL,
        [SourceNote] nvarchar(500) NOT NULL,
        [IsSample] bit NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_WantedPersons] PRIMARY KEY ([Id])
    );
END;

IF OBJECT_ID(N'[PursuitCases]', N'U') IS NULL
BEGIN
    CREATE TABLE [PursuitCases] (
        [Id] uniqueidentifier NOT NULL,
        [Title] nvarchar(200) NOT NULL,
        [Description] nvarchar(2000) NOT NULL,
        [WantedPersonId] uniqueidentifier NULL,
        [Status] nvarchar(16) NOT NULL,
        [CreatedBy] nvarchar(160) NOT NULL,
        [LastLatitude] float NULL,
        [LastLongitude] float NULL,
        [LastHeading] float NULL,
        [LastSeenAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [ClosedAt] datetimeoffset NULL,
        CONSTRAINT [PK_PursuitCases] PRIMARY KEY ([Id])
    );
END;

IF OBJECT_ID(N'[PursuitSightings]', N'U') IS NULL
BEGIN
    CREATE TABLE [PursuitSightings] (
        [Id] uniqueidentifier NOT NULL,
        [CaseId] uniqueidentifier NULL,
        [WantedPersonId] uniqueidentifier NULL,
        [ReporterUsername] nvarchar(160) NOT NULL,
        [ReporterName] nvarchar(160) NOT NULL,
        [Latitude] float NOT NULL,
        [Longitude] float NOT NULL,
        [AccuracyMeters] float NULL,
        [HeadingDegrees] float NULL,
        [Direction] nvarchar(120) NOT NULL,
        [Note] nvarchar(1000) NOT NULL,
        [PhotoUrl] nvarchar(300) NULL,
        [Mode] nvarchar(16) NOT NULL,
        [Status] nvarchar(16) NOT NULL,
        [ReviewedBy] nvarchar(160) NULL,
        [ReviewedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_PursuitSightings] PRIMARY KEY ([Id])
    );
END;

IF OBJECT_ID(N'[PursuitDispatches]', N'U') IS NULL
BEGIN
    CREATE TABLE [PursuitDispatches] (
        [Id] uniqueidentifier NOT NULL,
        [CaseId] uniqueidentifier NOT NULL,
        [PoliceUsername] nvarchar(160) NOT NULL,
        [PoliceName] nvarchar(160) NOT NULL,
        [TargetLatitude] float NOT NULL,
        [TargetLongitude] float NOT NULL,
        [Note] nvarchar(500) NOT NULL,
        [Status] nvarchar(16) NOT NULL,
        [AssignedBy] nvarchar(160) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_PursuitDispatches] PRIMARY KEY ([Id])
    );
END;

IF OBJECT_ID(N'[TrafficCameras]', N'U') IS NULL
BEGIN
    CREATE TABLE [TrafficCameras] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(160) NOT NULL,
        [Latitude] float NOT NULL,
        [Longitude] float NOT NULL,
        [SnapshotUrl] nvarchar(1000) NULL,
        [PageUrl] nvarchar(1000) NULL,
        [RefreshSeconds] int NOT NULL,
        [Source] nvarchar(300) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_TrafficCameras] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PursuitSightings_Status_CreatedAt' AND object_id = OBJECT_ID(N'[PursuitSightings]'))
    CREATE INDEX [IX_PursuitSightings_Status_CreatedAt] ON [PursuitSightings] ([Status], [CreatedAt]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PursuitSightings_CaseId_CreatedAt' AND object_id = OBJECT_ID(N'[PursuitSightings]'))
    CREATE INDEX [IX_PursuitSightings_CaseId_CreatedAt] ON [PursuitSightings] ([CaseId], [CreatedAt]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PursuitDispatches_CaseId' AND object_id = OBJECT_ID(N'[PursuitDispatches]'))
    CREATE INDEX [IX_PursuitDispatches_CaseId] ON [PursuitDispatches] ([CaseId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PursuitDispatches_PoliceUsername_Status' AND object_id = OBJECT_ID(N'[PursuitDispatches]'))
    CREATE INDEX [IX_PursuitDispatches_PoliceUsername_Status] ON [PursuitDispatches] ([PoliceUsername], [Status]);

""";

    public const string Postgres = """
CREATE TABLE IF NOT EXISTS "WantedPersons" (
    "Id" uuid NOT NULL,
    "FullName" character varying(160) NOT NULL,
    "Alias" character varying(160) NOT NULL,
    "BirthYear" integer NULL,
    "Gender" character varying(16) NOT NULL,
    "Crime" character varying(500) NOT NULL,
    "DangerLevel" character varying(16) NOT NULL,
    "Features" character varying(1000) NOT NULL,
    "LastKnownArea" character varying(300) NOT NULL,
    "PhotoUrl" character varying(1000) NULL,
    "SourceNote" character varying(500) NOT NULL,
    "IsSample" boolean NOT NULL,
    "IsActive" boolean NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_WantedPersons" PRIMARY KEY ("Id")
);

CREATE TABLE IF NOT EXISTS "PursuitCases" (
    "Id" uuid NOT NULL,
    "Title" character varying(200) NOT NULL,
    "Description" character varying(2000) NOT NULL,
    "WantedPersonId" uuid NULL,
    "Status" character varying(16) NOT NULL,
    "CreatedBy" character varying(160) NOT NULL,
    "LastLatitude" double precision NULL,
    "LastLongitude" double precision NULL,
    "LastHeading" double precision NULL,
    "LastSeenAt" timestamp with time zone NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "ClosedAt" timestamp with time zone NULL,
    CONSTRAINT "PK_PursuitCases" PRIMARY KEY ("Id")
);

CREATE TABLE IF NOT EXISTS "PursuitSightings" (
    "Id" uuid NOT NULL,
    "CaseId" uuid NULL,
    "WantedPersonId" uuid NULL,
    "ReporterUsername" character varying(160) NOT NULL,
    "ReporterName" character varying(160) NOT NULL,
    "Latitude" double precision NOT NULL,
    "Longitude" double precision NOT NULL,
    "AccuracyMeters" double precision NULL,
    "HeadingDegrees" double precision NULL,
    "Direction" character varying(120) NOT NULL,
    "Note" character varying(1000) NOT NULL,
    "PhotoUrl" character varying(300) NULL,
    "Mode" character varying(16) NOT NULL,
    "Status" character varying(16) NOT NULL,
    "ReviewedBy" character varying(160) NULL,
    "ReviewedAt" timestamp with time zone NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_PursuitSightings" PRIMARY KEY ("Id")
);

CREATE TABLE IF NOT EXISTS "PursuitDispatches" (
    "Id" uuid NOT NULL,
    "CaseId" uuid NOT NULL,
    "PoliceUsername" character varying(160) NOT NULL,
    "PoliceName" character varying(160) NOT NULL,
    "TargetLatitude" double precision NOT NULL,
    "TargetLongitude" double precision NOT NULL,
    "Note" character varying(500) NOT NULL,
    "Status" character varying(16) NOT NULL,
    "AssignedBy" character varying(160) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_PursuitDispatches" PRIMARY KEY ("Id")
);

CREATE TABLE IF NOT EXISTS "TrafficCameras" (
    "Id" uuid NOT NULL,
    "Name" character varying(160) NOT NULL,
    "Latitude" double precision NOT NULL,
    "Longitude" double precision NOT NULL,
    "SnapshotUrl" character varying(1000) NULL,
    "PageUrl" character varying(1000) NULL,
    "RefreshSeconds" integer NOT NULL,
    "Source" character varying(300) NOT NULL,
    "IsActive" boolean NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_TrafficCameras" PRIMARY KEY ("Id")
);

CREATE INDEX IF NOT EXISTS "IX_PursuitSightings_Status_CreatedAt" ON "PursuitSightings" ("Status", "CreatedAt");
CREATE INDEX IF NOT EXISTS "IX_PursuitSightings_CaseId_CreatedAt" ON "PursuitSightings" ("CaseId", "CreatedAt");
CREATE INDEX IF NOT EXISTS "IX_PursuitDispatches_CaseId" ON "PursuitDispatches" ("CaseId");
CREATE INDEX IF NOT EXISTS "IX_PursuitDispatches_PoliceUsername_Status" ON "PursuitDispatches" ("PoliceUsername", "Status");
""";
}
