using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261207160000_AdminNewsArticleBody")]
public sealed class AdminNewsArticleBody : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "Body", schema: "moon", table: "admin_news_articles",
            type: "character varying(40000)", maxLength: 40000, nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "Body", schema: "moon", table: "admin_news_articles");
}
