using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261207123000_GuestCheckoutMobileChallenges")]
public sealed class GuestCheckoutMobileChallenges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE moon.guest_checkout_mobile_challenges (
            "Id" uuid PRIMARY KEY,
            "ProjectId" uuid NOT NULL REFERENCES moon.projects("Id") ON DELETE RESTRICT,
            "MobileDigest" text NOT NULL CHECK ("MobileDigest" ~ '^[0-9a-f]{64}$'),
            "AddressDigest" text NOT NULL CHECK ("AddressDigest" ~ '^[0-9a-f]{64}$'),
            "CodeDigest" text NOT NULL CHECK ("CodeDigest" ~ '^[0-9a-f]{64}$'),
            "CreatedAtUtc" timestamptz NOT NULL,
            "CodeExpiresUtc" timestamptz NOT NULL CHECK ("CodeExpiresUtc" > "CreatedAtUtc"),
            "Sent" boolean NOT NULL DEFAULT false,
            "Superseded" boolean NOT NULL DEFAULT false,
            "VerifiedUtc" timestamptz NULL,
            "Attempts" integer NOT NULL DEFAULT 0 CHECK ("Attempts" BETWEEN 0 AND 5),
            CHECK ("VerifiedUtc" IS NULL OR ("Sent" AND "Attempts" > 0))
        );
        CREATE INDEX ix_guest_checkout_mobile_created ON moon.guest_checkout_mobile_challenges ("CreatedAtUtc");
        CREATE INDEX ix_guest_checkout_mobile_phone ON moon.guest_checkout_mobile_challenges ("MobileDigest","CreatedAtUtc");
        CREATE INDEX ix_guest_checkout_mobile_address ON moon.guest_checkout_mobile_challenges ("AddressDigest","CreatedAtUtc");
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE moon.guest_checkout_mobile_challenges;");
}
