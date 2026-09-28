using System.Data;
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

	/// <summary>
	/// Расчёт зарплаты. Оклад пропорционален hire_date, часы берутся из
	/// Schedule: сумма duration_min проведённых занятий, делённая на 60.
	/// Автоматические виды начисления (оклад и часы) считает сервис и всегда
	/// перезаписывает, поэтому «пересчитать» идемпотентно. Ручные виды
	/// сервис не трогает.
	/// </summary>
	public class PayrollService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit)
	{
		/// <summary>Виды, которые вводит бухгалтер вручную.</summary>
		public static readonly int[] ManualKinds = PayrollKinds.All
			.Where(k => k != PayrollKinds.Legacy && !PayrollKinds.IsAutomatic(k))
			.ToArray();

		/// <summary>Месяц по умолчанию — предыдущий: расчёт делают после его окончания.</summary>
		public static DateTime DefaultPeriod => PayPeriod.MonthStart(DateTime.Today).AddMonths(-1);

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

				var baseAccrued = own.Where(x => x.kind == PayrollKinds.Base).Sum(x => x.accrued);
				var hoursAccrued = own.Where(x => x.kind == PayrollKinds.Hours).Sum(x => x.accrued);
				var manualAccrued = own.Where(x => ManualKinds.Contains(x.kind)).Sum(x => x.accrued);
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
					baseAccrued + hoursAccrued + manualAccrued,
					own.Where(x => x.received).Sum(x => x.accrued),
					own.Count > 0 && own.All(x => x.received),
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
				rows.Sum(r => r.BaseAccrued + r.HoursAccrued + r.ManualAccrued),
				rows.Sum(r => r.Paid),
				rows.Sum(r => r.BaseAccrued + r.HoursAccrued + r.ManualAccrued - r.Paid),
				rows.Where(r => r.Hours is not null).Sum(r => r.Hours!.Value),
				rows.Sum(r => r.Warnings.Count));
		}

		/// <summary>
		/// Начисляет оклад и часы. Автоматические строки перезаписываются,
		/// поэтому повторный вызов не создаёт дублей. Без ставки плательщик
		/// пропускается: в таблице это видно как замечание, а нулевое
		/// начисление молча выглядело бы как «зарплата 0».
		/// </summary>
		public async Task<PayrollResult> AccrueAsync(DateTime period, int? onlyPartyId = null)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is not null && payPeriod.status == PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период утверждён. Сначала переоткрой его.");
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
		/// </summary>
		public async Task<PayrollResult> ReopenAsync(DateTime period)
		{
			period = PayPeriod.MonthStart(period);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payPeriod = await db.PayPeriods.FirstOrDefaultAsync(p => p.period == period);
			if (payPeriod is null || payPeriod.status != PayPeriod.StatusApproved)
			{
				return PayrollResult.Fail("Период не утверждён, переоткрывать нечего.");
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
		/// Отмечает выплату: по одному плательщику либо по всему месяцу.
		/// Только для утверждённого периода.
		/// </summary>
		public async Task<PayrollResult> MarkPaidAsync(DateTime period, int? partyId)
		{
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
			await audit.LogAsync(db, await audit.ResolveUserIdAsync(), "payroll.paid", "Salary", period.ToString("yyyy-MM"),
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
		/// Оклад за месяц пропорционально отработанному времени.
		/// Нет даты приёма — полный оклад. Принят после конца месяца — ноль.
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
				return (daysInMonth, daysInMonth);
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
		/// Создаёт автоматическое начисление или перезаписывает существующее.
		/// Перезапись сбрасывает отметку о выплате: сумма изменилась, значит
		/// прежняя выплата больше не подтверждает новую.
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
				entity.received = false;
				entity.paid_at = null;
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
	}
}
