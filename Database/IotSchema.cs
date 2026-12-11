namespace PoliceBackend.Database;

// Bang cho camera IoT. DDL them moi, chay lai nhieu lan khong loi (giong ChatMessages).
public static class IotSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[IotDevices]', N'U') IS NULL
BEGIN
    CREATE TABLE [IotDevices] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(120) NOT NULL,
        [KeyHash] nvarchar(64) NOT NULL,
        [Latitude] float NOT NULL,
        [Longitude] float NOT NULL,
        [Address] nvarchar(500) NOT NULL,
        [ContactName] nvarchar(120) NOT NULL,
        [ContactPhone] nvarchar(32) NOT NULL,
        [IsActive] bit NOT NULL,
        [LastSeenAt] datetimeoffset NULL,
        [LastResult] nvarchar(500) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_IotDevices] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IotDevices_KeyHash' AND object_id = OBJECT_ID(N'[IotDevices]'))
    CREATE UNIQUE INDEX [IX_IotDevices_KeyHash] ON [IotDevices] ([KeyHash]);

IF OBJECT_ID(N'[IotCallAttempts]', N'U') IS NULL
BEGIN
    CREATE TABLE [IotCallAttempts] (
        [Id] uniqueidentifier NOT NULL,
        [IncidentId] uniqueidentifier NOT NULL,
        [Outcome] nvarchar(16) NOT NULL,
        [Note] nvarchar(500) NOT NULL,
        [SupportName] nvarchar(160) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_IotCallAttempts] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_IotCallAttempts_IncidentId_CreatedAt' AND object_id = OBJECT_ID(N'[IotCallAttempts]'))
    CREATE INDEX [IX_IotCallAttempts_IncidentId_CreatedAt] ON [IotCallAttempts] ([IncidentId], [CreatedAt]);
""";

    public const string Postgres = """
CREATE TABLE IF NOT EXISTS "IotDevices" (
    "Id" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "KeyHash" character varying(64) NOT NULL,
    "Latitude" double precision NOT NULL,
    "Longitude" double precision NOT NULL,
    "Address" character varying(500) NOT NULL,
    "ContactName" character varying(120) NOT NULL,
    "ContactPhone" character varying(32) NOT NULL,
    "IsActive" boolean NOT NULL,
    "LastSeenAt" timestamp with time zone NULL,
    "LastResult" character varying(500) NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_IotDevices" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_IotDevices_KeyHash" ON "IotDevices" ("KeyHash");

CREATE TABLE IF NOT EXISTS "IotCallAttempts" (
    "Id" uuid NOT NULL,
    "IncidentId" uuid NOT NULL,
    "Outcome" character varying(16) NOT NULL,
    "Note" character varying(500) NOT NULL,
    "SupportName" character varying(160) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_IotCallAttempts" PRIMARY KEY ("Id")
);

CREATE INDEX IF NOT EXISTS "IX_IotCallAttempts_IncidentId_CreatedAt" ON "IotCallAttempts" ("IncidentId", "CreatedAt");
""";
}
