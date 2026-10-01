using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class PayrollBankAndCorrections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "hours",
                table: "Salary",
                type: "DECIMAL(9,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "DECIMAL(5,2)",
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "BankPayments",
                columns: table => new
                {
                    payment_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    period = table.Column<DateTime>(type: "DATE", nullable: false),
                    party_id = table.Column<int>(type: "INT", nullable: false),
                    amount = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    paid_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    paid_by = table.Column<int>(type: "INT", nullable: true),
                    note = table.Column<string>(type: "NVARCHAR(300)", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankPayments", x => x.payment_id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollCorrections",
                columns: table => new
                {
                    correction_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    period = table.Column<DateTime>(type: "DATE", nullable: false),
                    party_id = table.Column<int>(type: "INT", nullable: false),
                    kind = table.Column<byte>(type: "TINYINT", nullable: false),
                    payment_id = table.Column<long>(type: "BIGINT", nullable: true),
                    old_accrued = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    new_accrued = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    delta = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    reason = table.Column<string>(type: "NVARCHAR(300)", nullable: true),
                    created_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    created_by = table.Column<int>(type: "INT", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollCorrections", x => x.correction_id);
                });

            migrationBuilder.CreateTable(
                name: "PayrollDebts",
                columns: table => new
                {
                    debt_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    party_id = table.Column<int>(type: "INT", nullable: false),
                    period = table.Column<DateTime>(type: "DATE", nullable: false),
                    amount = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    settled_amount = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: false),
                    created_at = table.Column<DateTime>(type: "DATETIME", nullable: false),
                    created_by = table.Column<int>(type: "INT", nullable: true),
                    note = table.Column<string>(type: "NVARCHAR(300)", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollDebts", x => x.debt_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BankPayments_paid_at",
                table: "BankPayments",
                column: "paid_at");

            migrationBuilder.CreateIndex(
                name: "IX_BankPayments_period_party_id",
                table: "BankPayments",
                columns: new[] { "period", "party_id" },
                unique: true,
                filter: "[is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollCorrections_created_at",
                table: "PayrollCorrections",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollCorrections_period_party_id",
                table: "PayrollCorrections",
                columns: new[] { "period", "party_id" });

            migrationBuilder.CreateIndex(
                name: "IX_PayrollDebts_party_id",
                table: "PayrollDebts",
                column: "party_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BankPayments");

            migrationBuilder.DropTable(
                name: "PayrollCorrections");

            migrationBuilder.DropTable(
                name: "PayrollDebts");

            migrationBuilder.AlterColumn<decimal>(
                name: "hours",
                table: "Salary",
                type: "DECIMAL(5,2)",
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "DECIMAL(9,2)",
                oldNullable: true);
        }
    }
}
