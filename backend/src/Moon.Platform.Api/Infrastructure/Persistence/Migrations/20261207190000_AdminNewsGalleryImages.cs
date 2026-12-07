using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261207190000_AdminNewsGalleryImages")]
public sealed class AdminNewsGalleryImages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "admin_news_gallery_images", schema: "moon",
            columns: table => new
            {
                NewsId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Slot = table.Column<int>(type: "integer", nullable: false),
                FileName = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                ContentType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Data = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin_news_gallery_images", x => new { x.NewsId, x.Slot });
                table.CheckConstraint("CK_news_gallery_slot", "\"Slot\" BETWEEN 2 AND 6");
                table.ForeignKey("FK_admin_news_gallery_images_admin_news_articles_NewsId",
                    x => x.NewsId, principalSchema: "moon", principalTable: "admin_news_articles",
                    principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });
    }
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "admin_news_gallery_images", schema: "moon");
}
