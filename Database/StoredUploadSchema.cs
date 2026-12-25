namespace PoliceBackend.Database;

// Bang luu ban sao anh bao cao/camera. DDL chay lai nhieu lan khong loi.
public static class StoredUploadSchema
{
    public const string SqlServer = """
IF OBJECT_ID(N'[StoredUploads]', N'U') IS NULL
BEGIN
    CREATE TABLE [StoredUploads] (
        [FileName] nvarchar(80) NOT NULL,
        [ContentType] nvarchar(64) NOT NULL,
        [Bytes] varbinary(max) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        CONSTRAINT [PK_StoredUploads] PRIMARY KEY ([FileName])
    );
END;
""";

    public const string Postgres = """
CREATE TABLE IF NOT EXISTS "StoredUploads" (
    "FileName" character varying(80) NOT NULL,
    "ContentType" character varying(64) NOT NULL,
    "Bytes" bytea NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_StoredUploads" PRIMARY KEY ("FileName")
);
""";
}
