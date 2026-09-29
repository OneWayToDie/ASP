using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class StudentPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CourseDisciplines",
                columns: table => new
                {
                    course_id = table.Column<int>(type: "INT", nullable: false),
                    discipline_id = table.Column<short>(type: "SMALLINT", nullable: false),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseDisciplines", x => new { x.course_id, x.discipline_id });
                });

            migrationBuilder.CreateTable(
                name: "Courses",
                columns: table => new
                {
                    course_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    name = table.Column<string>(type: "NVARCHAR(200)", nullable: false),
                    direction_id = table.Column<byte>(type: "TINYINT", nullable: false),
                    price = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Courses", x => x.course_id);
                });

            migrationBuilder.CreateTable(
                name: "OrgSettings",
                columns: table => new
                {
                    setting_id = table.Column<byte>(type: "TINYINT", nullable: false),
                    inn = table.Column<string>(type: "NVARCHAR(20)", nullable: true),
                    kpp = table.Column<string>(type: "NVARCHAR(20)", nullable: true),
                    ogrn = table.Column<string>(type: "NVARCHAR(20)", nullable: true),
                    bank_name = table.Column<string>(type: "NVARCHAR(150)", nullable: true),
                    account = table.Column<string>(type: "NVARCHAR(20)", nullable: true),
                    bik = table.Column<string>(type: "NVARCHAR(20)", nullable: true),
                    address = table.Column<string>(type: "NVARCHAR(300)", nullable: true),
                    email = table.Column<string>(type: "NVARCHAR(150)", nullable: true),
                    phone = table.Column<string>(type: "NVARCHAR(50)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgSettings", x => x.setting_id);
                    table.CheckConstraint("CK_OrgSettings_Singleton", "[setting_id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "StudentInvoices",
                columns: table => new
                {
                    invoice_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    user_id = table.Column<int>(type: "INT", nullable: false),
                    course_id = table.Column<int>(type: "INT", nullable: false),
                    amount = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    period = table.Column<DateTime>(type: "DATE", nullable: false),
                    status = table.Column<byte>(type: "TINYINT", nullable: false),
                    created_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentInvoices", x => x.invoice_id);
                    table.CheckConstraint("CK_StudentInvoice_Period", "DATEPART(MONTH, [period]) = 1 AND DATEPART(DAY, [period]) = 1");
                    table.CheckConstraint("CK_StudentInvoice_Status", "[status] BETWEEN 0 AND 2");
                });

            migrationBuilder.CreateTable(
                name: "StudentPayments",
                columns: table => new
                {
                    payment_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    invoice_id = table.Column<int>(type: "INT", nullable: false),
                    paid_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    amount = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    method = table.Column<byte>(type: "TINYINT", nullable: false),
                    receipt_no = table.Column<string>(type: "NVARCHAR(50)", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentPayments", x => x.payment_id);
                    table.CheckConstraint("CK_StudentPayment_Amount", "[amount] > 0");
                    table.CheckConstraint("CK_StudentPayment_Method", "[method] BETWEEN 1 AND 4");
                });

            // Ссылки на деньги и состав. Без них счёт мог бы ссылаться на
            // несуществующий курс, а платёж — на несуществующий счёт.
            // Создаются сырым SQL по образцу PayrollCore: навигационных
            // свойств в модели EF этого проекта нет ни у одной таблицы.
            migrationBuilder.Sql(@"
IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('Courses')
      AND [referenced_object_id] = OBJECT_ID('Directions')
)
BEGIN
    ALTER TABLE [Courses] ADD CONSTRAINT [FK_Courses_Directions]
        FOREIGN KEY ([direction_id]) REFERENCES [Directions] ([direction_id]);
END

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('CourseDisciplines')
      AND [referenced_object_id] = OBJECT_ID('Courses')
)
BEGIN
    ALTER TABLE [CourseDisciplines] ADD CONSTRAINT [FK_CourseDisciplines_Courses]
        FOREIGN KEY ([course_id]) REFERENCES [Courses] ([course_id]);
END

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('CourseDisciplines')
      AND [referenced_object_id] = OBJECT_ID('Disciplines')
)
BEGIN
    ALTER TABLE [CourseDisciplines] ADD CONSTRAINT [FK_CourseDisciplines_Disciplines]
        FOREIGN KEY ([discipline_id]) REFERENCES [Disciplines] ([discipline_id]);
END

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('StudentInvoices')
      AND [referenced_object_id] = OBJECT_ID('Users')
)
BEGIN
    ALTER TABLE [StudentInvoices] ADD CONSTRAINT [FK_StudentInvoices_Users]
        FOREIGN KEY ([user_id]) REFERENCES [Users] ([user_id]);
END

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('StudentInvoices')
      AND [referenced_object_id] = OBJECT_ID('Courses')
)
BEGIN
    ALTER TABLE [StudentInvoices] ADD CONSTRAINT [FK_StudentInvoices_Courses]
        FOREIGN KEY ([course_id]) REFERENCES [Courses] ([course_id]);
END

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('StudentPayments')
      AND [referenced_object_id] = OBJECT_ID('StudentInvoices')
)
BEGIN
    ALTER TABLE [StudentPayments] ADD CONSTRAINT [FK_StudentPayments_StudentInvoices]
        FOREIGN KEY ([invoice_id]) REFERENCES [StudentInvoices] ([invoice_id]);
END
");

            migrationBuilder.CreateIndex(
                name: "IX_CourseDisciplines_discipline_id",
                table: "CourseDisciplines",
                column: "discipline_id");

            migrationBuilder.CreateIndex(
                name: "IX_Courses_direction_id",
                table: "Courses",
                column: "direction_id");

            migrationBuilder.CreateIndex(
                name: "IX_Courses_name",
                table: "Courses",
                column: "name",
                unique: true,
                filter: "[is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StudentInvoices_status",
                table: "StudentInvoices",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_StudentInvoices_user_id",
                table: "StudentInvoices",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_StudentInvoices_user_id_course_id_period",
                table: "StudentInvoices",
                columns: new[] { "user_id", "course_id", "period" },
                unique: true,
                filter: "[is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_StudentPayments_invoice_id",
                table: "StudentPayments",
                column: "invoice_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CourseDisciplines");

            migrationBuilder.DropTable(
                name: "Courses");

            migrationBuilder.DropTable(
                name: "OrgSettings");

            migrationBuilder.DropTable(
                name: "StudentInvoices");

            migrationBuilder.DropTable(
                name: "StudentPayments");
        }
    }
}
