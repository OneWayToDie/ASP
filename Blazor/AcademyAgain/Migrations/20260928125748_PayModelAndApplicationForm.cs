using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <inheritdoc />
    public partial class PayModelAndApplicationForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "about",
                table: "VacancyApplications",
                type: "NVARCHAR(1000)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "email",
                table: "VacancyApplications",
                type: "NVARCHAR(100)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "passport_date",
                table: "VacancyApplications",
                type: "DATE",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "passport_issued_by",
                table: "VacancyApplications",
                type: "NVARCHAR(200)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "passport_number",
                table: "VacancyApplications",
                type: "NVARCHAR(20)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "passport_series",
                table: "VacancyApplications",
                type: "NVARCHAR(10)",
                nullable: true);

            // 1 = оклад. Ноль здесь означал бы «ничего не начислять», а такой
            // значения в CK_VacancyApplications_PayModel нет: добавление
            // колонки с дефолтом 0 упало бы на констрейнте.
            migrationBuilder.AddColumn<byte>(
                name: "pay_model",
                table: "VacancyApplications",
                type: "TINYINT",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddColumn<bool>(
                name: "personal_data_consent",
                table: "VacancyApplications",
                type: "BIT",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "portfolio_url",
                table: "VacancyApplications",
                type: "NVARCHAR(300)",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "schedule_kind",
                table: "VacancyApplications",
                type: "TINYINT",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<string>(
                name: "schedule_note",
                table: "VacancyApplications",
                type: "NVARCHAR(200)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "teaching_experience",
                table: "VacancyApplications",
                type: "NVARCHAR(1000)",
                nullable: true);

            // 1 = оклад. Ноль означал бы «ничего не начислять», а такого
            // значения в CK_PayrollParty_PayModel нет: добавление колонки
            // с дефолтом 0 упало бы на самом констрейнте.
            migrationBuilder.AddColumn<byte>(
                name: "pay_model",
                table: "PayrollParty",
                type: "TINYINT",
                nullable: false,
                defaultValue: (byte)1);

            migrationBuilder.AddCheckConstraint(
                name: "CK_VacancyApplications_PayModel",
                table: "VacancyApplications",
                sql: "[pay_model] BETWEEN 1 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_VacancyApplications_ScheduleKind",
                table: "VacancyApplications",
                sql: "[schedule_kind] BETWEEN 0 AND 3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_PayrollParty_PayModel",
                table: "PayrollParty",
                sql: "[pay_model] BETWEEN 1 AND 3");

            // Заявки, поданные до появления формы паспорта, согласия не содержат.
            // Не выдумываем его: дефолт 1 выглядел бы так, будто человек
            // соглашался на обработку персональных данных, которых в заявке нет.
            migrationBuilder.Sql(@"
UPDATE [VacancyApplications]
SET [personal_data_consent] = 0
WHERE [personal_data_consent] = 1;
");

            // Учебные ставки и даты приёма, зафиксированные в плане (часть 4В.5).
            // Без них «Начислить» даёт нули по часам: hourly_rate не заполнен
            // НИ У КОГО, а строка «Часы» создаётся только при hourly_rate > 0.
            //
            // Даты приёма преподавателей 1-8 — даты первых проведённых занятий из
            // Schedule вместо пустых Teachers.work_since. Сама сумма от этого
            // не меняется, но мусорные 2003-2022 в базе мешают пересчёту
            // задним числом и сбивают Prorate.
            //
            // Модели: 1 = оклад, 2 = почасовая, 3 = оклад и часы.
            migrationBuilder.Sql(@"
DECLARE @backfill TABLE (
    [party_id] INT NOT NULL,
    [pay_model] TINYINT NOT NULL,
    [rate] DECIMAL(18,2) NULL,
    [hourly_rate] DECIMAL(18,2) NULL,
    [hire_date] DATE NULL,
    [stale_rate] DECIMAL(18,2) NULL
);

-- stale_rate — то, что лежит в строке до применения миграции. Это остатки
-- Teachers.rate, а не зарплаты: 32,00 у всех преподавателей, 50,00 и 18,00
-- у двоих. Условие обновления сверяется именно с ними.
--
-- Первый вариант миграции обновлял только полностью пустые строки, и это
-- было неверно: мусорные 32,00 — это не NULL, поэтому преподаватели 1-10
-- остались со старыми ставками, а модель оплаты для них не проставилась.
INSERT INTO @backfill ([party_id], [pay_model], [rate], [hourly_rate], [hire_date], [stale_rate]) VALUES
    ( 1, 2, NULL,      900.00, '2023-11-23',    32.00),
    ( 2, 2, NULL,     1100.00, '2025-09-29',    32.00),
    ( 3, 2, NULL,     1200.00, '2023-11-25',    32.00),
    ( 4, 2, NULL,     1000.00, '2025-01-20',    32.00),
    ( 5, 3, 40000.00,   800.00, '2025-09-30',    32.00),
    ( 6, 2, NULL,      950.00, '2025-10-01',    32.00),
    ( 7, 2, NULL,     1050.00, '2025-09-29',    32.00),
    ( 8, 2, NULL,     1150.00, '2025-09-30',    32.00),
    ( 9, 1, 65000.00,  NULL,    '2026-04-13',    50.00),
    (10, 1, 60000.00,  NULL,    '2026-04-15',    18.00),
    (11, 1, 50000.00,  NULL,    '2026-09-24',    NULL),
    (12, 1,150000.00,  NULL,    '2023-01-16',    NULL),
    (13, 1, 65000.00,  NULL,    '2026-02-02',    NULL),
    (14, 1, 60000.00,  NULL,    '2026-04-13',    NULL),
    (15, 1, 55000.00,  NULL,    '2026-06-01',    NULL),
    (16, 1, 50000.00,  NULL,    '2026-07-13',    NULL),
    (17, 1, 45000.00,  NULL,    '2026-09-07',    NULL);

-- Плательщик из учебной таблицы не найден: нумерация party_id разошлась с
-- планом. Молча пропустить нельзя — останется неизвестно, чью зарплату
-- мы не заполнили и кому не посчитали часы.
--
-- Пустая таблица — не расхождение: на чистой установке преподавателей ещё
-- нет (PayrollParty заполняется из Teachers и Users, а сидеры идут после
-- миграций), и переносить нечего. Ставки новым плательщикам проставит
-- бухгалтер. Проверка срабатывает только на частично заполненной базе.
IF EXISTS (SELECT 1 FROM [PayrollParty])
AND EXISTS (
    SELECT 1 FROM @backfill b
    WHERE NOT EXISTS (SELECT 1 FROM [PayrollParty] p WHERE p.[party_id] = b.[party_id])
)
BEGIN
    THROW 51010, 'PayrollParty: нет плательщиков из учебной таблицы ставок (party_id 1-17). Нумерация разошлась с планом: проверь ставки и даты приёма вручную перед применением миграции.', 1;
END

-- Строка считается нетронутой, если в ней либо ничего нет, либо ровно то
-- мусорное значение, которое было до миграции. Всё остальное — ставка,
-- которую бухгалтер поставил руками, — не затирается при повторном прогоне.
UPDATE p
SET p.[rate]        = b.[rate],
    p.[hourly_rate] = b.[hourly_rate],
    p.[hire_date]   = b.[hire_date]
FROM [PayrollParty] p
JOIN @backfill b ON b.[party_id] = p.[party_id]
WHERE p.[is_deleted] = 0
  AND p.[hourly_rate] IS NULL
  AND (p.[rate] IS NULL OR p.[rate] = b.[stale_rate]);

-- Модель оплаты проставляется безусловно, отдельным запросом.
-- В предыдущей версии миграции она обновлялась вместе со ставками под тем же
-- условием, и это ломалось: у почасовых плательщиков hourly_rate уже заполнен,
-- поэтому при повторном применении они пропускались и pay_model откатывался
-- к значению по умолчанию 1. Ставки при этом сохранялись, расходилась только
-- модель — то есть почасовая выплата молча превращалась в окладную.
--
-- Обновлять её под тем же guard'ом нельзя и по смыслу: колонка появляется
-- этой миграцией, до неё её не существовало, поэтому ручного значения,
-- которое следовало бы сохранить, у неё быть не может. Даже после отката
-- Down колонка удаляется, и ставить её заново — не затирание данных.
UPDATE p
SET p.[pay_model] = b.[pay_model]
FROM [PayrollParty] p
JOIN @backfill b ON b.[party_id] = p.[party_id]
WHERE p.[is_deleted] = 0;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Откат удаляет проставленные миграцией ставки и даты приёма, и
            // вместе с ними все условия, которые соискатели указали в новой
            // форме: паспорт, согласие, график, опыт. Начисления при этом
            // останутся, посчитанные по этим ставкам. Если нужен откат,
            // сначала сохрани значения из раздела «Ставки плательщиков».

            migrationBuilder.DropCheckConstraint(
                name: "CK_VacancyApplications_PayModel",
                table: "VacancyApplications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_VacancyApplications_ScheduleKind",
                table: "VacancyApplications");

            migrationBuilder.DropCheckConstraint(
                name: "CK_PayrollParty_PayModel",
                table: "PayrollParty");

            migrationBuilder.DropColumn(
                name: "about",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "email",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "passport_date",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "passport_issued_by",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "passport_number",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "passport_series",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "pay_model",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "personal_data_consent",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "portfolio_url",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "schedule_kind",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "schedule_note",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "teaching_experience",
                table: "VacancyApplications");

            migrationBuilder.DropColumn(
                name: "pay_model",
                table: "PayrollParty");
        }
    }
}
