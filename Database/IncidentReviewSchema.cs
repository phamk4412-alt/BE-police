namespace PoliceBackend.Database;
public static class IncidentReviewSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[Incidents]', N'U') IS NOT NULL
BEGIN
IF COL_LENGTH(N'[Incidents]', N'CompletedAt') IS NULL ALTER TABLE [Incidents] ADD [CompletedAt] datetimeoffset NULL;
IF COL_LENGTH(N'[Incidents]', N'PublicReviewStatus') IS NULL ALTER TABLE [Incidents] ADD [PublicReviewStatus] nvarchar(20) NOT NULL DEFAULT N'pending';
IF COL_LENGTH(N'[Incidents]', N'PublicationVersion') IS NULL ALTER TABLE [Incidents] ADD [PublicationVersion] uniqueidentifier NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
IF COL_LENGTH(N'[Incidents]', N'PublicDescription') IS NULL ALTER TABLE [Incidents] ADD [PublicDescription] nvarchar(1000) NULL;
IF COL_LENGTH(N'[Incidents]', N'ReviewedById') IS NULL ALTER TABLE [Incidents] ADD [ReviewedById] uniqueidentifier NULL;
IF COL_LENGTH(N'[Incidents]', N'ReviewedByName') IS NULL ALTER TABLE [Incidents] ADD [ReviewedByName] nvarchar(160) NULL;
IF COL_LENGTH(N'[Incidents]', N'ReviewedAt') IS NULL ALTER TABLE [Incidents] ADD [ReviewedAt] datetimeoffset NULL;
IF COL_LENGTH(N'[Incidents]', N'ReviewReason') IS NULL ALTER TABLE [Incidents] ADD [ReviewReason] nvarchar(1000) NULL;
END;
IF OBJECT_ID(N'[IncidentReviews]', N'U') IS NULL
BEGIN
CREATE TABLE [IncidentReviews] ([Id] uniqueidentifier NOT NULL PRIMARY KEY, [IncidentId] uniqueidentifier NOT NULL, [Version] uniqueidentifier NOT NULL,
[Decision] nvarchar(20) NOT NULL, [ReviewerId] uniqueidentifier NOT NULL, [ReviewerName] nvarchar(160) NOT NULL, [ReviewedAt] datetimeoffset NOT NULL,
[PublicDescription] nvarchar(1000) NULL, [Reason] nvarchar(1000) NULL);
CREATE UNIQUE INDEX [IX_IncidentReviews_IncidentId_Version] ON [IncidentReviews] ([IncidentId], [Version]);
END;
""";
    public const string Postgres = """
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "CompletedAt" timestamp with time zone NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "PublicReviewStatus" character varying(20) NOT NULL DEFAULT 'pending';
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "PublicationVersion" uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "PublicDescription" character varying(1000) NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "ReviewedById" uuid NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "ReviewedByName" character varying(160) NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "ReviewedAt" timestamp with time zone NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "ReviewReason" character varying(1000) NULL;
CREATE TABLE IF NOT EXISTS "IncidentReviews" ("Id" uuid NOT NULL PRIMARY KEY, "IncidentId" uuid NOT NULL, "Version" uuid NOT NULL,
"Decision" character varying(20) NOT NULL, "ReviewerId" uuid NOT NULL, "ReviewerName" character varying(160) NOT NULL, "ReviewedAt" timestamp with time zone NOT NULL,
"PublicDescription" character varying(1000) NULL, "Reason" character varying(1000) NULL);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_IncidentReviews_IncidentId_Version" ON "IncidentReviews" ("IncidentId", "Version");
""";
}
