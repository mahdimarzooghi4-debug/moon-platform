using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;
[DbContext(typeof(MoonDbContext))]
[Migration("20261201200000_UnifiedAinehUserIntent")]
public sealed class UnifiedAinehUserIntent:Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("FirstName","internal_user_requests",type:"character varying(99)",schema:"moon",nullable:true);
        migrationBuilder.AddColumn<string>("LastName","internal_user_requests",type:"character varying(99)",schema:"moon",nullable:true);
        migrationBuilder.AddColumn<string>("InitialOperationsJson","internal_user_requests",type:"text",schema:"moon",nullable:true);
        migrationBuilder.AddColumn<Guid>("ApprovalAcceptanceEventId","internal_user_requests",type:"uuid",schema:"moon",nullable:true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.internal_user_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS(SELECT 1 FROM moon.internal_user_requests WHERE "FirstName" IS NOT NULL OR "LastName" IS NOT NULL OR
                    "InitialOperationsJson" IS NOT NULL OR "ApprovalAcceptanceEventId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove recorded unified user intent';
                END IF;
            END $$;
            """);
        foreach(var column in new[]{"FirstName","LastName","InitialOperationsJson","ApprovalAcceptanceEventId"})
            migrationBuilder.DropColumn(column,"internal_user_requests","moon");
    }
}
