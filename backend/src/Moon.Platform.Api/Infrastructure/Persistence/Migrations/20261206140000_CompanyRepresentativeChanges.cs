using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261206140000_CompanyRepresentativeChanges")]
public partial class CompanyRepresentativeChanges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "company_representative_changes", schema: "moon", columns: table => new
        {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            CompanyId = table.Column<Guid>(type: "uuid", nullable: false),
            RequestedBySubject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            FirstName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            LastName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            NationalId = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
            Mobile = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
            Position = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
            Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
            RepresentativeLetter = table.Column<byte[]>(type: "bytea", nullable: false),
            RequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
        }, constraints: table => table.PrimaryKey("PK_company_representative_changes", x => x.Id));
        migrationBuilder.CreateIndex(name: "IX_company_representative_changes_CompanyId", schema: "moon",
            table: "company_representative_changes", column: "CompanyId", unique: true);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.company_representative_changes IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.company_representative_changes) THEN
                    RAISE EXCEPTION 'Representative change requests must not be discarded.';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable(name: "company_representative_changes", schema: "moon");
    }
}
