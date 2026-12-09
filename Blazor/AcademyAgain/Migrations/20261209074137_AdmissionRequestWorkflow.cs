using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class AdmissionRequestWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "next_contact_at",
                table: "AdmissionRequests",
                type: "DATETIME",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "owner_user_id",
                table: "AdmissionRequests",
                type: "INT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "processed_at",
                table: "AdmissionRequests",
                type: "DATETIME",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "work_note",
                table: "AdmissionRequests",
                type: "NVARCHAR(1000)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "next_contact_at",
                table: "AdmissionRequests");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "AdmissionRequests");

            migrationBuilder.DropColumn(
                name: "processed_at",
                table: "AdmissionRequests");

            migrationBuilder.DropColumn(
                name: "work_note",
                table: "AdmissionRequests");
        }
    }
}
