using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261207133000_DirectPaymentSmsEvidence")]
public sealed class DirectPaymentSmsEvidence : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TABLE moon.direct_payment_sms_evidence (
            "ReceiptId" uuid PRIMARY KEY REFERENCES moon.direct_funding_receipts("Id") ON DELETE RESTRICT,
            "Mobile" varchar(11) NOT NULL CHECK ("Mobile" ~ '^09[0-9]{9}$'),
            "BankReference" varchar(200) NOT NULL CHECK ("BankReference" ~ '^[A-Za-z0-9_-]+$')
        );
        CREATE FUNCTION moon.guard_direct_payment_sms_evidence() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'Payment SMS evidence is immutable' USING ERRCODE='23514';
        END $$;
        CREATE TRIGGER guard_direct_payment_sms_evidence BEFORE UPDATE OR DELETE
          ON moon.direct_payment_sms_evidence FOR EACH ROW EXECUTE FUNCTION moon.guard_direct_payment_sms_evidence();
        CREATE TRIGGER guard_direct_payment_sms_evidence_truncate BEFORE TRUNCATE
          ON moon.direct_payment_sms_evidence FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_direct_payment_sms_evidence();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        LOCK TABLE moon.direct_payment_sms_evidence IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM moon.direct_payment_sms_evidence) THEN
                RAISE EXCEPTION 'Payment SMS evidence exists; explicit preservation plan required';
            END IF;
        END $$;
        DROP TABLE moon.direct_payment_sms_evidence;
        DROP FUNCTION moon.guard_direct_payment_sms_evidence();
        """);
}
