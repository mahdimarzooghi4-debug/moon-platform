using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261205100000_FundingContributorSource")]
public sealed class FundingContributorSource : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ContributorType",
            schema: "moon",
            table: "funding_commitments",
            type: "character varying(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "unknown");

        migrationBuilder.AddColumn<Guid>(
            name: "ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_funding_commitments_ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments",
            column: "ContributorOrganizationId");

        migrationBuilder.AddForeignKey(
            name: "FK_funding_commitments_organizations_ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments",
            column: "ContributorOrganizationId",
            principalSchema: "moon",
            principalTable: "organizations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS (
                    SELECT 1 FROM moon.funding_commitments
                    WHERE "ContributorType" <> 'unknown' OR "ContributorOrganizationId" IS NOT NULL
                ) THEN
                    RAISE EXCEPTION 'Funding contributor source history exists; explicit recovery plan required';
                END IF;
            END $$;
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_funding_commitments_organizations_ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments");

        migrationBuilder.DropIndex(
            name: "IX_funding_commitments_ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments");

        migrationBuilder.DropColumn(
            name: "ContributorType",
            schema: "moon",
            table: "funding_commitments");

        migrationBuilder.DropColumn(
            name: "ContributorOrganizationId",
            schema: "moon",
            table: "funding_commitments");
    }
}
