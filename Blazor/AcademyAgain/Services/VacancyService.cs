using System.Data;
using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Анкета отклика: то, что приходит из формы на /vacancies/{id}/apply.</summary>
	public sealed record VacancyApplicationDraft(
		string? Email,
		int PayModel,
		int ScheduleKind,
		string? ScheduleNote,
		string? About,
		string? TeachingExperience,
		string? PortfolioUrl,
		string? PassportSeries,
		string? PassportNumber,
		string? PassportIssuedBy,
		DateTime? PassportDate,
		bool PersonalDataConsent);

	/// <summary>
	/// Результат операции. Флаги различают отказы, которые .razor обязан
	/// показать по-разному: отказ из-за бизнес-правила (AlreadyApplied) и
	/// отказ, требующий подсветить ссылку на вакансию.
	/// </summary>
	public sealed record VacancyResult(bool Ok, string Message)
	{
		/// <summary>Отклик уже был (или гонка дала дубль по уникальному индексу).</summary>
		public bool AlreadyApplied { get; init; }

		/// <summary>Соискатель отвечает не на ту вакансию или вакансия закрыта.</summary>
		public bool VacancyUnavailable { get; init; }

		public static VacancyResult Success(string message) => new(true, message);

		public static VacancyResult Fail(string message) => new(false, message);

		public static VacancyResult Duplicate(string message) => new(false, message) { AlreadyApplied = true };

		public static VacancyResult Closed(string message) => new(false, message) { VacancyUnavailable = true };
	}

	/// <summary>
	/// Отклик на вакансию, приём на работу, отклонение и отмена отклика.
	/// Логика вынесена из .razor, чтобы её можно было тестировать и чтобы
	/// проверки нельзя было обойти, вызвав компонент напрямую.
	/// </summary>
	public class VacancyService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit)
	{
		/// <summary>Роль соискателя: только она может откликаться на вакансии.</summary>
		public const int CandidateRoleId = 6;

		/// <summary>
		/// Роли, которым разрешено решать заявки: admin (1), employer (12).
		/// Тот же набор, что в политике Recruiting в Program.cs —
		/// страницу он защищает, сервис страхует прямой вызов. Модератор
		/// (4) сюда не входит: он следит за порядком на сайте, а не
		/// нанимает и не увольняет (ЧАСТЬ 16).
		/// </summary>
		public static readonly int[] RecruiterRoleIds = { 1, 12 };

		/// <summary>Статусы заявки на работу: 0 ожидает, 1 принято, 2 отклонено.</summary>
		public static bool IsPending(int status) => status == 0;

		/// <summary>Есть ли у актора право решать заявки (admin, employer).</summary>
		public static bool CanRecruit(int? roleId) => roleId is int role && RecruiterRoleIds.Contains(role);

		#region Отклик

		/// <summary>
		/// Отклик на вакансию. Возвращает отказ с AlreadyApplied, если заявка
		/// уже есть: это и штатная ситуация, и гонка между проверкой и вставкой.
		/// </summary>
		public async Task<VacancyResult> ApplyAsync(
			int candidateUserId,
			int vacancyId,
			VacancyApplicationDraft draft)
		{
			if (candidateUserId <= 0)
			{
				return VacancyResult.Fail("Войдите под учётной записью соискателя.");
			}

			// Смешанный график без пояснения — это неполная анкета, и разбираться
			// придётся при приёме, когда заявка уже в работе.
			if (draft.ScheduleKind == 3 && string.IsNullOrWhiteSpace(draft.ScheduleNote))
			{
				return VacancyResult.Fail("Опишите смешанный график или выберите другой вариант.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();

			var candidateRole = await db.Users.AsNoTracking()
				.Where(u => u.user_id == candidateUserId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			if (candidateRole is not int role)
			{
				return VacancyResult.Fail("Пользователь не найден.");
			}
			if (role != CandidateRoleId)
			{
				return VacancyResult.Fail("Войдите под учётной записью соискателя.");
			}

			// Вакансию могли закрыть между кликом по ссылке и отправкой анкеты.
			var isOpen = await db.Vacancies.AsNoTracking()
				.AnyAsync(v => v.vacancy_id == vacancyId && v.is_open);
			if (!isOpen)
			{
				return VacancyResult.Closed("Вакансия закрыта, новые отклики не принимаются.");
			}

			// Повторная отправка с той же страницы. Дубликат поймает и уникальный
			// индекс, но тогда пользователь увидит ошибку ввода, а не понятное
			// сообщение, поэтому проверяем явно.
			if (await db.VacancyApplications.AnyAsync(a =>
					a.candidate_user_id == candidateUserId && a.vacancy_id == vacancyId))
			{
				return VacancyResult.Duplicate("Вы уже откликнулись на эту вакансию.");
			}

			var application = new VacancyApplication
			{
				candidate_user_id = candidateUserId,
				vacancy_id = vacancyId,
				status = 0,
				created_at = DateTime.Now,
				is_deleted = false,
				pay_model = PayrollPayModels.Normalize(draft.PayModel),
				email = Clean(draft.Email),
				schedule_kind = draft.ScheduleKind,
				// Пояснение к графику имеет смысл только для смешанного.
				// Иначе мусорная строка из восстановленной формы уехала бы в заявку.
				schedule_note = draft.ScheduleKind == 3 ? Clean(draft.ScheduleNote) : null,
				about = Clean(draft.About),
				teaching_experience = Clean(draft.TeachingExperience),
				portfolio_url = Clean(draft.PortfolioUrl),
				passport_series = Clean(draft.PassportSeries),
				passport_number = Clean(draft.PassportNumber),
				passport_issued_by = Clean(draft.PassportIssuedBy),
				passport_date = draft.PassportDate?.Date,
				personal_data_consent = draft.PersonalDataConsent
			};

			try
			{
				// Заявка и запись в журнале — одно действие. Без общей
				// транзакции упавший аудит оставил бы заявку без следа,
				// и кандидат не смог бы понять, что его отклик учтён.
				await using var transaction = await db.Database.BeginTransactionAsync();
				try
				{
					db.VacancyApplications.Add(application);
					await db.SaveChangesAsync();

					await audit.LogAsync(db, candidateUserId, "vacancy.apply", "Vacancy", vacancyId.ToString(),
						newValue: $"заявка {application.id}, модель {PayrollPayModels.LabelFor(application.pay_model)}"
							+ $", график {ScheduleText(application.schedule_kind)}"
							+ $", согласие на обработку данных: {(application.personal_data_consent ? "да" : "нет")}");
					await db.SaveChangesAsync();
					await transaction.CommitAsync();
				}
				catch
				{
					await transaction.RollbackAsync();
					throw;
				}
			}
			catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
			{
				// Гонка между нашей проверкой и вставкой: второй отклик успел
				// сохраниться раньше, чем мы дошли до INSERT.
				return VacancyResult.Duplicate("Вы уже откликнулись на эту вакансию.");
			}
			catch (DbUpdateException)
			{
				return VacancyResult.Fail("Не удалось отправить отклик. Попробуйте ещё раз.");
			}

			return VacancyResult.Success("Отклик отправлен.");
		}

		#endregion

		#region Приём и отклонение

		/// <summary>
		/// Приём соискателя на работу. Меняет роль, при необходимости создаёт
		/// Teacher, заводит плательщика и закрывает остальные его заявки.
		/// actorId обязателен: без него сервис не знает, кто решил заявку, и
		/// проверку прав на странице можно обойти прямым вызовом.
		/// </summary>
		public async Task<VacancyResult> ApproveWorkAsync(int actorId, int applicationId)
		{
			var guard = await CheckRecruiterAsync(actorId);
			if (guard is not null)
			{
				return guard;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var application = await db.VacancyApplications.FindAsync(applicationId);
			if (application is null)
			{
				return VacancyResult.Fail("Заявка не найдена.");
			}

			var user = await db.Users.FindAsync(application.candidate_user_id);
			var vacancy = await db.Vacancies.FindAsync(application.vacancy_id);
			if (user is null || vacancy is null)
			{
				return VacancyResult.Fail("Заявка, пользователь или вакансия не найдены.");
			}

			if (application.status != 0)
			{
				return VacancyResult.Fail("Заявка уже обработана.");
			}

			// Пока соискатель отвечал, ему могли назначить другую роль
			// напрямую из /admin/users. Тогда заявка устарела, и приём
			// переписал бы роль поверх свежего решения.
			if (user.role_id != CandidateRoleId)
			{
				return VacancyResult.Fail("Пользователь больше не является соискателем.");
			}

			var targetRoleId = vacancy.target_role_id ?? VacancyPosition.DefaultRoleId;
			if (!VacancyPosition.FunnelRoleIds.Contains(targetRoleId))
			{
				return VacancyResult.Fail("Для вакансии указана недопустимая должность.");
			}

			int? teacherId = null;
			if (targetRoleId == 2)
			{
				var teacher = new Teacher
				{
					last_name = Limit(user.last_name, 50),
					first_name = Limit(user.first_name, 50),
					middle_name = Limit(user.middle_name, 50),
					email = Limit(user.email, 50),
					phone = Limit(user.contact, 16),
					work_since = DateTime.Today
				};
				db.Teachers.Add(teacher);
				// teacher_id раздаётся только после вставки, а навигационных
				// свойств в моделях проекта нет — сохраняем и читаем обратно.
				await db.SaveChangesAsync();
				user.linked_id = teacher.teacher_id;
				teacherId = teacher.teacher_id;
			}

			user.role_id = targetRoleId;
			user.status = 1;
			application.status = 1;

			// Плательщик нужен ровно один: повторный приём на другую вакансию
			// не должен плодить вторую строку с тем же человеком.
			var alreadyParty = teacherId is not null
				? await db.PayrollParties.IgnoreQueryFilters()
					.AnyAsync(p => p.teacher_id == teacherId)
				: await db.PayrollParties.IgnoreQueryFilters()
					.AnyAsync(p => p.user_id == user.user_id);
			if (!alreadyParty)
			{
				db.PayrollParties.Add(new PayrollParty
				{
					teacher_id = teacherId,
					user_id = teacherId is null ? user.user_id : null,
					role_id = targetRoleId,
					hire_date = DateTime.Today,
					rate = null,
					hourly_rate = null,
					pay_model = PayrollPayModels.Normalize(application.pay_model),
					is_deleted = false
				});
			}

			// Остальные заявки этого же человека больше неактуальны.
			var otherApplications = await db.VacancyApplications
				.IgnoreQueryFilters()
				.Where(a => a.candidate_user_id == user.user_id && a.id != application.id && a.status == 0)
				.ToListAsync();
			foreach (var otherApplication in otherApplications)
			{
				otherApplication.status = 2;
			}

			// В журнале — тот, кто решил заявку, а не сам соискатель.
			await audit.LogAsync(db, actorId, "vacancy.approve", "VacancyApplication", applicationId.ToString(),
				oldValue: "status 0",
				newValue: $"status 1, роль {VacancyPosition.LabelFor(targetRoleId)}"
					+ (teacherId is int tid ? $", преподаватель {tid}" : "")
					+ $", закрыто заявок: {otherApplications.Count}");
			await db.SaveChangesAsync();
			await transaction.CommitAsync();

			return VacancyResult.Success(
				$"Соискатель «{user.username}» принят на должность {VacancyPosition.LabelFor(targetRoleId)}");
		}

		/// <summary>
		/// Отклонение заявки: заявка уходит в корзину, но не исчезает.
		/// Обработанную заявку повторно отклонить нельзя — иначе в журнале
		/// появилась бы вторая запись о том же решении.
		/// </summary>
		public async Task<VacancyResult> RejectWorkAsync(int actorId, int applicationId)
		{
			var guard = await CheckRecruiterAsync(actorId);
			if (guard is not null)
			{
				return guard;
			}

			await using var db = await dbFactory.CreateDbContextAsync();

			var application = await db.VacancyApplications.FindAsync(applicationId);
			if (application is null)
			{
				return VacancyResult.Fail("Заявка не найдена.");
			}

			if (application.status != 0)
			{
				return VacancyResult.Fail("Заявка уже обработана.");
			}

			application.status = 2;
			application.is_deleted = true;

			await audit.LogAsync(db, actorId, "vacancy.reject",
				"VacancyApplication", applicationId.ToString(),
				oldValue: "status 0",
				newValue: "status 2, в корзине");
			await db.SaveChangesAsync();

			return VacancyResult.Success("Заявка отклонена (перенесена в корзину).");
		}

		#endregion

		#region Отмена отклика

		/// <summary>
		/// Соискатель отменяет свой отклик. Чужие и уже обработанные заявки
		/// не трогаем: молчаливый успех сбил бы с толку.
		/// </summary>
		public async Task<VacancyResult> CancelAsync(int candidateUserId, int applicationId)
		{
			if (candidateUserId <= 0)
			{
				return VacancyResult.Fail("Войдите под учётной записью соискателя.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();

			var row = await db.VacancyApplications
				.FirstOrDefaultAsync(a =>
					a.id == applicationId
					&& a.candidate_user_id == candidateUserId
					&& a.status == 0);
			if (row is null)
			{
				return VacancyResult.Fail("Отклик не найден или его уже обработали.");
			}

			await audit.LogAsync(db, candidateUserId, "vacancy.cancel",
				"VacancyApplication", applicationId.ToString(),
				oldValue: $"status 0, вакансия {row.vacancy_id}",
				newValue: "заявка удалена");
			db.VacancyApplications.Remove(row);
			await db.SaveChangesAsync();

			return VacancyResult.Success("Отклик отменён.");
		}

		/// <summary>Есть ли у соискателя отклик на вакансию (для подсветки кнопки).</summary>
		public async Task<bool> HasAppliedAsync(int candidateUserId, int vacancyId)
		{
			if (candidateUserId <= 0)
			{
				return false;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.VacancyApplications.AsNoTracking()
				.AnyAsync(a => a.candidate_user_id == candidateUserId && a.vacancy_id == vacancyId);
		}

		#endregion

		/// <summary>
		/// Проверка актора-рекрутера. Возвращает отказ или null, если можно
		/// продолжать. Роль берётся из БД, а не из claim: у клиента её нет.
		/// </summary>
		private async Task<VacancyResult?> CheckRecruiterAsync(int actorId)
		{
			if (actorId <= 0)
			{
				return VacancyResult.Fail("Войдите под учётной записью.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var roleId = await db.Users.AsNoTracking()
				.Where(u => u.user_id == actorId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			if (!CanRecruit(roleId))
			{
				return VacancyResult.Fail("Недостаточно прав для обработки заявок.");
			}

			return null;
		}

		private static string? Clean(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();

		private static string? Limit(string? value, int max)
			=> string.IsNullOrWhiteSpace(value) ? null : (value.Trim().Length > max ? value.Trim()[..max] : value.Trim());

		public static string ScheduleText(int kind) => kind switch
		{
			1 => "2 на 2",
			2 => "5 на 2",
			3 => "смешанный",
			_ => "не указан"
		};
	}
}
