using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class MarketingAnalytics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MetricSettings",
                columns: table => new
                {
                    key = table.Column<string>(type: "NVARCHAR(50)", nullable: false),
                    color = table.Column<string>(type: "NVARCHAR(9)", nullable: false),
                    updated_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    updated_by = table.Column<int>(type: "INT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetricSettings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "SiteVisits",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    visit_date = table.Column<DateTime>(type: "DATE", nullable: false),
                    path = table.Column<string>(type: "NVARCHAR(200)", nullable: false),
                    hits = table.Column<int>(type: "INT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteVisits", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SiteVisits_visit_date_path",
                table: "SiteVisits",
                columns: new[] { "visit_date", "path" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MetricSettings");

            migrationBuilder.DropTable(
                name: "SiteVisits");
        }
    }
}
