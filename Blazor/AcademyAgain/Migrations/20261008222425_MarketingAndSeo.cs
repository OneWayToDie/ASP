using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class MarketingAndSeo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "campaign_id",
                table: "AdmissionRequests",
                type: "INT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "AdmissionRequests",
                type: "NVARCHAR(100)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AdCampaigns",
                columns: table => new
                {
                    campaign_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "NVARCHAR(150)", nullable: false),
                    channel = table.Column<string>(type: "NVARCHAR(50)", nullable: true),
                    budget = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    spent = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    starts_at = table.Column<DateTime>(type: "DATETIME", nullable: true),
                    ends_at = table.Column<DateTime>(type: "DATETIME", nullable: true),
                    status = table.Column<byte>(type: "TINYINT", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR(50)", nullable: true),
                    note = table.Column<string>(type: "NVARCHAR(500)", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false),
                    created_by = table.Column<int>(type: "INT", nullable: true),
                    created_at = table.Column<DateTime>(type: "DATETIME", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdCampaigns", x => x.campaign_id);
                    table.CheckConstraint("CK_AdCampaigns_Money", "[budget] >= 0 AND [spent] >= 0");
                    table.CheckConstraint("CK_AdCampaigns_Status", "[status] BETWEEN 0 AND 3");
                });

            migrationBuilder.CreateTable(
                name: "SeoMetas",
                columns: table => new
                {
                    seo_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    page_key = table.Column<string>(type: "NVARCHAR(50)", nullable: false),
                    title = table.Column<string>(type: "NVARCHAR(200)", nullable: true),
                    description = table.Column<string>(type: "NVARCHAR(400)", nullable: true),
                    updated_at = table.Column<DateTime>(type: "DATETIME", nullable: true),
                    updated_by = table.Column<int>(type: "INT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeoMetas", x => x.seo_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdmissionRequests_campaign_id",
                table: "AdmissionRequests",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "IX_AdCampaigns_code",
                table: "AdCampaigns",
                column: "code",
                unique: true,
                filter: "[code] IS NOT NULL AND [is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SeoMetas_page_key",
                table: "SeoMetas",
                column: "page_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdCampaigns");

            migrationBuilder.DropTable(
                name: "SeoMetas");

            migrationBuilder.DropIndex(
                name: "IX_AdmissionRequests_campaign_id",
                table: "AdmissionRequests");

            migrationBuilder.DropColumn(
                name: "campaign_id",
                table: "AdmissionRequests");

            migrationBuilder.DropColumn(
                name: "source",
                table: "AdmissionRequests");
        }
    }
}
