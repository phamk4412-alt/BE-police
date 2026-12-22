namespace PoliceBackend.Database;

// Bang luu file ghi am tieng on. DDL them moi, chay lai nhieu lan khong loi (giong IotSchema).
public static class NoiseSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[NoiseRecordings]', N'U') IS NULL
BEGIN
    CREATE TABLE [NoiseRecordings] (
        [Id] uniqueidentifier NOT NULL,
        [ContentType] nvarchar(64) NOT NULL,
        [Data] varbinary(max) NOT NULL,
        [DurationSeconds] float NOT NULL,
        [Metrics] nvarchar(max) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_NoiseRecordings] PRIMARY KEY ([Id])
    );
END;
""";

    public const string Postgres = """
CREATE TABLE IF NOT EXISTS "NoiseRecordings" (
    "Id" uuid NOT NULL,
    "ContentType" character varying(64) NOT NULL,
    "Data" bytea NOT NULL,
    "DurationSeconds" double precision NOT NULL,
    "Metrics" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_NoiseRecordings" PRIMARY KEY ("Id")
);
""";
}
