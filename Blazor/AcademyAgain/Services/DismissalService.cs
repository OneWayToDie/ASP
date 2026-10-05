using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Результат операции увольнения: сообщение для страницы и признак успеха.</summary>
	public sealed record DismissalResult(bool Ok, string Message)
	{
		public static DismissalResult Success(string message) => new(true, message);

		public static DismissalResult Fail(string message) => new(false, message);
	}

	/// <summary>
	/// Увольнение сотрудника. Логика вынесена из .razor по двум причинам:
	/// её нельзя обойти прямым вызовом компонента, и она покрывается тестами.
	///
	/// Увольнение — это не блокировка. Сотрудник не «зависает» со старой ролью:
	/// он понижается до соискателя, вход закрывается, а вакансия, по которой
	/// его приняли, открывается заново. Различие заблокированного и
	/// уволенного хранится в fire_date: у заблокированного его нет.
	/// </summary>
	public class DismissalService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		PayrollService payroll,
		AuditLogger audit)
	{
		/// <summary>
		/// Роль, в которую увольняемый возвращается. Та же, что и у обычного
		/// соискателя, — только с ней человек может снова откликнуться.
		/// </summary>
		public const int CandidateRoleId = 6;

		/// <summary>
		/// Кого можно увольнять. Это роли найма (VacancyPosition.FunnelRoleIds)
		/// плюс работодатель: он тоже сотрудник, просто нанимает через себя.
		/// Администратора, модератора, студента, абитуриента и соискателя
		/// трогать нельзя — это либо управление системой, либо не работники.
		/// </summary>
		public static readonly int[] DismissibleRoleIds = { 2, 7, 8, 9, 10, 11, 12 };

		/// <summary>Есть ли у сотрудника роль, которую можно уволить.</summary>
		public static bool IsDismissible(int? roleId) => roleId is int role && DismissibleRoleIds.Contains(role);

		/// <summary>Уволен сотрудник или просто заблокирован (по дате увольнения).</summary>
		public static bool IsFired(User user) => user.fire_date is not null;

		/// <summary>
		/// Увольняет сотрудника. actorId обязателен: без него в журнале не было бы
		/// видно, кто решение принял, а проверку прав на странице можно обойти
		/// прямым вызовом.
		/// </summary>
		public async Task<DismissalResult> DismissAsync(int actorId, int userId, string? reason)
		{
			if (actorId <= 0)
			{
				return DismissalResult.Fail("Войдите под учётной записью.");
			}

			if (string.IsNullOrWhiteSpace(reason))
			{
				return DismissalResult.Fail("Укажите причину увольнения.");
			}
			reason = reason.Trim();
			if (reason.Length > 500)
			{
				return DismissalResult.Fail("Причина увольнения слишком длинная.");
			}

			if (userId <= 0)
			{
				return DismissalResult.Fail("Пользователь не найден.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();

			// Права берём из БД, а не из claim: у клиента их нет. Набор ролей
			// тот же, что у политики Recruiting — увольнять так же, как и нанимать.
			var actorRole = await db.Users.AsNoTracking()
				.Where(u => u.user_id == actorId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			if (!VacancyService.CanRecruit(actorRole))
			{
				return DismissalResult.Fail("Недостаточно прав для увольнения сотрудников.");
			}

			// Увольшить самого себя нельзя: это всегда ошибка того, кто нажал
			// кнопку, а не осознанное решение. Иначе можно лишить систему
			// последнего администратора одним кликом.
			if (userId == actorId)
			{
				return DismissalResult.Fail("Нельзя уволить самого себя.");
			}

			var user = await db.Users.FindAsync(userId);
			if (user is null)
			{
				return DismissalResult.Fail("Пользователь не найден.");
			}

			// Состояние проверяем раньше роли. Уволенный уже соискатель, и
			// без этого порядка повторный клик отвечал бы «эта роль не
			// относится к сотрудникам» — мимо сути, по которой кликнули.
			if (user.fire_date is not null)
			{
				return DismissalResult.Fail("Пользователь уже уволен.");
			}

			// Администратора не трогаем: увольнение понижает роль до соискателя,
			// а это вместе с доступом к управлению данными. Случай «последний
			// админ» убирается блокировкой или удалением через существующие кнопки.
			if (user.role_id == 1)
			{
				return DismissalResult.Fail("Администратора нельзя уволить.");
			}

			if (!IsDismissible(user.role_id))
			{
				return DismissalResult.Fail("Эта роль не относится к сотрудникам.");
			}

			// Увольнение заблокированного и повторное — разные вещи.
			// Иначе дата увольнения и причина перезаписались бы вторым кликом,
			// а в журнале появились бы две записи об одном решении.
			if (user.status == 0)
			{
				return DismissalResult.Fail("Пользователь ещё не подтверждён.");
			}
			if (user.status != 1)
			{
				return DismissalResult.Fail("Пользователь не активен. Сначала разблокируйте его.");
			}

			var previousRoleId = user.role_id;
			var previousRoleLabel = VacancyPosition.LabelFor(previousRoleId);

			// Плательщик ищется по аккаунту и по преподавателю: у преподавателя
			// строка заводится на teacher_id, и по user_id её не найти.
			var teacherId = user.linked_id;
			var party = await db.PayrollParties.IgnoreQueryFilters()
				.Where(p => p.user_id == userId || (teacherId.HasValue && p.teacher_id == teacherId))
				.OrderBy(p => p.party_id)
				.FirstOrDefaultAsync();

			decimal finalPay = 0m;
			var finalPayNote = "плательщика нет";

			if (party is not null)
			{
				var period = PayrollService.DefaultPeriod;
				var isApproved = await db.PayPeriods.AsNoTracking()
					.AnyAsync(p => p.period == period && p.status == PayPeriod.StatusApproved);

				// Начислять можно только в черновике: по утверждённому периоду
				// начисление отвечает отказом. Но и тормозить из-за этого
				// увольнением нельзя — если месяц уже утверждён, суммы в нём
				// окончательные, остаётся выплатить невыданное.
				//
				// Здесь AccrueCoreAsync, а не AccrueAsync: права увольнения уже
				// проверены выше по политике Recruiting, куда входит и
				// работодатель. Требовать от него прав бухгалтера нельзя —
				// увольнение обязано закрыть остаток любому, кто имеет право
				// увольнять, иначе ушедшему остался бы долг в расчёте.
				if (!isApproved)
				{
					var accrued = await payroll.AccrueCoreAsync(period, party.party_id);
					if (!accrued.Ok)
					{
						return DismissalResult.Fail(
							$"Не удалось начислить зарплату за текущий период: {accrued.Message}");
					}
				}

				// Выплата при увольнении идёт через банк, а не через флаги у
				// начислений: иначе выплата увольнения жила бы отдельно от всех
				// остальных и не попадала бы в сверку.
				//
				// Утверждение периода здесь намеренно не проверяется. Обычная
				// выплата требует утверждённого месяца, но увольнение обязано
				// закрыть остаток независимо от состояния периода: иначе ушедшему
				// остался бы долг в расчёте, и ведомость никогда бы не сошлась.
				var bankPayment = await db.BankPayments
					.FirstOrDefaultAsync(b => b.party_id == party.party_id && b.period == period);
				var alreadySettled = bankPayment is null ? 0m : bankPayment.amount + bankPayment.withheld;

				var accruedTotal = await db.Salary
					.Where(s => s.party_id == party.party_id && s.period == period)
					.SumAsync(s => s.accrued);

				var debtRemaining = await db.PayrollDebts
					.Where(d => d.party_id == party.party_id)
					.SumAsync(d => d.amount - d.settled_amount);

				var outstanding = accruedTotal - alreadySettled;
				var withheldFinal = Math.Min(Math.Max(0m, debtRemaining), Math.Max(0m, outstanding));
				var transferred = Math.Max(0m, outstanding - withheldFinal);

				var debts = await db.PayrollDebts
					.Where(d => d.party_id == party.party_id)
					.OrderBy(d => d.created_at)
					.ToListAsync();

				var left = withheldFinal;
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
				}

				var now = DateTime.Now;
				if (transferred > 0m || withheldFinal > 0m)
				{
					if (bankPayment is null)
					{
						bankPayment = new BankPayment
						{
							period = period,
							party_id = party.party_id,
							is_deleted = false
						};
						db.BankPayments.Add(bankPayment);
					}

					bankPayment.amount += transferred;
					bankPayment.withheld += withheldFinal;
					bankPayment.paid_at = now;
					bankPayment.paid_by = actorId;
					bankPayment.note = withheldFinal > 0m
						? $"доплата при увольнении, удержано в счёт долга {withheldFinal:N2}"
						: "доплата при увольнении";
				}

				await db.Salary
					.Where(s => s.party_id == party.party_id && s.period == period)
					.ExecuteUpdateAsync(s => s
						.SetProperty(x => x.received, true)
						.SetProperty(x => x.paid_at, now));

				finalPay = transferred + withheldFinal;
				finalPayNote = finalPay == 0m
					? "доплат не было"
					: $"доплата {finalPay:N2} (в банк {transferred:N2}"
						+ (withheldFinal > 0m ? $", удержано {withheldFinal:N2}" : string.Empty) + ")";

				party.is_deleted = true;
			}

			// Старая одобренная заявка уходит в корзину. Иначе уволенный не смог
			// бы откликнуться на ту же вакансию повторно: уникальный индекс
			// (candidate_user_id, vacancy_id) фильтрован по is_deleted = 0.
			// Через сколько-то время он может снова устроиться, в том числе
			// на ту же вакансию.
			var approved = await db.VacancyApplications
				.Where(a => a.candidate_user_id == userId && a.status == 1 && !a.is_deleted)
				.OrderBy(a => a.id)
				.ToListAsync();

			string? reopenedVacancy = null;
			foreach (var application in approved)
			{
				application.is_deleted = true;

				var vacancy = await db.Vacancies.FindAsync(application.vacancy_id);
				if (vacancy is null)
				{
					continue;
				}

				// Вакансию открываем один раз, даже если принятых заявок
				// по ней было несколько: счётчик в сообщении не должен врать.
				vacancy.is_open = true;
				reopenedVacancy ??= vacancy.title;
			}

			// Мягко удаляем связанные кандидатские заявки
			var candidateRequests = await db.CandidateRequests
				.Where(r => r.candidate_user_id == userId && !r.is_deleted)
				.ToListAsync();
			foreach (var cr in candidateRequests)
			{
				cr.is_deleted = true;
			}

			user.status = 2;
			user.role_id = CandidateRoleId;
			user.fire_date = DateTime.Today;
			user.fire_reason = reason;

			await audit.LogAsync(db, actorId, "user.fire", "User", userId.ToString(),
				oldValue: $"роль {previousRoleLabel}, статус 1, дата увольнения не задана",
				newValue: $"роль {VacancyPosition.LabelFor(CandidateRoleId)}, статус 2, "
					+ $"уволен {user.fire_date:dd.MM.yyyy}, причина: {reason}, {finalPayNote}"
					+ (reopenedVacancy is null
						? string.Empty
						: $", вакансия «{reopenedVacancy}» открыта снова")
					+ $", заявок в корзину: {approved.Count}");
			await db.SaveChangesAsync();

			var parts = new List<string> { $"уволен {user.fire_date:dd.MM.yyyy}" };
			parts.Add(finalPayNote);
			if (party is not null)
			{
				parts.Add("плательщик закрыт");
			}
			if (reopenedVacancy is not null)
			{
				parts.Add($"вакансия «{reopenedVacancy}» открыта снова");
			}

			return DismissalResult.Success(
				$"{user.username} уволен с должности {previousRoleLabel}: {string.Join(", ", parts)}.");
		}
	}
}
