using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class PayrollCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "hire_date",
                table: "Users",
                type: "DATE",
                nullable: true);

            // Тип accrued меняется вместе с пересборкой таблицы ниже: отдельный
            // AlterColumn здесь стоял бы ДО Salary_stage, который объявляет
            // колонку заново, и молча отменял бы сам себя.

            // IDENTITY нельзя добавить через ALTER COLUMN. И явно вставить
            // значения в такой столбец можно только в другую таблицу,
            // поэтому данные переезжают через промежуточную Salary_stage.
            // Имена PK и FK заранее неизвестны — берём их из каталога.
            // FK_Salary_Teachers существовал в схеме до модели EF и не описан
            // в снапшоте, поэтому снимается здесь же.
            migrationBuilder.Sql(@"
DECLARE @sql NVARCHAR(400);

DECLARE @fk NVARCHAR(200) = (
    SELECT [name] FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('Salary') AND [referenced_object_id] = OBJECT_ID('Teachers')
);
IF @fk IS NOT NULL
BEGIN
    SET @sql = N'ALTER TABLE [Salary] DROP CONSTRAINT ' + QUOTENAME(@fk);
    EXEC sp_executesql @sql;
END

DECLARE @pk NVARCHAR(200) = (
    SELECT [name] FROM sys.indexes
    WHERE [object_id] = OBJECT_ID('Salary') AND [is_primary_key] = 1
);
SET @sql = N'ALTER TABLE [Salary] DROP CONSTRAINT ' + QUOTENAME(@pk);
EXEC sp_executesql @sql;

CREATE TABLE [Salary_stage] (
    [payment_id] BIGINT IDENTITY(1,1) NOT NULL,
    [teacher] SMALLINT NOT NULL,
    [accrued] DECIMAL(18,2) NOT NULL,
    [received] BIT NOT NULL
);

SET IDENTITY_INSERT [Salary_stage] ON;
INSERT INTO [Salary_stage] ([payment_id], [teacher], [accrued], [received])
SELECT [payment_id], [teacher], [accrued], [received] FROM [Salary] ORDER BY [payment_id];
SET IDENTITY_INSERT [Salary_stage] OFF;

DROP TABLE [Salary];
EXEC sp_rename 'Salary_stage', 'Salary';

ALTER TABLE [Salary] ADD CONSTRAINT [PK_Salary] PRIMARY KEY CLUSTERED ([payment_id]);
");

            migrationBuilder.AddColumn<decimal>(
                name: "hours",
                table: "Salary",
                type: "DECIMAL(5,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                table: "Salary",
                type: "BIT",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "kind",
                table: "Salary",
                type: "TINYINT",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "note",
                table: "Salary",
                type: "NVARCHAR(300)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "paid_at",
                table: "Salary",
                type: "DATETIME",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "party_id",
                table: "Salary",
                type: "INT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "period",
                table: "Salary",
                type: "DATE",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateTable(
                name: "PayPeriods",
                columns: table => new
                {
                    period = table.Column<DateTime>(type: "DATE", nullable: false),
                    status = table.Column<byte>(type: "TINYINT", nullable: false),
                    approved_at = table.Column<DateTime>(type: "DATETIME", nullable: true),
                    approved_by = table.Column<int>(type: "INT", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayPeriods", x => x.period);
                });

            migrationBuilder.CreateTable(
                name: "PayrollParty",
                columns: table => new
                {
                    party_id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    teacher_id = table.Column<short>(type: "SMALLINT", nullable: true),
                    user_id = table.Column<int>(type: "INT", nullable: true),
                    role_id = table.Column<byte>(type: "TINYINT", nullable: false),
                    hire_date = table.Column<DateTime>(type: "DATE", nullable: true),
                    rate = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: true),
                    hourly_rate = table.Column<decimal>(type: "DECIMAL(18,2)", nullable: true),
                    is_deleted = table.Column<bool>(type: "BIT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollParty", x => x.party_id);
                    table.CheckConstraint("CK_PayrollParty_ExactlyOneSubject", "((CASE WHEN [teacher_id] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [user_id] IS NULL THEN 0 ELSE 1 END)) = 1");
                });

            // 1. Плательщик для каждого действующего преподавателя. Ставка и дата
            //    приёма переезжают из Teachers до удаления колонки rate.
            migrationBuilder.Sql(@"
INSERT INTO [PayrollParty] ([teacher_id], [user_id], [role_id], [hire_date], [rate], [hourly_rate], [is_deleted])
SELECT t.[teacher_id], NULL, 2, t.[work_since], t.[rate], NULL, 0
FROM [Teachers] t
WHERE t.[is_deleted] = 0
  AND NOT EXISTS (SELECT 1 FROM [PayrollParty] p WHERE p.[teacher_id] = t.[teacher_id]);

-- 2. Плательщик для сотрудника с аккаунтом, который ещё не преподаватель.
INSERT INTO [PayrollParty] ([teacher_id], [user_id], [role_id], [hire_date], [rate], [hourly_rate], [is_deleted])
SELECT NULL, u.[user_id], u.[role_id], u.[hire_date], NULL, NULL, 0
FROM [Users] u
WHERE u.[status] = 1
  AND u.[role_id] IN (1, 4, 7, 8, 9, 10, 11)
  AND NOT EXISTS (SELECT 1 FROM [PayrollParty] p WHERE p.[user_id] = u.[user_id]);
");

            // 3. Перенос 27 существующих начислений. Месяц и вид у них неизвестны,
            //    поэтому period = 1900-01-01 и kind = 0. Несколько записей на
            //    одного преподавателя не нарушают уникальный индекс, который
            //    построен с фильтром kind <> 0.
            migrationBuilder.Sql(@"
UPDATE s
SET s.[party_id] = p.[party_id],
    s.[period] = '1900-01-01',
    s.[kind] = 0
FROM [Salary] s
JOIN [Teachers] t ON t.[teacher_id] = s.[teacher]
JOIN [PayrollParty] p ON p.[teacher_id] = t.[teacher_id]
WHERE s.[party_id] IS NULL;
");

            // 4. Начисление, которому не сопоставлен плательщик, — это битая
            //    строка: преподаватель удалён либо teacher был пуст. Молча
            //    подставлять первого плательщика нельзя, начисление уйдёт
            //    случайному человеку. Останавливаем миграцию.
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM [Salary] WHERE [party_id] IS NULL)
BEGIN
    THROW 51000, 'Salary: есть начисления без преподавателя, party_id не определён. Сопоставить плательщика автоматически нельзя. Разбери эти строки вручную перед применением миграции.', 1;
END
");

            migrationBuilder.AlterColumn<int>(
                name: "party_id",
                table: "Salary",
                type: "INT",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "INT",
                oldNullable: true);

            // Ссылка на плательщика защищает деньги от висячих записей: без неё
            // Salary.party_id мог бы указать на несуществующего плательщика.
            // Создаётся сырым SQL, потому что навигационных свойств в модели EF
            // в этом проекте нет ни у одной таблицы — так же, как была устроена
            // исходная FK_Salary_Teachers.
            migrationBuilder.Sql(@"
IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('Salary')
      AND [referenced_object_id] = OBJECT_ID('PayrollParty')
)
BEGIN
    ALTER TABLE [Salary] ADD CONSTRAINT [FK_Salary_PayrollParty_PartyId]
        FOREIGN KEY ([party_id]) REFERENCES [PayrollParty] ([party_id]);
END
");

            migrationBuilder.DropColumn(
                name: "teacher",
                table: "Salary");

            migrationBuilder.DropColumn(
                name: "rate",
                table: "Teachers");

            migrationBuilder.CreateIndex(
                name: "IX_Salary_party_id",
                table: "Salary",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "IX_Salary_period_party_id_kind",
                table: "Salary",
                columns: new[] { "period", "party_id", "kind" },
                unique: true,
                filter: "[is_deleted] = 0 AND [kind] <> 0");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollParty_role_id",
                table: "PayrollParty",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollParty_teacher_id",
                table: "PayrollParty",
                column: "teacher_id",
                unique: true,
                filter: "[teacher_id] IS NOT NULL AND [is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollParty_user_id",
                table: "PayrollParty",
                column: "user_id",
                unique: true,
                filter: "[user_id] IS NOT NULL AND [is_deleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Ставка возвращается преподавателю, пока таблица плательщиков жива.
            migrationBuilder.AddColumn<decimal>(
                name: "rate",
                table: "Teachers",
                type: "SMALLMONEY",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE t
SET t.[rate] = p.[rate]
FROM [Teachers] t
JOIN [PayrollParty] p ON p.[teacher_id] = t.[teacher_id]
WHERE p.[rate] IS NOT NULL;
");

            migrationBuilder.DropIndex(
                name: "IX_Salary_party_id",
                table: "Salary");

            migrationBuilder.DropIndex(
                name: "IX_Salary_period_party_id_kind",
                table: "Salary");

            // Откат обязан вернуть ровно исходный набор колонок:
            // payment_id, teacher, accrued, received. Нельзя просто дропнуть
            // новые колонки — party_id и period объявлены NOT NULL, а period
            // ещё и участвует в уникальном индексе, поэтому таблица
            // пересобирается целиком, как в Up.
            migrationBuilder.Sql(@"
DECLARE @sql NVARCHAR(400);

-- Старая схема умеет хранить начисления только преподавателю: teacher
-- NOT NULL и ссылается на Teachers. Плательщику без преподавателя
-- (бухгалтер, техподдержка) начисление здесь некуда положить. Молча
-- терять такие строки нельзя — останавливаем откат.
IF EXISTS (
    SELECT 1
    FROM [Salary] s
    LEFT JOIN [PayrollParty] p ON p.[party_id] = s.[party_id]
    WHERE p.[teacher_id] IS NULL
)
BEGIN
    THROW 51001, 'Salary: есть начисления плательщикам без преподавателя. Старая схема Salary хранит только начисления преподавателям, откат потеряет эти строки. Удали такие начисления перед откатом.', 1;
END

DECLARE @pk NVARCHAR(200) = (
    SELECT [name] FROM sys.indexes
    WHERE [object_id] = OBJECT_ID('Salary') AND [is_primary_key] = 1
);
SET @sql = N'ALTER TABLE [Salary] DROP CONSTRAINT ' + QUOTENAME(@pk);
EXEC sp_executesql @sql;

-- Сюда попадает и FK на PayrollParty, и возможные прочие внешние ключи.
DECLARE @fk NVARCHAR(200) = (
    SELECT [name] FROM sys.foreign_keys
    WHERE [parent_object_id] = OBJECT_ID('Salary')
);
IF @fk IS NOT NULL
BEGIN
    SET @sql = N'ALTER TABLE [Salary] DROP CONSTRAINT ' + QUOTENAME(@fk);
    EXEC sp_executesql @sql;
END

CREATE TABLE [Salary_stage] (
    [payment_id] BIGINT NOT NULL,
    [teacher] SMALLINT NOT NULL,
    [accrued] SMALLMONEY NOT NULL,
    [received] BIT NOT NULL
);

INSERT INTO [Salary_stage]
SELECT s.[payment_id], p.[teacher_id], s.[accrued], s.[received]
FROM [Salary] s
JOIN [PayrollParty] p ON p.[party_id] = s.[party_id]
ORDER BY s.[payment_id];

DROP TABLE [Salary];
EXEC sp_rename 'Salary_stage', 'Salary';

ALTER TABLE [Salary] ADD CONSTRAINT [PK_Salary] PRIMARY KEY CLUSTERED ([payment_id]);
");

            migrationBuilder.DropColumn(
                name: "hire_date",
                table: "Users");

            migrationBuilder.DropTable(
                name: "PayPeriods");

            migrationBuilder.DropTable(
                name: "PayrollParty");

            migrationBuilder.AddForeignKey(
                name: "FK_Salary_Teachers",
                table: "Salary",
                column: "teacher",
                principalTable: "Teachers",
                principalColumn: "teacher_id");
        }
    }
}
