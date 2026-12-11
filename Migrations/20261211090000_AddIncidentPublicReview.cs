using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PoliceBackend.Database;
namespace PoliceBackend.Migrations;
[DbContext(typeof(IncidentDbContext))]
[Migration("20261211090000_AddIncidentPublicReview")]
public sealed class AddIncidentPublicReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer") migrationBuilder.Sql(IncidentReviewSchema.SqlServer);
        else if (ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL") migrationBuilder.Sql(IncidentReviewSchema.Postgres);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("IncidentReviews");
        foreach (var column in new[] { "CompletedAt", "PublicReviewStatus", "PublicationVersion", "PublicDescription", "ReviewedById", "ReviewedByName", "ReviewedAt", "ReviewReason" }) migrationBuilder.DropColumn(column, "Incidents");
    }
}
