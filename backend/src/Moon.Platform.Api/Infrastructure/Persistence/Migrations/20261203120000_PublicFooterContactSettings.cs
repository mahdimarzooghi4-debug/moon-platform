using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261203120000_PublicFooterContactSettings")]
public sealed class PublicFooterContactSettingsMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE moon.public_footer_contact_settings (
            "Id" integer PRIMARY KEY NOT NULL,
            "Phone" varchar(40),
            "Email" varchar(254),
            "Address" varchar(500),
            "InstagramUrl" varchar(500),
            "LinkedInUrl" varchar(500),
            "TelegramUrl" varchar(500),
            "BaleUrl" varchar(500),
            "Revision" integer NOT NULL,
            "UpdatedAtUtc" timestamp with time zone NOT NULL
        );
        INSERT INTO moon.public_footer_contact_settings
            ("Id","Phone","Email","Address","InstagramUrl","LinkedInUrl","TelegramUrl","BaleUrl","Revision","UpdatedAtUtc")
        VALUES
            (1,'021-66485374','info@mahcsr.ir',
             'تهران، خیابان انقلاب، خیابان رازی، کوچه شهبازیان، پلاک ۲۲',
             NULL,NULL,NULL,NULL,1,CURRENT_TIMESTAMP);
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE moon.public_footer_contact_settings IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM moon.public_footer_contact_settings) THEN
                RAISE EXCEPTION 'Public footer contact settings require an explicit preservation plan';
            END IF;
        END $$;
        DROP TABLE moon.public_footer_contact_settings;
        """);
}
