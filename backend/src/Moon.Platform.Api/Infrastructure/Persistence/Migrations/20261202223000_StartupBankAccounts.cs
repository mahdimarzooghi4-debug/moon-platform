using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261202223000_StartupBankAccounts")]
public sealed class StartupBankAccounts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE moon.startup_bank_accounts (
            "OrganizationId" uuid PRIMARY KEY REFERENCES moon.organizations ("Id") ON DELETE RESTRICT,
            "Sheba" varchar(26) NOT NULL CHECK ("Sheba" ~ '^IR[0-9]{24}$')
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE moon.startup_bank_accounts IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM moon.startup_bank_accounts) THEN
                RAISE EXCEPTION 'Startup bank account records require an explicit preservation plan';
            END IF;
        END $$;
        DROP TABLE moon.startup_bank_accounts;
        """);
}
