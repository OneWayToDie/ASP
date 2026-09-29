using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class FiredUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "fire_date",
                table: "Users",
                type: "DATE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fire_reason",
                table: "Users",
                type: "NVARCHAR(500)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fire_date",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "fire_reason",
                table: "Users");
        }
    }
}
