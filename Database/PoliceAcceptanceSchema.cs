namespace PoliceBackend.Database;
// The legacy bootstrap creates Incidents after migrations on an empty database.
// Both paths use the same additive, repeatable DDL; existing rows remain unclaimed.
public static class PoliceAcceptanceSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[Incidents]', N'U') IS NOT NULL
BEGIN
IF COL_LENGTH(N'[Incidents]', N'AcceptedPoliceId') IS NULL ALTER TABLE [Incidents] ADD [AcceptedPoliceId] uniqueidentifier NULL;
IF COL_LENGTH(N'[Incidents]', N'AcceptedPoliceName') IS NULL ALTER TABLE [Incidents] ADD [AcceptedPoliceName] nvarchar(160) NULL;
IF COL_LENGTH(N'[Incidents]', N'AcceptedPoliceUsername') IS NULL ALTER TABLE [Incidents] ADD [AcceptedPoliceUsername] nvarchar(254) NULL;
IF COL_LENGTH(N'[Incidents]', N'PoliceAcceptedAt') IS NULL ALTER TABLE [Incidents] ADD [PoliceAcceptedAt] datetimeoffset NULL;
END;
""";
    public const string Postgres = """
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "AcceptedPoliceId" uuid NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "AcceptedPoliceName" character varying(160) NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "AcceptedPoliceUsername" character varying(254) NULL;
ALTER TABLE IF EXISTS "Incidents" ADD COLUMN IF NOT EXISTS "PoliceAcceptedAt" timestamp with time zone NULL;
""";
}
