using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class Homework : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HomeworkFiles",
                columns: table => new
                {
                    file_id = table.Column<long>(type: "BIGINT", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    submission_id = table.Column<long>(type: "BIGINT", nullable: false),
                    file_name = table.Column<string>(type: "NVARCHAR(260)", nullable: false),
                    content = table.Column<byte[]>(type: "VARBINARY(MAX)", nullable: false),
                    size_bytes = table.Column<int>(type: "int", nullable: false),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HomeworkFiles", x => x.file_id);
                });

            migrationBuilder.CreateTable(
                name: "Homeworks",
                columns: table => new
                {
                    homework_id = table.Column<long>(type: "BIGINT", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    lesson_id = table.Column<long>(type: "BIGINT", nullable: false),
                    title = table.Column<string>(type: "NVARCHAR(200)", nullable: false),
                    description = table.Column<string>(type: "NVARCHAR(2000)", nullable: true),
                    due_date = table.Column<DateTime>(type: "DATE", nullable: true),
                    created_by = table.Column<int>(type: "int", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Homeworks", x => x.homework_id);
                });

            migrationBuilder.CreateTable(
                name: "HomeworkSubmissions",
                columns: table => new
                {
                    submission_id = table.Column<long>(type: "BIGINT", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    homework_id = table.Column<long>(type: "BIGINT", nullable: false),
                    student_id = table.Column<int>(type: "int", nullable: false),
                    github_url = table.Column<string>(type: "NVARCHAR(300)", nullable: true),
                    comment = table.Column<string>(type: "NVARCHAR(1000)", nullable: true),
                    submitted_at = table.Column<DateTime>(type: "DATETIME2", nullable: false),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HomeworkSubmissions", x => x.submission_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HomeworkFiles_submission_id",
                table: "HomeworkFiles",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "IX_Homeworks_lesson_id",
                table: "Homeworks",
                column: "lesson_id");

            migrationBuilder.CreateIndex(
                name: "IX_HomeworkSubmissions_homework_id_student_id",
                table: "HomeworkSubmissions",
                columns: new[] { "homework_id", "student_id" },
                unique: true,
                filter: "[is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_HomeworkSubmissions_student_id",
                table: "HomeworkSubmissions",
                column: "student_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HomeworkFiles");

            migrationBuilder.DropTable(
                name: "Homeworks");

            migrationBuilder.DropTable(
                name: "HomeworkSubmissions");
        }
    }
}
