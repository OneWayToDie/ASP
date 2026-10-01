using System.Data;
using System.Globalization;
using System.Text;
using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Строка расчётного листа по одному плательщику.</summary>
	public sealed record PayrollPartyRow(
		int PartyId,
		string Name,
		int RoleId,
		string RoleName,
		decimal? Rate,
		decimal? HourlyRate,
		DateTime? HireDate,
		int WorkedDays,
		int TotalDays,
		decimal? Hours,
		int PayModel,
		decimal BaseAccrued,
		decimal HoursAccrued,
		decimal ManualAccrued,
		decimal CorrectionAccrued,
		decimal Total,
		decimal Paid,
		bool IsPaid,
		bool IsTeacher,
		IReadOnlyList<string> Warnings);

	/// <summary>Ручное начисление, добавленное бухгалтером.</summary>
	public sealed record PayrollManualRow(
		long PaymentId,
		int PartyId,
		string Name,
		int Kind,
		decimal Accrued,
		string? Note,
		bool Received,
		DateTime? PaidAt);

	/// <summary>
	/// Записи, перенесённые из старой таблицы Salary: у них нет ни месяца,
	/// ни вида начисления, поэтому в расчётный лист они не попадают.
	/// </summary>
	public sealed record PayrollLegacySummary(
		int Rows,
		decimal Total,
		IReadOnlyList<(long PaymentId, int PartyId, string Name, decimal Accrued)> Items);

	/// <summary>Расчётный лист за месяц целиком.</summary>
	public sealed record PayrollSheet(
		DateTime Period,
		string PeriodLabel,
		int Status,
		bool IsApproved,
		DateTime? ApprovedAt,
		int? ApprovedBy,
		string? ApprovedByName,
		IReadOnlyList<PayrollPartyRow> Rows,
		IReadOnlyList<PayrollManualRow> ManualRows,
		PayrollLegacySummary Legacy,
		decimal TotalAccrued,
		decimal TotalPaid,
		decimal TotalOutstanding,
		decimal TotalHours,
		int WarningsCount);

		/// <summary>Результат операции: сообщение для пользователя и признак успеха.</summary>
	public sealed record PayrollResult(bool Ok, string Message)
	{
		public static PayrollResult Success(string message) => new(true, message);

		public static PayrollResult Fail(string message) => new(false, message);
	}

	/// <summary>Результат разбора денежной суммы: значение либо причина отказа.</summary>
	public readonly record struct AmountParseResult(bool Ok, decimal? Value, string? Error)
	{
		public static AmountParseResult Empty => new(true, null, null);

		public static AmountParseResult Parsed(decimal value) => new(true, value, null);

		public static AmountParseResult Invalid(string error) => new(false, null, error);
	}

	/// <summary>Результат разбора расчётного месяца: месяц либо причина отказа.</summary>
	public readonly record struct PeriodParseResult(bool Ok, DateTime? Period, string? Error)
	{
		public static PeriodParseResult Parsed(DateTime period) => new(true, PayPeriod.MonthStart(period), null);

		public static PeriodParseResult Invalid(string error) => new(false, null, error);
	}

	/// <summary>Строка банковской сверки: расчёт против фактических выплат.</summary>
	public sealed record PayrollBankRow(
		int PartyId,
		string Name,
		string RoleName,
		decimal Accrued,
		decimal Paid,
		decimal Withheld,
		decimal Outstanding,
		decimal Debt,
		decimal DueNow,
		bool IsPaid,
		DateTime? PaidAt,
		int? PaidBy);

	/// <summary>Должник с остатком долга и расшифровкой.</summary>
	public sealed record PayrollDebtRow(
		long DebtId,
		int PartyId,
		string Name,
		DateTime Period,
		decimal Amount,
		decimal Settled,
		decimal Remaining,
		string? Note,
		DateTime CreatedAt);

	/// <summary>Запись об истории ручных правок.</summary>
	public sealed record PayrollCorrectionRow(
		long CorrectionId,
		int PartyId,
		string Name,
		DateTime Period,
		decimal OldAccrued,
		decimal NewAccrued,
		decimal Delta,
		string? Reason,
		DateTime CreatedAt,
		int? CreatedBy);

	/// <summary>
	/// Расчёт зарплаты. Оклад пропорционален hire_date, часы берутся из
	/// Schedule: сумма duration_min проведённых занятий, делённая на 60.
	/// Автоматические виды начисления (оклад и часы) считает сервис и всегда
	/// перезаписывает, поэтому «пересчитать» идемпотентно. Ручные виды
	/// сервис не трогает.
	/// </summary>
	public class PayrollService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit,
		CurrentUser currentUser)
	{
		/// <summary>
		/// Виды, которые вводит бухгалтер вручную как отдельные строки.
		/// Корректировка сюда не входит намеренно: её создаёт только
		/// ApplyManualEditAsync, где вместе со строкой пишется запись в историю
		/// и пересчитывается долг. Через AddManualAsync она прошла бы молча —
		/// сумма изменилась бы, а следствия в истории и сверке не появились бы.
		/// </summary>
		public static readonly int[] ManualKinds = PayrollKinds.All
			.Where(k => k != PayrollKinds.Legacy
				&& k != PayrollKinds.Correction
				&& !PayrollKinds.IsAutomatic(k))
			.ToArray();

		/// <summary>
		/// Кто имеет право двигать деньги. Политика Payroll на странице включает
		/// ещё модератора и работодателя, но выплата и правка сумм — это
		/// операции над деньгами, поэтому проверка повторяется в сервисе: на
		/// странице её легко обойти прямым вызовом, а страница не единственная
		/// точка входа.
		/// </summary>
		private static readonly string[] MoneyRoles = { "admin", "accountant" };

		/// <summary>
		/// Кто имеет право наполнять расчёт: начислять, утверждать период,
		/// менять ставки и ручные строки. Денег здесь ещё нет, но суммы всё
		/// равно чужие: работодатель получает ведомость целиком, чтобы знать,
		/// сколько он должен своим сотрудникам, и наполнять её он не должен.
		/// Набор тот же, что и у денег, чтобы список прав не расползался.
		/// </summary>
		private static readonly string[] ManageRoles = { "admin", "accountant" };

		/// <summary>Месяц по умолчанию — предыдущий: расчёт делают после его окончания.</summary>
		public static DateTime DefaultPeriod => PayPeriod.MonthStart(DateTime.Today).AddMonths(-1);

		/// <summary>Имя параметра запроса, которым месяц передаётся в ссылке.</summary>
		public const string PeriodQueryKey = "period";

		/// <summary>
		/// Cookie с последним месяцем, который бухгалтер выбрал пикером.
		///
		/// Именно cookie, а не localStorage: страницы с пререндером, и на
		/// пререндере доступна только cookie - localStorage и JS ещё не
		/// существуют, значит выбор из них показал бы сначала чужой месяц и
		/// только потом переключился бы. Cookie вдобавок общая для всех вкладок
		/// и окон браузера, что и требовалось. Длина жизни та же, что у темы.
		/// </summary>
		public const string PeriodCookieName = "academy_payroll_period";

		/// <summary>
		/// Проверка права на операции с деньгами. Возвращает текст отказа или
		/// null, если роль подходит.
		/// </summary>
		private Task<string?> CheckMoneyRoleAsync()
			=> CheckRoleAsync(MoneyRoles, "Оплачивать зарплату и править суммы может только администратор или бухгалтер.");

		/// <summary>
		/// Проверка права наполнять расчёт: начисления, утверждение, ставки,
		/// ручные строки.
		/// </summary>
		private Task<string?> CheckManageRoleAsync()
			=> CheckRoleAsync(ManageRoles, "Начислять, утверждать и править расчёт может только администратор или бухгалтер.");

		/// <summary>
		/// Проверка роли по списку допустимых имён. Роль берётся из БД, а не из
		/// claim: у клиента их нет. Возвращает текст отказа или null, если роль
		/// подходит.
		/// </summary>
		private async Task<string?> CheckRoleAsync(string[] allowed, string message)
		{
			var id = await currentUser.GetIdAsync();
			if (id is null)
			{
				return "Пользователь не найден. Войдите в систему.";
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var role = await db.Users.AsNoTracking()
				.Where(u => u.user_id == id.Value)
				.Select(u => u.role_id)
				.FirstOrDefaultAsync();

			var roleName = await db.Roles.AsNoTracking()
				.Where(r => r.role_id == role)
				.Select(r => r.role_name)
				.FirstOrDefaultAsync();

			return allowed.Contains(roleName ?? string.Empty)
				? null
				: message;
		}

		/// <summary>
		/// Может ли текущий пользователь платить и править суммы. Экранам нужно
		/// знать это до нажатия кнопки, чтобы не показывать действие, которое
		/// сервис всё равно отклонит. Проверка в сервисе остаётся обязательной:
		/// этот метод — про интерфейс, а не про безопасность.
		/// </summary>
		public async Task<bool> CanOperateMoneyAsync()
			=> await CheckMoneyRoleAsync() is null;

		/// <summary>
		/// То же для расчёта: можно ли начислять, утверждать и править ставки.
		/// Экран расчётного листа скрывает непроходимые действия этим флагом.
		/// </summary>
		public async Task<bool> CanManageAsync()
			=> await CheckManageRoleAsync() is null;

		/// <summary>Расчётный лист. Только чтение, ничего не меняет.</summary>
		public async Task<PayrollSheet> GetSheetAsync(DateTime period)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();

			var parties = await db.PayrollParties
				.AsNoTracking()
				.Select(p => new PartyInfo(
					p.party_id, p.teacher_id, p.role_id, p.hire_date, p.rate, p.hourly_rate, p.pay_model))
				.ToListAsync();

			var names = await PayrollLookup.NamesAsync(db, parties.Select(p => p.PartyId));
			var roleNames = await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.role_id, r => r.role_name);
			// Часы нужны всем преподавателям независимо от модели: расчётный лист
			// показывает их как справочные данные, даже когда почасовая часть выплаты
			// не применяется. Само начисление по часам модель проверяет отдельно.
			var teacherHours = await LoadTeacherHoursAsync(
				db, parties.Where(p => p.TeacherId is not null).Select(p => p.TeacherId!.Value).ToList(), period);

			var payPeriod = await db.PayPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.period == period);

			var payments = await db.Salary
				.AsNoTracking()
				.Where(s => s.period == period)
				.Select(s => new { s.payment_id, s.party_id, s.kind, s.accrued, s.received, s.paid_at, s.note })
				.ToListAsync();

			// Выплаченная сумма берётся из банка, а не из флага у начислений:
			// пересчёт зарплаты не должен уметь «отменить» уже отправленные деньги.
			// Флаг received остаётся для совместимости со старыми записями.
			var bankPaid = await db.BankPayments
				.AsNoTracking()
				.Where(b => b.period == period)
				.GroupBy(b => b.party_id)
				.Select(g => new PaidTotal(
					g.Key,
					g.Sum(x => x.amount),
					g.Sum(x => x.withheld)))
				.ToDictionaryAsync(x => x.PartyId, x => x);

			var rows = new List<PayrollPartyRow>(parties.Count);
			foreach (var p in parties)
			{
				var own = payments.Where(x => x.party_id == p.PartyId).ToList();
				var isTeacher = p.TeacherId is not null;
				var model = PayrollPayModels.Normalize(p.PayModel);
				var wantsSalary = PayrollPayModels.HasSalary(model);
				var wantsHours = PayrollPayModels.HasHours(model);

				var warnings = new List<string>();
				if (!PayrollPayModels.IsValid(p.PayModel))
				{
					warnings.Add($"модель оплаты {p.PayModel} не распознана, считаем как оклад");
				}

				decimal? hours = null;
				if (isTeacher)
				{
					hours = teacherHours.TryGetValue(p.TeacherId!.Value, out var th) ? th : null;
				}

				// Замечания задаются только по той части выплаты, которая реально
				// применяется при выбранной модели. Раньше проверки не смотрели
				// на модель, и почасовому плательщику с пустым окладом приходило
				// «не задана ставка» — на то, что его не касалось.
				if (wantsSalary && (p.Rate is null or 0m))
				{
					warnings.Add("не задан оклад");
				}
				if (wantsHours && (p.HourlyRate is null or 0m))
				{
					warnings.Add("не задана почасовая ставка");
				}
				if (p.HireDate is null)
				{
					warnings.Add("не указана дата приёма");
				}
				if (wantsHours && (hours is null or 0m))
				{
					warnings.Add("нет проведённых занятий");
				}

				// Почасовая часть возможна только у преподавателя: у остальных нет
				// teacher_id, а значит нет и занятий, из которых считаются часы.
				if (wantsHours && !isTeacher)
				{
					warnings.Add("почасовая модель без преподавателя, часы не считаются");
				}

				var paidAmount = bankPaid.TryGetValue(p.PartyId, out var paidFromBank)
					? paidFromBank.Amount + paidFromBank.Withheld
					: 0m;

				var baseAccrued = own.Where(x => x.kind == PayrollKinds.Base).Sum(x => x.accrued);
				var hoursAccrued = own.Where(x => x.kind == PayrollKinds.Hours).Sum(x => x.accrued);
				var manualAccrued = own.Where(x => ManualKinds.Contains(x.kind)).Sum(x => x.accrued);
				// Правка бухгалтера входит в итог. Раньше она попадала только
				// в сумму банка, а лист её не видел: на листе была одна цифра,
				// выплачивали другую. Итог — это то, что начислено по плательщику
				// за месяц, независимо от того, какой строкой это посчитано.
				var correctionAccrued = own
					.Where(x => x.kind == PayrollKinds.Correction)
					.Sum(x => x.accrued);
				var rowTotal = baseAccrued + hoursAccrued + manualAccrued + correctionAccrued;
				var (worked, total) = WorkedDays(p.HireDate, period);

				rows.Add(new PayrollPartyRow(
					p.PartyId,
					names.TryGetValue(p.PartyId, out var n) ? n : $"№{p.PartyId}",
					p.RoleId,
					roleNames.TryGetValue(p.RoleId, out var rn) ? rn : $"роль {p.RoleId}",
					p.Rate,
					p.HourlyRate,
					p.HireDate,
					worked,
					total,
					hours,
					model,
					baseAccrued,
					hoursAccrued,
					manualAccrued,
					correctionAccrued,
					rowTotal,
					paidAmount,
					paidAmount > 0m,
					isTeacher,
					warnings));
			}

			var manualRows = payments
				.Where(x => ManualKinds.Contains(x.kind))
				.OrderBy(x => x.party_id)
				.ThenBy(x => x.kind)
				.Select(x => new PayrollManualRow(
					x.payment_id,
					x.party_id,
					names.TryGetValue(x.party_id, out var mn) ? mn : $"№{x.party_id}",
					x.kind,
					x.accrued,
					x.note,
					x.received,
					x.paid_at))
				.ToList();

			var legacyPayments = await db.Salary
				.AsNoTracking()
				.Where(s => s.kind == PayrollKinds.Legacy)
				.Select(s => new { s.payment_id, s.party_id, s.accrued })
				.ToListAsync();
			var legacy = new PayrollLegacySummary(
				legacyPayments.Count,
				legacyPayments.Sum(x => x.accrued),
				legacyPayments
					.Select(x => (
						x.payment_id,
						x.party_id,
						names.TryGetValue(x.party_id, out var ln) ? ln : $"№{x.party_id}",
						x.accrued))
					.ToList());

			string? approvedByName = null;
			if (payPeriod?.approved_by is int ab)
			{
				approvedByName = await db.Users.AsNoTracking()
					.Where(u => u.user_id == ab)
					.Select(u => u.username)
					.FirstOrDefaultAsync();
			}

			return new PayrollSheet(
				period,
				PayPeriod.Label(period),
				payPeriod?.status ?? PayPeriod.StatusDraft,
				payPeriod?.status == PayPeriod.StatusApproved,
				payPeriod?.approved_at,
				payPeriod?.approved_by,
				approvedByName,
				rows,
				manualRows,
				legacy,
				rows.Sum(r => r.Total),
				rows.Sum(r => r.Paid),
				rows.Sum(r => r.Total - r.Paid),
				rows.Where(r => r.Hours is not null).Sum(r => r.Hours!.Value),
				rows.Sum(r => r.Warnings.Count));
		}

		/// <summary>
		/// Начисляет оклад и часы. Проверяет право наполнять расчёт, поэтому
		/// роль читается дважды: на экране и здесь.
		/// </summary>
		public async Task<PayrollResult> AccrueAsync(DateTime period, int? onlyPartyId = null)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			return await AccrueCoreAsync(period, onlyPartyId);
		}

		/// <summary>
		/// Сам начёт без проверки прав. Автоматические строки перезаписываются,
		/// поэтому повторный вызов не создаёт дублей. Без ставки плательщик
		/// пропускается: в таблице это видно как замечание, а нулевое
		/// начисление молча выглядело бы как «зарплата 0».
		///
		/// Вызывается из AccrueAsync и из DismissalService: увольнение
		/// проверяет права само по политике Recruiting, куда входит и
		/// работодатель, и обязано закрыть остаток даже по неутверждённому
		/// месяцу. Поэтому требовать тут права бухгалтера нельзя —
		/// увольнение просто перестало бы работать.
		/// </summary>
		internal async Task<PayrollResult> AccrueCoreAsync(DateTime period, int? onlyPartyId = null)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is not null && payPeriod.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период утверждён. Сначала переоткрой его.");
			}

			// Деньги, ушедшие в банк, автоматический пересчёт отменить не может,
			// поэтому по выплаченному периоду он отказывает целиком, а не
			// молча меняет сумму под уже сделанным переводом. Нужна правка суммы
			// вручную — она пишет историю и не трогает факт выплаты.
			var paidParties = await db.BankPayments
				.Where(b => b.period == period)
				.Select(b => b.party_id)
				.Distinct()
				.ToListAsync();
			if (paidParties.Count > 0)
			{
				var touched = onlyPartyId is int id && paidParties.Contains(id);
				if (!touched)
				{
					return PayrollResult.Fail(
						"По периоду уже была выплата: пересчёт не отменит перевод. "
						+ "Поправь сумму вручную во вкладке «Сверка» банка.");
				}
			}

			var parties = await db.PayrollParties
				.Where(p => !p.is_deleted)
				.Where(p => onlyPartyId == null || p.party_id == onlyPartyId)
				.Select(p => new PartyInfo(
					p.party_id, p.teacher_id, p.role_id, p.hire_date, p.rate, p.hourly_rate, p.pay_model))
				.ToListAsync();
			if (parties.Count == 0)
			{
				return PayrollResult.Fail("Нет плательщиков для начисления.");
			}

			var teacherHours = await LoadTeacherHoursAsync(
				db, parties.Where(p => p.TeacherId is not null).Select(p => p.TeacherId!.Value).ToList(), period);

			var automaticRows = await db.Salary
				.Where(s => s.period == period)
				.Where(s => s.kind == PayrollKinds.Base || s.kind == PayrollKinds.Hours)
				.ToListAsync();
			var index = automaticRows
				.GroupBy(s => (s.party_id, s.kind))
				.ToDictionary(g => g.Key, g => g.First());

			var created = 0;
			var updated = 0;
			var skipped = 0;
			var removed = 0;

			foreach (var p in parties)
			{
				var model = PayrollPayModels.Normalize(p.PayModel);
				var wantsSalary = PayrollPayModels.HasSalary(model);
				var wantsHours = PayrollPayModels.HasHours(model);
				decimal? hours = p.TeacherId is int tid && teacherHours.TryGetValue(tid, out var th) ? th : null;

				// Оклад. Строка создаётся только если оклад входит в модель.
				// Prorate вернёт 0 без даты приёма, поэтому такая строка
				// получит нулевое начисление и останется видимой в ведомости
				// вместе с замечанием, а не исчезнет молча.
				if (wantsSalary && p.Rate is > 0m)
				{
					Upsert(db, index, period, p.PartyId, PayrollKinds.Base,
						Prorate(p.Rate.Value, p.HireDate, period), null, ref created, ref updated);
				}
				else
				{
					// Пропуском считаем только реально недостающую ставку у той
					// party, которой оклад положен по модели. Раньше здесь стоял
					// безусловный skipped++, и восемь почасовых преподавателей
					// попадали в счётчик как «без ставки», хотя у них оклада
					// и не должно быть.
					if (wantsSalary)
					{
						skipped++;
					}

					// Модель сменили на почасовую, а оклад в базе остался. Строка
					// протухла и продолжит попадать в выплату, поэтому её нужно снять.
					Retire(index, p.PartyId, PayrollKinds.Base, ref removed);
				}

				// Часы. Преподаватель обязателен: без teacher_id часов не из чего взять.
				if (wantsHours && p.TeacherId is not null && hours is > 0m && p.HourlyRate is > 0m)
				{
					var value = Math.Round(hours.Value * p.HourlyRate.Value, 2, MidpointRounding.AwayFromZero);
					Upsert(db, index, period, p.PartyId, PayrollKinds.Hours, value, hours, ref created, ref updated);
				}
				else
				{
					// Аналогично окладу: почасовой сотрудник без преподавателя —
					// это проблема, а бухгалтер без часов — норма. Считаем
					// пропуском только когда часы положены, но платить нечем.
					if (wantsHours && p.HourlyRate is not > 0m)
					{
						skipped++;
					}

					Retire(index, p.PartyId, PayrollKinds.Hours, ref removed);
				}
			}

			if (payPeriod is null)
			{
				db.PayPeriods.Add(new PayPeriod
				{
					period = period,
					status = PayPeriod.StatusDraft,
					is_deleted = false
				});
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.accrue", "Salary", period.ToString("yyyy-MM"),
				newValue: $"создано {created}, обновлено {updated}, без ставки {skipped}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			var parts = new List<string> { $"создано {created}", $"обновлено {updated}" };
			if (skipped > 0)
			{
				parts.Add($"пропущено без ставки {skipped}");
			}
			if (removed > 0)
			{
				parts.Add($"снято устаревших {removed}");
			}
			return PayrollResult.Success(
				$"{PayPeriod.Label(period)}: {string.Join(", ", parts)}.");
		}

		/// <summary>
		/// Ручное начисление. Штраф вводится положительным числом и
		/// сохраняется со знаком минус, чтобы форма ввода была одинаковой,
		/// а итог считался верно.
		/// </summary>
		public async Task<PayrollResult> AddManualAsync(
			DateTime period, int partyId, int kind, decimal amount, string? note)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			if (!ManualKinds.Contains(kind))
			{
				return PayrollResult.Fail("Этот вид начисления считает сервис, вручную его не добавить.");
			}
			if (amount <= 0m)
			{
				return PayrollResult.Fail("Сумма должна быть больше нуля.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is not null && payPeriod.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период утверждён. Сначала переоткрой его.");
			}

			if (!await db.PayrollParties.AnyAsync(p => p.party_id == partyId))
			{
				return PayrollResult.Fail("Плательщик не найден.");
			}

			if (await db.Salary.AnyAsync(s => s.party_id == partyId && s.period == period && s.kind == kind))
			{
				return PayrollResult.Fail("Такой вид начисления за этот месяц уже есть: один вид на плательщика в месяц.");
			}

			var accrued = kind == PayrollKinds.Penalty ? -amount : amount;
			var entity = new Salary
			{
				party_id = partyId,
				period = period,
				kind = kind,
				accrued = accrued,
				note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
				received = false,
				is_deleted = false
			};
			db.Salary.Add(entity);

			if (payPeriod is null)
			{
				db.PayPeriods.Add(new PayPeriod
				{
					period = period,
					status = PayPeriod.StatusDraft,
					is_deleted = false
				});
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.manual", "Salary", entity.payment_id.ToString(),
				newValue: $"{PayrollKinds.LabelFor(kind)} {accrued:N2}, плательщик {partyId}, {period:yyyy-MM}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Добавлено: {PayrollKinds.LabelFor(period, kind)} — {accrued:N2}.");
		}

		/// <summary>Удаляет ручное начисление. Автоматические удалять нельзя.</summary>
		public async Task<PayrollResult> RemoveManualAsync(DateTime period, long paymentId)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is not null && payPeriod.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период утверждён. Сначала переоткрой его.");
			}

			var entity = await db.Salary.FirstOrDefaultAsync(s => s.payment_id == paymentId && s.period == period);
			if (entity is null)
			{
				return PayrollResult.Fail("Начисление не найдено.");
			}
			if (entity.kind == PayrollKinds.Legacy || PayrollKinds.IsAutomatic(entity.kind))
			{
				return PayrollResult.Fail("Это начисление считает сервис. Убрать его можно пересчётом.");
			}

			var snapshot = $"{PayrollKinds.LabelFor(entity.kind)} {entity.accrued:N2}";
			db.Salary.Remove(entity);
			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.manual.remove", "Salary", paymentId.ToString(), oldValue: snapshot);
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success("Ручное начисление удалено.");
		}

		/// <summary>
		/// Утверждает период. После этого начисления месяца блокируются
		/// до явного переоткрытия.
		/// </summary>
		public async Task<PayrollResult> ApproveAsync(DateTime period, int? approverUserId)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is not null && payPeriod.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период уже утверждён.");
			}

			var count = await db.Salary.CountAsync(s => s.period == period);
			if (count == 0)
			{
				return PayrollResult.Fail("Нельзя утвердить пустой месяц. Сначала начисли.");
			}

			if (payPeriod is null)
			{
				payPeriod = new PayPeriod { period = period, is_deleted = false };
				db.PayPeriods.Add(payPeriod);
			}
			payPeriod.status = PayPeriod.StatusApproved;
			payPeriod.approved_at = DateTime.Now;
			payPeriod.approved_by = approverUserId ?? await audit.ResolveUserIdAsync();

			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.approve", "PayPeriods", period.ToString("yyyy-MM"),
				newValue: $"утверждён, начислений {count}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"{PayPeriod.Label(period)} утверждён.");
		}

		/// <summary>
		/// Переоткрывает период. Начисления и отметки о выплате сохраняются,
		/// сбрасывается только факт утверждения. Прежнее решение остаётся в аудите.
		///
		/// Период с выплатами переоткрыть нельзя: с переоткрытием снова
		/// включается автоматический пересчёт, который затирает начисления, и уже
		/// отправленные деньги остались бы без записи. Для таких случаев есть
		/// ApplyManualEditAsync — он меняет итог, не трогая факт перевода.
		/// </summary>
		public async Task<PayrollResult> ReopenAsync(DateTime period)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is null || payPeriod.status != PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период не утверждён, переоткрывать нечего.");
			}

			var alreadyPaid = await db.BankPayments.AnyAsync(b => b.period == period);
			if (alreadyPaid)
			{
				return PayrollResult.Fail(
					"По периоду уже была выплата: деньги ушли, пересчёт их не отменит. "
					+ "Поправь сумму вручную во вкладке «Сверка» банка.");
			}

			payPeriod.status = PayPeriod.StatusDraft;
			payPeriod.approved_at = null;
			payPeriod.approved_by = null;

			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.reopen", "PayPeriods", period.ToString("yyyy-MM"),
				oldValue: "утверждён");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"{PayPeriod.Label(period)} переоткрыт, начисления можно править.");
		}

		/// <summary>
		/// Банк: сверка расчёта с фактическими выплатами за месяц.
		/// Читает три источника: начисления (Salary), выплаты (BankPayment) и
		/// долги (PayrollDebt). Показывает всё, включая полностью выплаченных:
		/// именно они нужны, чтобы увидеть переплату и не выплатить второй раз.
		/// </summary>
		public async Task<IReadOnlyList<PayrollBankRow>> GetBankRowsAsync(DateTime period)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();

			var parties = await db.PayrollParties
				.AsNoTracking()
				.Select(p => new { p.party_id, p.role_id })
				.ToListAsync();

			var names = await PayrollLookup.NamesAsync(db, parties.Select(p => p.party_id));
			var roleNames = await db.Roles.AsNoTracking()
				.ToDictionaryAsync(r => r.role_id, r => r.role_name);

			var accruals = await db.Salary
				.AsNoTracking()
				.Where(s => s.period == period)
				.GroupBy(s => s.party_id)
				.Select(g => new { PartyId = g.Key, Total = g.Sum(x => x.accrued) })
				.ToListAsync();

			var payments = await db.BankPayments
				.AsNoTracking()
				.Where(b => b.period == period)
				.ToListAsync();

			// Долг берём по всем периодам, а не по текущему: он возник в тот
			// месяц, когда сумму уменьшили, а удерживается из будущих выплат.
			var debts = await db.PayrollDebts
				.AsNoTracking()
				.GroupBy(d => d.party_id)
				.Select(g => new
				{
					PartyId = g.Key,
					Remaining = g.Sum(x => x.amount - x.settled_amount)
				})
				.ToListAsync();

			var accrualByParty = accruals.ToDictionary(a => a.PartyId, a => a.Total);
			var debtByParty = debts.ToDictionary(d => d.PartyId, d => d.Remaining);
			var paymentByParty = payments.ToDictionary(p => p.party_id);

			var partyIds = parties.Select(p => p.party_id)
				.Concat(accrualByParty.Keys)
				.Concat(paymentByParty.Keys)
				.Distinct()
				.OrderBy(id => id);

			var rows = new List<PayrollBankRow>();
			foreach (var partyId in partyIds)
			{
				var accrued = accrualByParty.GetValueOrDefault(partyId);
				var payment = paymentByParty.GetValueOrDefault(partyId);
				var paid = payment?.amount ?? 0m;

				// Удержание засчитывается как закрытие части остатка: эти деньги
				// не ушли в банк этого месяца, но ушли в счёт прошлого долга.
				// Без этого остаток после погашения долга выглядел бы недоплатой.
				var withheld = payment?.withheld ?? 0m;
				var debt = debtByParty.GetValueOrDefault(partyId);

				if (accrued == 0m && paid == 0m && debt == 0m && withheld == 0m)
				{
					continue;
				}

				// Долг уменьшает то, что реально уходит в банк, но не делает
				// строку «невыплаченной»: к выплате остаётся весь остаток, из
				// которого часть уйдёт в счёт долга.
				var outstanding = accrued - paid - withheld;
				var dueNow = Math.Max(0m, outstanding - debt);
				var role = parties.FirstOrDefault(p => p.party_id == partyId);

				rows.Add(new PayrollBankRow(
					partyId,
					names.TryGetValue(partyId, out var n) ? n : $"№{partyId}",
					role is not null && roleNames.TryGetValue(role.role_id, out var rn) ? rn : string.Empty,
					accrued,
					paid,
					withheld,
					outstanding,
					debt,
					dueNow,
					// Выплачен — это ровно «начислено равно выплачено».
					// Отрицательный остаток означает переплату, и называть её
					// выплатой нельзя: банк отдал больше, чем должен был, и
					// бухгалтеру это надо увидеть как расхождение.
(paid > 0m || withheld > 0m) && outstanding == 0m,
				payment?.paid_at,
					payment?.paid_by));
			}

			return rows;
		}

		/// <summary>
		/// Выплата одному плательщику: одна кнопка «Оплатить» на сотрудника.
		///
		/// Кнопка недоступна дважды подряд по одной причине: уникальный индекс
		/// (period, party_id) и проверка остатка. Второй раз платить нечего —
		/// остаток нулевой, и сумма уходит в банк один раз.
		///
		/// Долг удерживается из выплаты, а не из чужой зарплаты: если
		/// накопленный долг больше остатка, в банк уходит ноль, а долг гасится
		/// целиком. Иначе плательщику выплатили бы меньше, чем начислено, и
		/// расчёт перестал бы сходиться.
		/// </summary>
		public async Task<PayrollResult> PayToPartyAsync(DateTime period, int partyId)
		{
			period = PayPeriod.MonthStart(period);

			var denied = await CheckMoneyRoleAsync();
			if (denied is not null)
			{
				return PayrollResult.Fail(denied);
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is null || payPeriod.status != PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Выплата возможна только в утверждённом периоде.");
			}

			var accrued = await db.Salary
				.Where(s => s.period == period && s.party_id == partyId)
				.SumAsync(s => s.accrued);
			if (accrued == 0m)
			{
				return PayrollResult.Fail("У плательщика нет начислений за этот месяц.");
			}

			var existing = await db.BankPayments
				.FirstOrDefaultAsync(b => b.period == period && b.party_id == partyId);
			var alreadyPaid = existing is null
				? 0m
				: existing.amount + existing.withheld;
			var outstanding = accrued - alreadyPaid;
			if (outstanding <= 0m)
			{
				return PayrollResult.Fail(
					alreadyPaid >= accrued
						? "Платёж уже сделан: по расчёту выплачено всё."
						: "Переплата: платить нечего.");
			}

			var debts = await db.PayrollDebts
				.Where(d => d.party_id == partyId)
				.OrderBy(d => d.created_at)
				.ToListAsync();
			var debtRemaining = debts.Sum(d => d.amount - d.settled_amount);
			var withheld = Math.Min(debtRemaining, outstanding);
			var toBank = outstanding - withheld;

			// Долг больше остатка: в банк не уходит ничего, но засчитываем
			// долг целиком — иначе он висел бы вечно.
			if (toBank <= 0m)
			{
				var covered = await SettleDebtAsync(db, debts, outstanding);

				// Долга хватило на весь остаток: в банк не уходит ничего, но
				// период всё равно закрыт выплатой — иначе сверка показывала бы
				// недоплату при нулевом переводе. Заводим платёж с нулевой
				// суммой и полным удержанием.
				db.BankPayments.Add(new BankPayment
				{
					period = period,
					party_id = partyId,
					amount = 0m,
					withheld = covered,
					paid_at = DateTime.Now,
					paid_by = await currentUser.GetIdAsync(),
					note = $"выплата закрыта удержанием в счёт долга {covered:N2}",
					is_deleted = false
				});

				await db.Salary
					.Where(s => s.period == period && s.party_id == partyId)
					.ExecuteUpdateAsync(s => s
						.SetProperty(x => x.received, true)
						.SetProperty(x => x.paid_at, DateTime.Now));

				await db.SaveChangesAsync();
				await audit.LogAsync(db, await currentUser.GetIdAsync(), "payroll.bank.settle",
					"PayrollDebt", partyId.ToString(), period.ToString("yyyy-MM"),
					newValue: $"погашено долга {covered:N2} из остатка {outstanding:N2}, в банк не переведено");
				await db.SaveChangesAsync();
				await tx.CommitAsync();

				return PayrollResult.Success(
					$"Выплата закрыта удержанием из долга: {covered:N2}. В банк не переведено.");
			}

			if (withheld > 0m)
			{
				await SettleDebtAsync(db, debts, withheld);
			}

			var now = DateTime.Now;
			if (existing is null)
			{
				existing = new BankPayment
				{
					period = period,
					party_id = partyId,
					is_deleted = false
				};
				db.BankPayments.Add(existing);
			}

			existing.amount += toBank;
			existing.withheld += withheld;
			existing.paid_at = now;
			existing.paid_by = await currentUser.GetIdAsync();
			existing.note = withheld > 0m
				? $"удержано в счёт долга {withheld:N2}"
				: null;

			// Отметки в Salary остаются для ведомости и обратной совместимости
			// со старыми экранами, но источником истины они больше не являются.
			var now1 = DateTime.Now;
			await db.Salary
				.Where(s => s.period == period && s.party_id == partyId)
				.ExecuteUpdateAsync(s => s
					.SetProperty(x => x.received, true)
					.SetProperty(x => x.paid_at, now1));

			await db.SaveChangesAsync();
			var withheldText = withheld > 0m ? $", удержано в счёт долга {withheld:N2}" : string.Empty;
			await audit.LogAsync(db, await currentUser.GetIdAsync(), "payroll.bank.pay", "BankPayment",
				$"{period:yyyy-MM}/{partyId}", newValue: $"переведено {toBank:N2}{withheldText}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Переведено {toBank:N2}{withheldText}.");
		}

		/// <summary>
		/// Гасит долги по порядку создания на указанную сумму. Возвращает,
		/// сколько фактически погашено: сумма может оказаться меньше запрошенной,
		/// если долг уже был погашен параллельным вызовом.
		/// </summary>
		private static async Task<decimal> SettleDebtAsync(
			AcademyAgainContext db, IReadOnlyList<PayrollDebt> debts, decimal amount)
		{
			var left = amount;
			var covered = 0m;

			foreach (var debt in debts)
			{
				if (left <= 0m)
				{
					break;
				}

				var remaining = debt.amount - debt.settled_amount;
				if (remaining <= 0m)
				{
					continue;
				}

				var take = Math.Min(remaining, left);
				debt.settled_amount += take;
				left -= take;
				covered += take;
			}

			await db.SaveChangesAsync();
			return covered;
		}

		/// <summary>
		/// Ручная правка суммы плательщика. Это единственный способ изменить
		/// итог после выплаты: «Начислить» перезаписывает только автоматические
		/// строки, поэтому факт выплаты он не отменяет, а цифру в ведомости
		/// без ручной правки не изменить.
		///
		/// Разница всегда попадает в PayrollCorrection с автором и причиной.
		/// Если после выплаты сумма уменьшилась, лишнее становится долгом и
		/// удерживается из следующих выплат — уменьшать уже отправленные деньги
		/// нельзя. Если увеличилась — остаётся недоплата, которую можно довыплатить
		/// той же кнопкой «Оплатить».
		/// </summary>
		public async Task<PayrollResult> ApplyManualEditAsync(
			DateTime period, int partyId, decimal newTotal, string? reason)
		{
			var denied = await CheckMoneyRoleAsync();
			if (denied is not null)
			{
				return PayrollResult.Fail(denied);
			}

			return await ApplyPartyTotalAsync(period, partyId, newTotal, reason, approvedOnly: true);
		}

		/// <summary>
		/// Задаёт итог по плательщику в неутверждённом месяце, до выплаты.
		///
		/// Это тот же механизм, что и ApplyManualEditAsync, но в другом
		/// состоянии периода: деньги ещё не уходили, поэтому уменьшение суммы
		/// не превращается в долг, а отказ «править только утверждённое» не
		/// мешает бухгалтеру вписать зарплату до выплаты. После утверждения
		/// путь остаётся прежним — во вкладке «Сверка» банка.
		/// </summary>
		public async Task<PayrollResult> SetPartyTotalAsync(
			DateTime period, int partyId, decimal newTotal, string? reason)
		{
			var denied = await CheckManageRoleAsync();
			if (denied is not null)
			{
				return PayrollResult.Fail(denied);
			}

			return await ApplyPartyTotalAsync(period, partyId, newTotal, reason, approvedOnly: false);
		}

		/// <summary>
		/// Убирает вписанный итог: плательщик возвращается к сумме, которую
		/// посчитал сервис. Сама правка остаётся в истории — убирается только
		/// её действие, иначе в расчёте не осталось бы следов, что сумму
		/// меняли вручную.
		/// </summary>
		public async Task<PayrollResult> ClearPartyTotalAsync(DateTime period, int partyId)
		{
			var denied = await CheckManageRoleAsync();
			if (denied is not null)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod?.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail(
					"Период утверждён: итог меняется после выплаты, во вкладке «Сверка» на странице банка.");
			}
			if (payPeriod is null)
			{
				return PayrollResult.Fail("За этот месяц ещё ничего не начислено.");
			}

			var correctionRow = await db.Salary
				.FirstOrDefaultAsync(s => s.period == period && s.party_id == partyId
					&& s.kind == PayrollKinds.Correction);
			if (correctionRow is null)
			{
				return PayrollResult.Fail("У плательщика нет вписанного итога: убирать нечего.");
			}
			if (await db.BankPayments.AnyAsync(b => b.period == period && b.party_id == partyId))
			{
				return PayrollResult.Fail("По плательщику уже была выплата: убрать итог мимо банка нельзя.");
			}

			var automatic = await db.Salary
				.Where(s => s.period == period && s.party_id == partyId
					&& s.kind != PayrollKinds.Correction)
				.SumAsync(s => s.accrued);
			var oldTotal = automatic + correctionRow.accrued;
			var userId = await currentUser.GetIdAsync();

			correctionRow.is_deleted = true;

			db.PayrollCorrections.Add(new PayrollCorrection
			{
				period = period,
				party_id = partyId,
				kind = PayrollKinds.Correction,
				payment_id = correctionRow.payment_id,
				old_accrued = oldTotal,
				new_accrued = automatic,
				delta = Math.Round(automatic - oldTotal, 2, MidpointRounding.AwayFromZero),
				reason = "вписанный итог убран",
				created_at = DateTime.Now,
				created_by = userId,
				is_deleted = false
			});

			await db.SaveChangesAsync();
			await audit.LogAsync(db, userId, "payroll.correction.clear", "Salary",
				$"{period:yyyy-MM}/{partyId}",
				oldValue: oldTotal.ToString("N2"),
				newValue: $"{automatic:N2}, итог возвращён к расчётному");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success(
				$"Вписанный итог убран: {oldTotal:N2} → {automatic:N2}.");
		}

		/// <summary>
		/// Общая часть правки итога для обоих состояний периода. Разница
		/// между ними — только в требовании утверждения: долг появляется сам,
		/// потому что переплата считается от фактически выданного, а в черновике
		/// выдачи не было и targetDebt равен нулю.
		/// </summary>
		private async Task<PayrollResult> ApplyPartyTotalAsync(
			DateTime period, int partyId, decimal newTotal, string? reason, bool approvedOnly)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			var isApproved = payPeriod?.status == PayPeriod.StatusApproved;
			if (approvedOnly && !isApproved)
			{
				return PayrollResult.Fail("Править суммы можно только в утверждённом периоде.");
			}
			if (!approvedOnly && isApproved)
			{
				return PayrollResult.Fail(
					"Период утверждён: итог меняется после выплаты, во вкладке «Сверка» на странице банка.");
			}
			if (!approvedOnly
				&& await db.BankPayments.AnyAsync(b => b.period == period && b.party_id == partyId))
			{
				return PayrollResult.Fail(
					"По плательщику уже была выплата: пересчёт не отменит перевод, итог правь вручную.");
			}

			if (!await db.PayrollParties.AnyAsync(p => p.party_id == partyId))
			{
				return PayrollResult.Fail("Плательщик не найден.");
			}

			if (!approvedOnly && payPeriod is null)
			{
				payPeriod = new PayPeriod
				{
					period = period,
					status = PayPeriod.StatusDraft,
					is_deleted = false
				};
				db.PayPeriods.Add(payPeriod);
			}

			var userId = await currentUser.GetIdAsync();

			// Итог без строки правки: именно к ней применяется разница.
			var automatic = await db.Salary
				.Where(s => s.period == period && s.party_id == partyId
					&& s.kind != PayrollKinds.Correction)
				.SumAsync(s => s.accrued);
			var current = await db.Salary
				.Where(s => s.period == period && s.party_id == partyId)
				.SumAsync(s => s.accrued);

			if (newTotal == current)
			{
				return PayrollResult.Fail("Сумма не изменилась: правка не нужна.");
			}

			var correctionRow = await db.Salary
				.FirstOrDefaultAsync(s => s.period == period && s.party_id == partyId
					&& s.kind == PayrollKinds.Correction);

			var oldTotal = current;
			var difference = Math.Round(newTotal - automatic, 2, MidpointRounding.AwayFromZero);

			if (correctionRow is null)
			{
				correctionRow = new Salary
				{
					period = period,
					party_id = partyId,
					kind = PayrollKinds.Correction,
					accrued = difference,
					note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
					received = false,
					is_deleted = false
				};
				db.Salary.Add(correctionRow);
			}
			else
			{
				correctionRow.accrued = difference;
				correctionRow.note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
				correctionRow.is_deleted = false;
			}

			// Строку правки сохраняем до записи в историю: ссылка на неё нужна
			// настоящая, а у только что добавленной строки идентификатора ещё нет.
			await db.SaveChangesAsync();

			db.PayrollCorrections.Add(new PayrollCorrection
			{
				period = period,
				party_id = partyId,
				kind = PayrollKinds.Correction,
				payment_id = correctionRow.payment_id,
				old_accrued = oldTotal,
				new_accrued = newTotal,
				delta = Math.Round(newTotal - oldTotal, 2, MidpointRounding.AwayFromZero),
				reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
				created_at = DateTime.Now,
				created_by = userId,
				is_deleted = false
			});

			// Выплата состоялась раньше правки: уменьшение не отменяет факт
			// перевода денег, лишнее становится долгом. Обратная правка — рост
			// суммы — долг, наоборот, погашает, иначе он висел бы вопреки
			// реальному расчёту.
			var paid = await db.BankPayments
				.Where(b => b.period == period && b.party_id == partyId)
				.SumAsync(b => b.amount);
			var targetDebt = Math.Max(0m, paid - newTotal);

			var openDebt = await db.PayrollDebts
				.Where(d => d.party_id == partyId && d.period == period)
				.FirstOrDefaultAsync();
			var currentDebt = openDebt is null ? 0m : openDebt.amount - openDebt.settled_amount;
			var debtNote = "уменьшение суммы после выплаты";

			if (currentDebt != targetDebt)
			{
				if (openDebt is null)
				{
					db.PayrollDebts.Add(new PayrollDebt
					{
						party_id = partyId,
						period = period,
						amount = targetDebt,
						settled_amount = 0m,
						created_at = DateTime.Now,
						created_by = userId,
						note = debtNote,
						is_deleted = false
					});
				}
				else if (targetDebt <= 0m)
				{
					// Долг закрыт правкой целиком: помечаем удалённым, а не
					// обнуляем, чтобы в истории осталась сама переплата.
					openDebt.is_deleted = true;
				}
				else
				{
					openDebt.amount = openDebt.settled_amount + targetDebt;
					openDebt.note = debtNote;
				}
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, userId, "payroll.correction", "Salary",
				$"{period:yyyy-MM}/{partyId}",
				oldValue: oldTotal.ToString("N2"),
				newValue: $"{newTotal:N2}{(targetDebt > 0m ? $", переплата {targetDebt:N2} в долг" : string.Empty)}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			var message = $"Сумма исправлена: {oldTotal:N2} → {newTotal:N2}.";
			if (targetDebt > 0m)
			{
				message += $" Переплата {targetDebt:N2} уйдёт в удержание из следующих выплат.";
			}
			else if (currentDebt > 0m)
			{
				message += $" Прежний долг {currentDebt:N2} снят: сумма снова не меньше выплаты.";
			}
			else if (newTotal > paid && paid > 0m)
			{
				message += $" Недоплата {newTotal - paid:N2}, довыплативается кнопкой «Оплатить».";
			}

			return PayrollResult.Success(message);
		}

		/// <summary>Должники: у кого начислено больше, чем выплачено, с учётом долга.</summary>
		public async Task<IReadOnlyList<PayrollDebtRow>> GetDebtsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();

			var debts = await db.PayrollDebts
				.AsNoTracking()
				.OrderByDescending(d => d.created_at)
				.ToListAsync();

			var names = await PayrollLookup.NamesAsync(db, debts.Select(d => d.party_id));
			return debts
				.Where(d => d.amount - d.settled_amount > 0m)
				.Select(d => new PayrollDebtRow(
					d.debt_id,
					d.party_id,
					names.TryGetValue(d.party_id, out var n) ? n : $"№{d.party_id}",
					d.period,
					d.amount,
					d.settled_amount,
					d.amount - d.settled_amount,
					d.note,
					d.created_at))
				.ToList();
		}

		/// <summary>История ручных правок за месяц.</summary>
		public async Task<IReadOnlyList<PayrollCorrectionRow>> GetCorrectionsAsync(DateTime period)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();

			var corrections = await db.PayrollCorrections
				.AsNoTracking()
				.Where(c => c.period == period)
				.OrderByDescending(c => c.created_at)
				.ToListAsync();

			var names = await PayrollLookup.NamesAsync(db, corrections.Select(c => c.party_id));
			return corrections
				.Select(c => new PayrollCorrectionRow(
					c.correction_id,
					c.party_id,
					names.TryGetValue(c.party_id, out var n) ? n : $"№{c.party_id}",
					c.period,
					c.old_accrued,
					c.new_accrued,
					c.delta,
					c.reason,
					c.created_at,
					c.created_by))
				.ToList();
		}

		/// <summary>
		/// Прежняя отметка о выплате, оставленная для экранов расчёта. Факт
		/// выплаты теперь живёт в BankPayment, поэтому эта операция только
		/// проставляет флаги в ведомости и не является источником истины.
		/// Вызывающих нет, но право проверяется всё равно: иначе через
		/// оставшийся метод можно было бы отметить выплату мимо банка.
		/// </summary>
		public async Task<PayrollResult> MarkPaidAsync(DateTime period, int? partyId)
		{
			if (await CheckMoneyRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is null || payPeriod.status != PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Отметить выплату можно только в утверждённом периоде.");
			}

			var unpaid = await db.Salary
				.Where(s => s.period == period && !s.received)
				.Where(s => partyId == null || s.party_id == partyId)
				.ToListAsync();
			if (unpaid.Count == 0)
			{
				return PayrollResult.Fail("Неоплаченных начислений не найдено.");
			}

			var now = DateTime.Now;
			foreach (var s in unpaid)
			{
				s.received = true;
				s.paid_at = now;
			}

			await db.SaveChangesAsync();
			var scope = partyId is int pid ? $"плательщик {pid}" : "весь месяц";
			await audit.LogAsync(db, await currentUser.GetIdAsync(), "payroll.paid", "Salary", period.ToString("yyyy-MM"),
				newValue: $"{scope}, начислений {unpaid.Count}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Выплата отмечена: {scope}, начислений {unpaid.Count}.");
		}

		/// <summary>
		/// Ставки плательщика. Это справочник, а не данные периода, поэтому
		/// правка доступна и при утверждённом периоде. Уже начисленные суммы
		/// при этом не меняются: они пересчитываются только по «Начислить»,
		/// чтобы изменение ставки не переписывало историю задним числом.
		/// </summary>
		public async Task<PayrollResult> UpdatePartyAsync(
			int partyId, int payModel, decimal? rate, decimal? hourlyRate, DateTime? hireDate)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			if (!PayrollPayModels.IsValid(payModel))
			{
				return PayrollResult.Fail("Модель оплаты не распознана. Допустимо: 1 оклад, 2 почасовая, 3 оклад и часы.");
			}
			if (rate is < 0m)
			{
				return PayrollResult.Fail("Оклад не может быть отрицательным.");
			}
			if (hourlyRate is < 0m)
			{
				return PayrollResult.Fail("Почасовая ставка не может быть отрицательной.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var party = await db.PayrollParties.FirstOrDefaultAsync(p => p.party_id == partyId);
			if (party is null)
			{
				return PayrollResult.Fail("Плательщик не найден.");
			}

			var before = Format(party.pay_model, party.rate, party.hourly_rate, party.hire_date);
			party.pay_model = payModel;
			party.rate = rate;
			party.hourly_rate = hourlyRate;
			party.hire_date = hireDate;

			await db.SaveChangesAsync();
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(),
				"payroll.party.update", "PayrollParty", partyId.ToString(),
				oldValue: before, newValue: Format(payModel, rate, hourlyRate, hireDate));
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Ставки сохранены: {Format(payModel, rate, hourlyRate, hireDate)}.");
		}

		/// <summary>
		/// Массовое сохранение ставок. Одна транзакция на весь список, а не по
		/// строке: при семнадцати плательщиках это разница между «сохранилось
		/// целиком» и «половина таблицы применена, остальное нет».
		/// </summary>
		public async Task<PayrollResult> UpdateAllPartiesAsync(IReadOnlyList<PartyRateDraft> drafts)
		{
			if (await CheckManageRoleAsync() is string denied)
			{
				return PayrollResult.Fail(denied);
			}

			if (drafts.Count == 0)
			{
				return PayrollResult.Fail("Нет изменений для сохранения.");
			}

			foreach (var d in drafts)
			{
				if (!PayrollPayModels.IsValid(d.PayModel))
				{
					return PayrollResult.Fail($"Плательщик {d.PartyId}: модель оплаты не распознана.");
				}
				if (d.Rate is < 0m || d.HourlyRate is < 0m)
				{
					return PayrollResult.Fail($"Плательщик {d.PartyId}: ставка не может быть отрицательной.");
				}
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var changed = 0;
			foreach (var d in drafts)
			{
				var party = await db.PayrollParties.FirstOrDefaultAsync(p => p.party_id == d.PartyId);
				if (party is null)
				{
					return PayrollResult.Fail($"Плательщик {d.PartyId} не найден. Ничего не сохранено.");
				}

				// Пишем только реально изменившиеся строки. Иначе каждый клик по
				// «Сохранить все» засорял бы историю семнадцатью одинаковыми
				// записями, а по ней потом ищут, кто и когда поменял ставку.
				if (party.pay_model == d.PayModel
					&& party.rate == d.Rate
					&& party.hourly_rate == d.HourlyRate
					&& party.hire_date == d.HireDate)
				{
					continue;
				}

				var before = Format(party.pay_model, party.rate, party.hourly_rate, party.hire_date);
				party.pay_model = d.PayModel;
				party.rate = d.Rate;
				party.hourly_rate = d.HourlyRate;
				party.hire_date = d.HireDate;

				await audit.LogAsync(db, await audit.ResolveUserIdAsync(),
					"payroll.party.update", "PayrollParty", d.PartyId.ToString(),
					oldValue: before, newValue: Format(d.PayModel, d.Rate, d.HourlyRate, d.HireDate));
				changed++;
			}

			if (changed == 0)
			{
				await tx.RollbackAsync();
				return PayrollResult.Success("Изменений не было.");
			}

			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Ставки сохранены: изменено {changed} из {drafts.Count}.");
		}

		private static string Format(int payModel, decimal? rate, decimal? hourlyRate, DateTime? hireDate)
			=> $"модель {PayrollPayModels.LabelFor(PayrollPayModels.Normalize(payModel))}, "
				+ $"оклад {(rate is null ? "не задан" : rate.Value.ToString("N2"))}, "
				+ $"почасовая {(hourlyRate is null ? "не задана" : hourlyRate.Value.ToString("N2"))}, "
				+ $"приём {(hireDate is DateTime d ? d.ToString("dd.MM.yyyy") : "не указан")}";

		/// <summary>Черновик правки ставок для массового сохранения.</summary>
		public sealed record PartyRateDraft(
			int PartyId,
			int PayModel,
			decimal? Rate,
			decimal? HourlyRate,
			DateTime? HireDate);

		/// <summary>
		/// Запись суммы в поле ввода: «70 000,00».
		///
		/// Обратная сторона ParseAmount, и живёт рядом с ним не по порядку
		/// объявления, а по смыслу: пишущий и читающий должны быть одним
		/// целым. Если разнести их по страницам, однажды формат разъедется
		/// с разбором, и это будет выглядеть как «бухгалтер ввёл не то».
		///
		/// Локаль ru-RU задана явно, а не через CurrentCulture: от локали
		/// сервера не должен зависеть вид поля. На другой машине инвариантная
		/// культура напечатала бы «70000.00», и ParseAmount её прочитал бы
		/// как семьдесят, потому что три цифры после точки он считает
		/// разделителем тысяч.
		/// </summary>
		public static string FormatAmount(decimal? value)
			=> value?.ToString("N2", CultureInfo.GetCultureInfo("ru-RU")) ?? string.Empty;

		/// <summary>
		/// Разбор суммы, введённой бухгалтером.
		///
		/// Раньше в форме стоял Replace(',', '.') вместе с NumberStyles.Any, и
		/// «30,000» превращалось в 30: NumberStyles.Any разрешает разделители
		/// тысяч, поэтому точка читалась как разделитель групп, а не как
		/// десятичная. Бухгалтер вводил 30 000, получал 30, и ведомость
		/// расходилась с платёжкой на порядок.
		///
		/// Правила, чтобы не угадывать:
		/// - пустая строка — «не задано» (null), а не ноль;
		/// - пробелы, неразрывные пробелы и подчёркивания убираются: это
		///   разделители тысяч, их можно писать как угодно;
		/// - запятая и точка — десятичный разделитель, вводят оба варианта;
		/// - ровно три цифры после разделителя считаются тысячами, а не
		///   копейками: в системе нет сумм с точностью до тысячной, поэтому
		///   «30,000» — это 30 000, а «30,5» — это 30,5;
		/// - второй разделитель — отказ с объяснением, а не молчаливое
		///   отбрасывание знаков: «1.234,56» здесь не разобрать намеренно,
		///   потому что неясно, где чья запятая.
		/// </summary>
		public static AmountParseResult ParseAmount(string? raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
			{
				return AmountParseResult.Empty;
			}

			var text = raw.Trim()
				.Replace("\u00A0", string.Empty)
				.Replace("\u2009", string.Empty)
				.Replace("\u202F", string.Empty)
				.Replace(" ", string.Empty)
				.Replace("_", string.Empty);

			var negative = false;
			if (text.StartsWith('-'))
			{
				negative = true;
				text = text[1..];
			}
			else if (text.StartsWith('+'))
			{
				text = text[1..];
			}

			text = text.Replace(',', '.');

			// Дробная часть из ровно трёх цифр — это разделитель тысяч, а не
			// копейки: в системе нет сумм с точностью до тысячной.
			var dot = text.IndexOf('.');
			if (dot >= 0)
			{
				var tail = text[(dot + 1)..];
				if (tail.Contains('.'))
				{
					return AmountParseResult.Invalid(
						"В сумме больше одного десятичного разделителя: проверьте ввод.");
				}
				if (tail.Length == 3)
				{
					text = text.Remove(dot, 1);
				}
				else if (tail.Length is 0 or > 2)
				{
					return AmountParseResult.Invalid(
						"После десятичного разделителя ожидается одна или две цифры (копейки).");
				}
			}

			// NumberStyles.AllowDecimalPoint, а не NumberStyles.None: точка уже
			// разобрана выше и осталась десятичной. AllowThousands здесь был бы
			// именно той ошибкой, ради устранения которой метод и написан.
			if (text.Length == 0 || !decimal.TryParse(
				text,
				NumberStyles.AllowDecimalPoint,
				CultureInfo.InvariantCulture,
				out var value))
			{
				return AmountParseResult.Invalid($"Не удалось разобрать сумму: «{raw.Trim()}».");
			}

			return AmountParseResult.Parsed(negative ? -value : value);
		}

		/// <summary>Месяц в виде, который понимает <c>type="month"</c> и ParsePeriod.</summary>
		public static string FormatPeriod(DateTime period)
			=> PayPeriod.MonthStart(period).ToString("yyyy-MM", CultureInfo.InvariantCulture);

		/// <summary>
		/// Разбор расчётного месяца из пикера и из ссылки.
		///
		/// Метод существует из-за бага, который он закрывает: страницы
		/// бухгалтерии вешали на пикер односторонний value="@PeriodInput" и
		/// обработчик без параметра, поэтому выбор месяца терялся, обработчик
		/// разбирал СТАРОЕ поле, парсинг проходил успешно, и таблица
		/// молча оставалась на прошлом месяце. Читать значение нужно из
		/// ChangeEventArgs, а общее место разбора — здесь, чтобы три страницы
		/// не разошлись в правилах снова.
		///
		/// Правила:
		/// - принимается «ГГГГ-ММ» — ровно то, что отдаёт пикер месяца;
		/// - принимается «ГГГГ-ММ-ДД» — так месяц кладут в ссылки с расчётного
		///   листа и с отчёта по нагрузке; день отбрасывается через MonthStart,
		///   поэтому старые ссылки продолжают открывать нужный месяц;
		/// - всё остальное отклоняется с объяснением, а не молча. Мягкий
		///   DateTime.TryParse превращал битую ссылку в тихую подмену месяца:
		///   бухгалтер видел чужой расчёт и не понимал почему.
		/// </summary>
		public static PeriodParseResult ParsePeriod(string? raw)
		{
			if (string.IsNullOrWhiteSpace(raw))
			{
				return PeriodParseResult.Invalid("Месяц не выбран. Ожидается формат ГГГГ-ММ.");
			}

			var text = raw.Trim();
			if (DateTime.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture,
					DateTimeStyles.None, out var month)
				|| DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
					DateTimeStyles.None, out month))
			{
				return PeriodParseResult.Parsed(month);
			}

			return PeriodParseResult.Invalid($"Не удалось разобрать месяц: «{text}». Ожидается формат ГГГГ-ММ.");
		}

		/// <summary>
		/// Правило выбора месяца: адрес важнее памяти, память важнее умолчания.
		///
		/// Показывает, откуда взялся месяц на экране, когда расчёт открывают
		/// тремя разными способами: по ссылке с ?period=, по меню (тогда адреса
		/// нет) и в новой вкладке. Раньше каждая страница решала это сама, и
		/// все три разошлись. Здесь правило одно, и оно чистое - проверяется
		/// тестами без bUnit.
		///
		/// Битый адрес здесь НЕ считается ошибкой: он просто уступает памяти.
		/// Место для сообщения о неверной ссылке - обработчик пикера, который
		/// разбирает значение, введённое руками.
		/// </summary>
		public static DateTime ResolvePeriod(string? urlValue, DateTime? remembered)
		{
			if (ParsePeriod(urlValue) is { Ok: true, Period: { } fromUrl })
			{
				return PayPeriod.MonthStart(fromUrl);
			}

			if (remembered is DateTime saved)
			{
				return PayPeriod.MonthStart(saved);
			}

			return DefaultPeriod;
		}

		/// <summary>
		/// Этот же адрес, но с другим расчётным месяцем. Прочие параметры
		/// запроса сохраняются, якорь не теряется.
		///
		/// Раньше здесь на всех трёх страницах стояло своё
		/// ToBaseRelativePath(...).Split('?')[0], а комментарий обещал, что
		/// прочие параметры сохраняются. Не сохранялись: .Split отбрасывал
		/// весь query целиком. Сейчас единственная реализация, чистая, и
		/// разрыв между обещанием и поведением закрыт.
		/// </summary>
		public static string SetPeriodInUri(string currentUri, DateTime period)
		{
			var value = FormatPeriod(period);

			if (string.IsNullOrWhiteSpace(currentUri))
			{
				return value;
			}

			var uri = currentUri;
			var anchorIndex = uri.IndexOf('#');
			var anchor = string.Empty;
			if (anchorIndex >= 0)
			{
				anchor = uri[anchorIndex..];
				uri = uri[..anchorIndex];
			}

			var queryIndex = uri.IndexOf('?');
			var path = queryIndex >= 0 ? uri[..queryIndex] : uri;
			var query = queryIndex >= 0 ? uri[(queryIndex + 1)..] : string.Empty;

			// Старый period убираем, остальное переносим как есть. Именно список
			// пар, а не словарь: у параметра бывает несколько значений
			// (?tag=a&tag=b), и словарь сохранил бы только последнее - то есть
			// молча срезал бы фильтр страницы.
			var pairs = new List<KeyValuePair<string, string>>();
			foreach (var pair in Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query))
			{
				if (string.Equals(pair.Key, PeriodQueryKey, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				foreach (var item in pair.Value)
				{
					pairs.Add(new KeyValuePair<string, string>(pair.Key, item ?? string.Empty));
				}
			}

			pairs.Add(new KeyValuePair<string, string>(PeriodQueryKey, value));

			var built = new StringBuilder();
			for (var i = 0; i < pairs.Count; i++)
			{
				built.Append(i > 0 ? '&' : '?');
				built.Append(Uri.EscapeDataString(pairs[i].Key)).Append('=')
					.Append(Uri.EscapeDataString(pairs[i].Value));
			}

			return path + built + anchor;
		}

		/// <summary>
		/// Оклад за месяц пропорционально отработанному времени.
		/// Нет даты приёма — ноль. Принят после конца месяца — ноль.
		///
		/// Раньше отсутствие даты приёма давало полный оклад: WorkedDays
		/// возвращала весь месяц, и плательщик с незаполненной датой получал
		/// полную ставку. Это выглядит как «неважно», а на деле переводит
		/// деньги человеку, которого в этой организации ещё нет. Ноль честнее:
		/// в ведомости строка остаётся видимой, и бухгалтер видит замечание
		/// «не указана дата приёма» и может её заполнить.
		/// </summary>
		public static decimal Prorate(decimal rate, DateTime? hireDate, DateTime period)
		{
			var (worked, total) = WorkedDays(hireDate, period);
			return worked <= 0 ? 0m : Math.Round(rate * worked / total, 2, MidpointRounding.AwayFromZero);
		}

		/// <summary>Сколько дней периода отработано, для показа в таблице.</summary>
		public static (int Worked, int Total) WorkedDays(DateTime? hireDate, DateTime period)
		{
			var monthStart = PayPeriod.MonthStart(period);
			var monthEnd = monthStart.AddMonths(1).AddDays(-1);
			var daysInMonth = (int)(monthEnd - monthStart).TotalDays + 1;

			if (hireDate is not DateTime hire)
			{
				// Даты нет — отработанного времени тоже нет. Полный оклад при
				// пустой дате приёма был источником выплат людям, которые ещё
				// не работают в организации.
				return (0, daysInMonth);
			}
			if (hire > monthEnd)
			{
				return (0, daysInMonth);
			}

			var from = hire < monthStart ? monthStart : hire;
			return ((int)(monthEnd - from).TotalDays + 1, daysInMonth);
		}

		/// <summary>Часы проведённых занятий по преподавателю за месяц.</summary>
		private static async Task<Dictionary<int, decimal>> LoadTeacherHoursAsync(
			AcademyAgainContext db, IReadOnlyList<int> teacherIds, DateTime period)
		{
			if (teacherIds.Count == 0)
			{
				return new Dictionary<int, decimal>();
			}

			var nextMonth = period.AddMonths(1);
			var grouped = await db.Schedule
				.AsNoTracking()
				.Where(s => s.spent && s.date >= period && s.date < nextMonth && teacherIds.Contains(s.teacher))
				.GroupBy(s => s.teacher)
				.Select(g => new { Teacher = g.Key, Minutes = g.Sum(x => (long)x.duration_min) })
				.ToListAsync();

			return grouped.ToDictionary(
				h => h.Teacher,
				h => Math.Round(h.Minutes / 60.0m, 2, MidpointRounding.AwayFromZero));
		}

		/// <summary>
		/// Часы проведённых занятий по преподавателю за месяц, для дашборда
		/// работодателя. Обёртка над приватной загрузкой: дашборд показывает
		/// часы без загрузки целого расчётного листа.
		/// </summary>
		public async Task<Dictionary<int, decimal>> GetTeacherHoursAsync(IReadOnlyList<int> teacherIds, DateTime period)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			return await LoadTeacherHoursAsync(db, teacherIds, PayPeriod.MonthStart(period));
		}

		/// <summary>
		/// Снимает автоматическое начисление, которое больше не применяется.
		/// Нужно при смене модели оплаты: строка «Оклад» у почасового плательщика
		/// иначе осталась бы в выплате навсегда, потому что Upsert только
		/// добавляет и обновляет, но никогда не удаляет.
		///
		/// Не трогает выплаченное и утверждённое. Период утверждён целиком раньше
		/// по проверке выше, поэтому достаточно не трогать оплаченные строки:
		/// снятие оплаченного — это отмена факта выдачи денег, а не исправление
		/// расчёта.
		/// </summary>
		private static void Retire(
			Dictionary<(int PartyId, int Kind), Salary> index,
			int partyId,
			int kind,
			ref int removed)
		{
			if (!index.TryGetValue((partyId, kind), out var entity))
			{
				return;
			}
			if (entity.received)
			{
				return;
			}

			// Мягкое удаление, а не физическое: период может быть утверждён
			// позже, и его история должна остаться читаемой.
			entity.is_deleted = true;
			removed++;
		}

		/// <summary>
		/// Создаёт автоматическое начисление или обновляет существующее.
		///
		/// Отметку о выплате пересчёт НЕ трогает — ни received, ни paid_at.
		/// Раньше здесь стояло entity.received = false; entity.paid_at = null,
		/// и это было прямой дорогой к двойной выплате: бухгалтер утверждал
		/// месяц, отмечал выплату, переоткрывал период (а он становился
		/// черновиком, то есть проходил проверку выше), нажимал «Начислить» —
		/// и все отметки о выплате исчезали. В ведомости снова появлялась
		/// сумма к выплате, бухгалтер платил второй раз.
		///
		/// Теперь факт выплаты живёт в BankPayments и не зависит от расчёта.
		/// Изменение суммы после выплаты — не ошибка расчёта, а корректировка:
		/// её фиксирует ApplyManualEditAsync с автором и причиной, а разница
		/// либо доплачивается остатком, либо попадает в список должников.
		/// </summary>
		private static void Upsert(
			AcademyAgainContext db,
			Dictionary<(int PartyId, int Kind), Salary> index,
			DateTime period,
			int partyId,
			int kind,
			decimal accrued,
			decimal? hours,
			ref int created,
			ref int updated)
		{
			if (index.TryGetValue((partyId, kind), out var entity))
			{
				entity.accrued = accrued;
				entity.hours = hours;
				// Строка могла быть снята Retire в этом же проходе или в
				// прошлом месяце, если модель тогда переключали туда-сюда.
				// Без этого оживления она осталась бы скрытой от выплаты,
				// а бухгалтер увидел бы «создано 0, обновлено 1» при нуле
				// в отчёте.
				entity.is_deleted = false;
				updated++;
				return;
			}

			db.Salary.Add(new Salary
			{
				party_id = partyId,
				period = period,
				kind = kind,
				hours = hours,
				accrued = accrued,
				received = false,
				is_deleted = false
			});
			created++;
		}

	private sealed record PartyInfo(
		int PartyId,
		int? TeacherId,
		int RoleId,
		DateTime? HireDate,
		decimal? Rate,
		decimal? HourlyRate,
		int PayModel);

	private sealed record PaidTotal(int PartyId, decimal Amount, decimal Withheld);
	}
}
