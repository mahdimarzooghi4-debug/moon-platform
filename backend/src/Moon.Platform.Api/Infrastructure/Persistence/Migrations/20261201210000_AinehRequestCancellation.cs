using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;
[DbContext(typeof(MoonDbContext))]
[Migration("20261201210000_AinehRequestCancellation")]
public sealed class AinehRequestCancellation:Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        =>migrationBuilder.AddColumn<DateTimeOffset>("CancelledAtUtc","internal_user_requests",
            type:"timestamp with time zone",schema:"moon",nullable:true);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.internal_user_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS(SELECT 1 FROM moon.internal_user_requests WHERE "CancelledAtUtc" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove recorded request cancellation';
                END IF;
            END $$;
            """);
        migrationBuilder.DropColumn("CancelledAtUtc","internal_user_requests","moon");
    }
}
