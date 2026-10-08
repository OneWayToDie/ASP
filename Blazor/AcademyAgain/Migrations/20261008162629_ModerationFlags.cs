using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class ModerationFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "mute_reason",
                table: "Users",
                type: "NVARCHAR(500)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "muted",
                table: "Users",
                type: "BIT",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "muted_by",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "profile_lock_reason",
                table: "Users",
                type: "NVARCHAR(500)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "profile_locked",
                table: "Users",
                type: "BIT",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "profile_locked_by",
                table: "Users",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "mute_reason",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "muted",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "muted_by",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "profile_lock_reason",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "profile_locked",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "profile_locked_by",
                table: "Users");
        }
    }
}
