using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PoliceBackend.Database;
namespace PoliceBackend.Migrations;
[DbContext(typeof(IncidentDbContext))]
[Migration("20261206090000_AddPoliceAcceptance")]
public sealed class AddPoliceAcceptance : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer") migrationBuilder.Sql(PoliceAcceptanceSchema.SqlServer);
        else if (ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL") migrationBuilder.Sql(PoliceAcceptanceSchema.Postgres);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var column in new[] { "AcceptedPoliceId", "AcceptedPoliceName", "AcceptedPoliceUsername", "PoliceAcceptedAt" })
            migrationBuilder.DropColumn(column, "Incidents");
    }
}
