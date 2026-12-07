using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261207143000_TaxCertificateSignatureTruncateGuard")]
public sealed class TaxCertificateSignatureTruncateGuard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        CREATE TRIGGER guard_certificate_signature_artifact_truncate BEFORE TRUNCATE
          ON moon.tax_certificate_signature_artifacts FOR EACH STATEMENT
          EXECUTE FUNCTION moon.guard_certificate_signature_artifact();
        """);
    protected override void Down(MigrationBuilder migrationBuilder)=>migrationBuilder.Sql("""
        DROP TRIGGER guard_certificate_signature_artifact_truncate ON moon.tax_certificate_signature_artifacts;
        """);
}
