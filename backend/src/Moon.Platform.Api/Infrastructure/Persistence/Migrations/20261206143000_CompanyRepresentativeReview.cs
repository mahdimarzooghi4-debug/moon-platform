using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261206143000_CompanyRepresentativeReview")]
public partial class CompanyRepresentativeReview : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        const string table = "company_representative_changes";
        migrationBuilder.AddColumn<string>("Status", table, type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "submitted", schema: "moon");
        migrationBuilder.AddColumn<string>("ReviewedBySubject", table, type: "character varying(200)", maxLength: 200, nullable: true, schema: "moon");
        migrationBuilder.AddColumn<string>("ReviewReason", table, type: "character varying(2000)", maxLength: 2000, nullable: true, schema: "moon");
        migrationBuilder.AddColumn<DateTimeOffset>("ReviewedAtUtc", table, type: "timestamp with time zone", nullable: true, schema: "moon");
        migrationBuilder.AddColumn<Guid>("ReviewCommandId", table, type: "uuid", nullable: true, schema: "moon");
        migrationBuilder.DropIndex("IX_company_representative_changes_CompanyId", table, schema: "moon");
        migrationBuilder.CreateIndex("IX_company_representative_changes_CompanyId", table, "CompanyId", schema: "moon", unique: true, filter: "\"Status\" <> 'rejected'");
        migrationBuilder.CreateIndex("IX_company_representative_changes_ReviewCommandId", table, "ReviewCommandId", schema: "moon", unique: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.company_representative_changes IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.company_representative_changes) THEN
                    RAISE EXCEPTION 'Representative review history must not be discarded.';
                END IF;
            END $$;
            """);
        const string table = "company_representative_changes";
        migrationBuilder.DropIndex("IX_company_representative_changes_CompanyId", table, schema: "moon");
        migrationBuilder.DropIndex("IX_company_representative_changes_ReviewCommandId", table, schema: "moon");
        foreach (var column in new[] { "Status", "ReviewedBySubject", "ReviewReason", "ReviewedAtUtc", "ReviewCommandId" })
            migrationBuilder.DropColumn(column, table, schema: "moon");
        migrationBuilder.CreateIndex("IX_company_representative_changes_CompanyId", table, "CompanyId", schema: "moon", unique: true);
    }
}
