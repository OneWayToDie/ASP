using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademyAgain.Migrations
{
    /// <summary>
    /// Перенос уже состоявшихся выплат в банковскую историю.
    ///
    /// До появления BankPayments факт выплаты лежал в Salary.received/paid_at.
    /// Оттуда он и будет перенесён один раз, чтобы месяц остался закрытым по
    /// факту: иначе после перехода новый расчёт увидел бы неоплаченный месяц,
    /// и бухгалтер провёл бы выплату повторно.
    ///
    /// Перенос идемпотентен: у BankPayments есть уникальный индекс
    /// (period, party_id) по живым строкам, поэтому повторное применение не
    /// создаст дублей. Строки с нулевой суммой пропускаются — деньги по ним
    /// не переводились, и плательщик (нанят после конца месяца) остаётся
    /// невыплаченным, чтобы попасть в нормальный расчёт следующего месяца.
    ///
    /// Переносятся все строки Salary с received = 1 за любой период, а не
    /// только текущий месяц: история выплат накапливалась с момента внедрения
    /// расчёта зарплаты.
    ///
    /// Миграция написана вручную, поэтому атрибут [Migration] с идентификатором
    /// проставлен здесь: без него EF не найдёт файл в списке применённых.
    /// Идентификатор отличается от соседней, чтобы порядок применения был
    /// однозначным.
    /// </summary>
    [DbContext(typeof(AcademyAgainContext))]
    [Migration("20260930204700_PayrollBankHistoryBackfill")]
    public partial class PayrollBankHistoryBackfill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // paid_by берётся из аудита: автор события payroll.paid по периоду.
            // При нескольких выплатах за месяц берётся последняя по времени.
            migrationBuilder.Sql(@"
INSERT INTO [BankPayments]
    ([period], [party_id], [amount], [paid_at], [paid_by], [note], [is_deleted])
SELECT
    s.[period],
    s.[party_id],
    SUM(s.[accrued]),
    MIN(s.[paid_at]),
    (SELECT TOP 1 a.[user_id]
       FROM [AuditLogs] a
      WHERE a.[entity] = N'Salary'
        AND a.[entity_id] = CONVERT(NVARCHAR(7), s.[period], 126)
        AND a.[action] = N'payroll.paid'
      ORDER BY a.[created_at] DESC),
    N'Перенос из прежнего хранения: отметка о выплате лежала в Salary.received/paid_at',
    0
FROM [Salary] s
WHERE s.[is_deleted] = 0
  AND s.[received] = 1
  AND s.[paid_at] IS NOT NULL
GROUP BY s.[period], s.[party_id]
HAVING SUM(s.[accrued]) <> 0
  AND NOT EXISTS (
        SELECT 1 FROM [BankPayments] b
         WHERE b.[period] = s.[period]
           AND b.[party_id] = s.[party_id]
           AND b.[is_deleted] = 0)
ORDER BY s.[period], s.[party_id];
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Откат не восстанавливает флаги: они и не менялись. Удаляем
            // только перенесённые записи, оставляя любые реальные выплаты,
            // сделанные после применения миграции.
            migrationBuilder.Sql(@"
DELETE FROM [BankPayments]
WHERE [note] = N'Перенос из прежнего хранения: отметка о выплате лежала в Salary.received/paid_at';
");
        }
    }
}
