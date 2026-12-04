using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261204150000_ProjectReceivingOrganization")]
public sealed class ProjectReceivingOrganization : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(name: "AssignedOrganizationId", schema: "moon", table: "projects", type: "uuid", nullable: true);
        migrationBuilder.CreateIndex("IX_projects_AssignedOrganizationId", "projects", "AssignedOrganizationId", schema: "moon");
        migrationBuilder.AddForeignKey(
            name: "FK_projects_organizations_AssignedOrganizationId",
            schema: "moon",
            table: "projects",
            column: "AssignedOrganizationId",
            principalSchema: "moon",
            principalTable: "organizations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey("FK_projects_organizations_AssignedOrganizationId", "projects", schema: "moon");
        migrationBuilder.DropIndex("IX_projects_AssignedOrganizationId", "projects", schema: "moon");
        migrationBuilder.DropColumn("AssignedOrganizationId", "projects", schema: "moon");
    }
}
