using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Кейсы 6.3 (отклик, приём, отклонение) и часть 6.3а, связанная
	/// с заявкой: перенос модели оплаты при приёме и запрет должности 12.
	/// </summary>
	[Collection("db")]
	public sealed class VacancyServiceTests(DatabaseFixture db)
	{
		private const int TeacherRole = 2;
		private const int AspirantRole = 6;
		private const int AccountantRole = 8;
		private const int EngineerRole = 11;
		private const int EmployerRole = 12;

		private static VacancyApplicationDraft Draft(
			string? scheduleNote = "утром и вечером",
			int scheduleKind = 3,
			int payModel = 1,
			string? email = "aspirant1@academy.local",
			bool consent = true)
			=> new(
				email,
				payModel,
				scheduleKind,
				scheduleNote,
				"Хочу преподавать",
				"Пять лет опыта",
				null,
				"45 08",
				"123456",
				"ГУ МВД",
				new DateTime(1990, 5, 12),
				consent);

		/// <summary>id уже созданной заявки — чтобы не искать её вручную.</summary>
		private async Task<int> ApplicationOfAsync(int userId, int vacancyId)
		{
			using var context = db.NewContext();
			return await context.VacancyApplications.AsNoTracking()
				.Where(a => a.candidate_user_id == userId && a.vacancy_id == vacancyId)
				.Select(a => a.id)
				.SingleAsync();
		}

		/// <summary>Открытая вакансия на указанную должность.</summary>
		private async Task<int> VacancyAsync(int? targetRoleId, bool isOpen = true)
		{
			using var context = db.NewContext();
			var vacancy = new Vacancy
			{
				title = "Тестовая вакансия",
				description = "Описание",
				target_role_id = targetRoleId,
				is_open = isOpen,
				created_at = DateTime.Now,
				is_deleted = false
			};
			context.Vacancies.Add(vacancy);
			await context.SaveChangesAsync();
			return vacancy.vacancy_id;
		}

		/// <summary>Прямая заявка в обход формы — для проверок приёма и отказа.</summary>
		private async Task<int> ApplicationAsync(int userId, int vacancyId, int payModel = 1, int status = 0)
		{
			using var context = db.NewContext();
			var application = new VacancyApplication
			{
				candidate_user_id = userId,
				vacancy_id = vacancyId,
				status = status,
				created_at = DateTime.Now,
				is_deleted = false,
				pay_model = payModel,
				schedule_kind = 1,
				personal_data_consent = true
			};
			context.VacancyApplications.Add(application);
			await context.SaveChangesAsync();
			return application.id;
		}

		#region Отклик

		[Fact]
		public async Task Отклик_на_открытую_вакансию_создаёт_заявку()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);

			var result = await service.ApplyAsync(db.Aspirant, vacancyId, Draft());

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var application = await context.VacancyApplications.AsNoTracking().SingleAsync();
			Assert.Equal(db.Aspirant, application.candidate_user_id);
			Assert.Equal(vacancyId, application.vacancy_id);
			Assert.Equal(0, application.status);
			Assert.False(application.is_deleted);
		}

		[Fact]
		public async Task Отклик_не_оставляет_заявку_без_аудита()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);

			var result = await service.ApplyAsync(db.Aspirant, vacancyId, Draft());

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var log = await context.AuditLogs.AsNoTracking().SingleAsync(a => a.action == "vacancy.apply");
			Assert.Equal(db.Aspirant, log.user_id);
			Assert.Equal("Vacancy", log.entity);
		}

		[Fact]
		public async Task Повторный_отклик_блокируется()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);

			Assert.True((await service.ApplyAsync(db.Aspirant, vacancyId, Draft())).Ok);

			var second = await service.ApplyAsync(db.Aspirant, vacancyId, Draft());

			Assert.False(second.Ok);
			Assert.True(second.AlreadyApplied);
			using var context = db.NewContext();
			Assert.Equal(1, await context.VacancyApplications.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Гонка_двух_откликов_оставляет_одну_заявку()
		{
			await db.ResetAsync();
			var vacancyId = await VacancyAsync(TeacherRole);
			var first = db.Vacancies("aspirant1");
			var second = db.Vacancies("aspirant1");

			// Оба отклика начинают проверять дубли одновременно: уникальный
			// индекс обязан поймать второй, а не отдать две заявки.
			var results = await Task.WhenAll(
				first.ApplyAsync(db.Aspirant, vacancyId, Draft()),
				second.ApplyAsync(db.Aspirant, vacancyId, Draft()));

			Assert.Single(results, r => r.Ok);
			Assert.Single(results, r => r.AlreadyApplied);

			using var context = db.NewContext();
			Assert.Equal(1, await context.VacancyApplications.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Отклик_на_закрытую_вакансию_отклоняется()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole, isOpen: false);

			var result = await service.ApplyAsync(db.Aspirant, vacancyId, Draft());

			Assert.False(result.Ok);
			// Флаг подсвечивает ссылку «к списку вакансий» — это другое
			// состояние страницы, чем обычная ошибка ввода.
			Assert.True(result.VacancyUnavailable);
			using var context = db.NewContext();
			Assert.Equal(0, await context.VacancyApplications.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Отклик_не_соискателем_отклоняется()
		{
			await db.ResetAsync();
			var service = db.Vacancies("student1");
			var vacancyId = await VacancyAsync(TeacherRole);

			var result = await service.ApplyAsync(db.Student, vacancyId, Draft());

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(0, await context.VacancyApplications.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Смешанный_график_без_пояснения_не_принимается()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);

			var result = await service.ApplyAsync(db.Aspirant, vacancyId, Draft(scheduleNote: "  "));

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(0, await context.VacancyApplications.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Пояснение_к_графику_сохраняется_только_для_смешанного()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var mixed = await VacancyAsync(TeacherRole);
			var fixedSchedule = await VacancyAsync(TeacherRole);

			await service.ApplyAsync(db.Aspirant, mixed, Draft(scheduleKind: 3, scheduleNote: "через день"));
			// Во втором случае пояснение — остаток восстановленной формы,
			// в заявку он попадать не должен.
			await service.ApplyAsync(db.Aspirant, fixedSchedule, Draft(scheduleKind: 1, scheduleNote: "через день"));

			using var context = db.NewContext();
			var applications = await context.VacancyApplications.AsNoTracking()
				.OrderBy(a => a.vacancy_id)
				.ToListAsync();
			Assert.Equal("через день", applications[0].schedule_note);
			Assert.Null(applications[1].schedule_note);
		}

		#endregion

		#region Отмена отклика

		[Fact]
		public async Task Отмена_отклика_удаляет_запись()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);
			await service.ApplyAsync(db.Aspirant, vacancyId, Draft());
			var applicationId = await ApplicationOfAsync(db.Aspirant, vacancyId);

			var result = await service.CancelAsync(db.Aspirant, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			Assert.Equal(0, await context.VacancyApplications.IgnoreQueryFilters().CountAsync());
			Assert.False(await service.HasAppliedAsync(db.Aspirant, vacancyId));
		}

		[Fact]
		public async Task Отмена_чужого_отклика_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);
			await service.ApplyAsync(db.Aspirant, vacancyId, Draft());
			var applicationId = await ApplicationOfAsync(db.Aspirant, vacancyId);

			// Заявка соискателя, а отменяет её студент: id совпадает, но
			// заявка не его.
			var result = await service.CancelAsync(db.Student, applicationId);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(1, await context.VacancyApplications.IgnoreQueryFilters().CountAsync());
		}

		[Fact]
		public async Task Отмена_обработанного_отклика_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Vacancies("aspirant1");
			var vacancyId = await VacancyAsync(TeacherRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId, status: 1);

			var result = await service.CancelAsync(db.Aspirant, applicationId);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(1, await context.VacancyApplications.IgnoreQueryFilters().CountAsync());
		}

		#endregion

		#region Права на решение заявки

		[Theory]
		[InlineData("admin")]
		[InlineData("employer1")]
		public async Task Принять_и_отклонить_может_рекрутер(string username)
		{
			await db.ResetAsync();
			var service = db.Vacancies(username);
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			Assert.True((await service.ApproveWorkAsync(db.UserId(username), applicationId)).Ok);

			var second = await VacancyAsync(AccountantRole);
			var secondApplication = await ApplicationAsync(db.Student, second);
			Assert.True((await service.RejectWorkAsync(db.UserId(username), secondApplication)).Ok);
		}

		[Theory]
		[InlineData("student1")]
		[InlineData("aspirant1")]
		[InlineData("accountant1")]
		[InlineData("teacher1")]
		[InlineData("moderator1")]
		public async Task Решить_заявку_вне_политики_Recruiting_нельзя(string username)
		{
			await db.ResetAsync();
			var service = db.Vacancies(username);
			var actorId = db.UserId(username);
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			// Прямой вызов сервиса в обход страницы: политику Recruiting
			// проверяет компонент, а сервис обязан не дать и так.
			var approve = await service.ApproveWorkAsync(actorId, applicationId);
			var reject = await service.RejectWorkAsync(actorId, applicationId);

			Assert.False(approve.Ok);
			Assert.False(reject.Ok);

			using var context = db.NewContext();
			var application = await context.VacancyApplications.AsNoTracking().SingleAsync();
			Assert.Equal(0, application.status);
			Assert.False(application.is_deleted);
		}

		[Fact]
		public async Task Без_актора_заявку_решить_нельзя()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			Assert.False((await service.ApproveWorkAsync(0, applicationId)).Ok);
			Assert.False((await service.RejectWorkAsync(0, applicationId)).Ok);
		}

		#endregion

		#region Приём на работу

		[Fact]
		public async Task Приём_преподавателем_даёт_роль_и_преподавателя()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(TeacherRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			var result = await service.ApproveWorkAsync(db.Admin, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var user = await context.Users.AsNoTracking().SingleAsync(u => u.user_id == db.Aspirant);
			Assert.Equal(TeacherRole, user.role_id);
			Assert.Equal(1, user.status);

			var teacher = await context.Teachers.AsNoTracking().SingleAsync(t => t.teacher_id == user.linked_id);
			Assert.Equal(DateTime.Today, teacher.work_since);
			Assert.Equal("Гусева", teacher.last_name);
		}

		[Fact]
		public async Task Приём_бухгалтером_даёт_роль_без_преподавателя()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			var result = await service.ApproveWorkAsync(db.Admin, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var user = await context.Users.AsNoTracking().SingleAsync(u => u.user_id == db.Aspirant);
			Assert.Equal(AccountantRole, user.role_id);
			Assert.Null(user.linked_id);
			Assert.Equal(0, await context.Teachers.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Приём_инженером_даёт_роль_без_преподавателя()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(EngineerRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			var result = await service.ApproveWorkAsync(db.Admin, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var user = await context.Users.AsNoTracking().SingleAsync(u => u.user_id == db.Aspirant);
			Assert.Equal(EngineerRole, user.role_id);
			Assert.Null(user.linked_id);
		}

		[Fact]
		public async Task Приём_закрывает_остальные_отклики_соискателя()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var keptVacancy = await VacancyAsync(AccountantRole);
			var otherVacancy = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, keptVacancy);
			var otherApplication = await ApplicationAsync(db.Aspirant, otherVacancy);

			var result = await service.ApproveWorkAsync(db.Admin, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var applications = await context.VacancyApplications.AsNoTracking()
				.OrderBy(a => a.id)
				.ToListAsync();
			Assert.Equal(1, applications[0].status);
			// Автоотклонение — это status 2, но без корзины: заявка остаётся
			// в истории, а не исчезает вместе с ней.
			Assert.Equal(2, applications[1].status);
			Assert.False(applications[1].is_deleted);
		}

		[Fact]
		public async Task Приём_на_работодателя_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			// Роль 12 назначается из /admin/users, воронкой вакансий её
			// получить нельзя — см. решение D-«не нанимать работодателя
			// через вакансию» в части 4Г плана.
			var vacancyId = await VacancyAsync(EmployerRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			var result = await service.ApproveWorkAsync(db.Admin, applicationId);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			var user = await context.Users.AsNoTracking().SingleAsync(u => u.user_id == db.Aspirant);
			Assert.Equal(AspirantRole, user.role_id);
		}

		[Fact]
		public async Task Приём_на_вторую_вакансию_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);
			Assert.True((await service.ApproveWorkAsync(db.Admin, applicationId)).Ok);

			var secondVacancy = await VacancyAsync(AccountantRole);
			var secondApplication = await ApplicationAsync(db.Aspirant, secondVacancy);
			var result = await service.ApproveWorkAsync(db.Admin, secondApplication);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			var user = await context.Users.AsNoTracking().SingleAsync(u => u.user_id == db.Aspirant);
			Assert.Equal(AccountantRole, user.role_id);
		}

		[Fact]
		public async Task Приём_не_плодит_второго_плательщика()
		{
			await db.ResetAsync();

			// Плательщик по этому человеку уже есть — например, его завели
			// вручную до приёма. Повторный приём не должен создавать вторую
			// строку с тем же человеком.
			using (var context = db.NewContext())
			{
				context.PayrollParties.Add(new PayrollParty
				{
					user_id = db.Aspirant,
					teacher_id = null,
					role_id = AccountantRole,
					hire_date = DateTime.Today.AddMonths(-3),
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}

			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			Assert.True((await service.ApproveWorkAsync(db.Admin, applicationId)).Ok);

			using var check = db.NewContext();
			var party = await check.PayrollParties.IgnoreQueryFilters().SingleAsync();
			// Старая строка осталась как была: дату приёма и модель оплаты
			// у плательщика меняет бухгалтер, а не приём на работу.
			Assert.Equal(DateTime.Today.AddMonths(-3), party.hire_date);
		}

		[Fact]
		public async Task Приём_переносит_модель_оплаты_в_плательщика()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			// 2 — почасовая: при приёме это стартовое значение, бухгалтер
			// может поменять, но по умолчанию берётся из заявки.
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId, payModel: 2);

			Assert.True((await service.ApproveWorkAsync(db.Admin, applicationId)).Ok);

			using var context = db.NewContext();
			var party = await context.PayrollParties.AsNoTracking().SingleAsync();
			Assert.Equal(2, party.pay_model);
			Assert.Equal(AccountantRole, party.role_id);
			Assert.Equal(db.Aspirant, party.user_id);
		}

		[Fact]
		public async Task Приём_пишет_в_журнал_того_кто_решил()
		{
			await db.ResetAsync();
			var service = db.Vacancies("employer1");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			Assert.True((await service.ApproveWorkAsync(db.Employer, applicationId)).Ok);

			using var context = db.NewContext();
			var log = await context.AuditLogs.AsNoTracking().SingleAsync(a => a.action == "vacancy.approve");
			// Не соискатель: принял его работодатель, и в журнале должен быть он.
			Assert.Equal(db.Employer, log.user_id);
			Assert.Equal(applicationId.ToString(), log.entity_id);
		}

		[Fact]
		public async Task Приём_не_существующей_заявки_отклоняется()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");

			Assert.False((await service.ApproveWorkAsync(db.Admin, 999999)).Ok);
		}

		#endregion

		#region Отклонение заявки

		[Fact]
		public async Task Отклонение_переносит_заявку_в_корзину()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);

			var result = await service.RejectWorkAsync(db.Admin, applicationId);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			// Заявка остаётся в базе: корзина это is_deleted, а не удаление.
			var application = await context.VacancyApplications.IgnoreQueryFilters().SingleAsync();
			Assert.Equal(2, application.status);
			Assert.True(application.is_deleted);

			var log = await context.AuditLogs.AsNoTracking().SingleAsync(a => a.action == "vacancy.reject");
			Assert.Equal(db.Admin, log.user_id);
		}

		[Fact]
		public async Task Повторное_отклонение_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);
			Assert.True((await service.RejectWorkAsync(db.Admin, applicationId)).Ok);

			var second = await service.RejectWorkAsync(db.Admin, applicationId);

			Assert.False(second.Ok);
			using var context = db.NewContext();
			Assert.Equal(1, await context.AuditLogs.AsNoTracking().CountAsync(a => a.action == "vacancy.reject"));
		}

		[Fact]
		public async Task Принятую_заявку_нельзя_отклонить()
		{
			await db.ResetAsync();
			var service = db.Vacancies("admin");
			var vacancyId = await VacancyAsync(AccountantRole);
			var applicationId = await ApplicationAsync(db.Aspirant, vacancyId);
			Assert.True((await service.ApproveWorkAsync(db.Admin, applicationId)).Ok);

			var result = await service.RejectWorkAsync(db.Admin, applicationId);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			var application = await context.VacancyApplications.AsNoTracking().SingleAsync();
			Assert.Equal(1, application.status);
			Assert.False(application.is_deleted);
		}

		#endregion

		[Fact]
		public void Набор_ролей_рекрутера_совпадает_с_политикой()
		{
			// Страница защищена политикой Recruiting (admin, employer).
			// Если её состав разойдётся с этим массивом, сервис разрешит
			// меньше, чем страница, — или наоборот. Модератор (4) сюда не
			// входит: следит за порядком, а не нанимает (ЧАСТЬ 16).
			Assert.Equal(new[] { 1, 12 }, VacancyService.RecruiterRoleIds);
			Assert.True(VacancyService.CanRecruit(1));
			Assert.True(VacancyService.CanRecruit(12));
			Assert.False(VacancyService.CanRecruit(4));
			Assert.False(VacancyService.CanRecruit(VacancyService.CandidateRoleId));
			Assert.False(VacancyService.CanRecruit(null));
		}
	}
}
