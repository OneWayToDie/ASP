using System.Net;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Права доступа к страницам: кейсы 6.3 и 6.3б. Проверяется не состав
	/// политики, а то, что страница реально отдаётся своей роли и не отдаётся
	/// чужой: ошибка в политике иначе всплыла бы только в браузере.
	/// </summary>
	[Collection("db")]
	public sealed class AuthorizationTests(DatabaseFixture db) : IClassFixture<AcademyFactory>
	{
		private static async Task<(HttpStatusCode Code, string? Location)> GetAsync(
			AcademyFactory factory, string? username, string path)
		{
			using var client = factory.ClientFor(username);
			using var response = await client.GetAsync(path);
			return (response.StatusCode, response.Headers.Location?.ToString());
		}

		/// <summary>Страница, которая роли положена, открывается.</summary>
		[Theory]
		[InlineData("/admin/users", "admin")]
		[InlineData("/admin/payroll", "accountant1")]
		[InlineData("/admin/payroll", "employer1")]
		[InlineData("/admin/student-payments", "accountant1")]
		[InlineData("/accountant", "accountant1")]
		[InlineData("/employer", "employer1")]
		[InlineData("/employer/substitutions", "employer1")]
		[InlineData("/admin/candidates", "employer1")]
		[InlineData("/admin/vacancies", "employer1")]
		[InlineData("/admin/database", "admin")]
		[InlineData("/marketing", "marketing1")]
		// ЧАСТЬ 17: маркетинг ведёт рекламу, мету и новости.
		[InlineData("/marketing/seo", "marketing1")]
		[InlineData("/marketing/campaigns/edit", "marketing1")]
		[InlineData("/admin/news", "marketing1")]
		[InlineData("/tutor", "tutor1")]
		// ЧАСТЬ 16: контроль пользователей и остаток модерации — модератору.
		[InlineData("/moderation/users", "admin")]
		[InlineData("/moderation/users", "moderator1")]
		[InlineData("/admin/news", "moderator1")]
		[InlineData("/admin/audit", "moderator1")]
		public async Task Своя_роль_открывает_страницу(string path, string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, path);

			Assert.Equal(HttpStatusCode.OK, code);
		}

		/// <summary>Анонимного уводит на вход, а не отдаёт страницу.</summary>
		[Theory]
		[InlineData("/admin/users")]
		[InlineData("/admin/payroll")]
		[InlineData("/admin/candidates")]
		[InlineData("/employer")]
		[InlineData("/admin/student-payments")]
		[InlineData("/admin/database")]
		[InlineData("/moderation/users")]
		[InlineData("/marketing/seo")]
		[InlineData("/marketing/campaigns/edit")]
		public async Task Анонимный_уходит_на_вход(string path)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, null, path);

			Assert.Equal(HttpStatusCode.Found, code);
			Assert.Equal("/login", location);
		}

		[Fact]
		public async Task Неизвестный_логин_считается_анонимом()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, "no_such_user", "/admin/users");

			// Иначе тест «чужой роли» проходил бы и на пустом заголовке.
			Assert.Equal(HttpStatusCode.Found, code);
			Assert.Equal("/login", location);
		}

		/// <summary>IsStaff / ManageData: свой админский экран у админа.</summary>
		[Theory]
		[InlineData("/admin/users", "student1")]
		[InlineData("/admin/users", "teacher1")]
		[InlineData("/admin/users", "accountant1")]
		[InlineData("/admin/audit", "accountant1")]
		[InlineData("/admin/audit", "employer1")]
		[InlineData("/admin/trash", "employer1")]
		[InlineData("/admin/database", "moderator1")]
		[InlineData("/admin/database", "employer1")]
		// Маркетинг не нанимает: заявки на вакансии остаются работодателю.
		[InlineData("/admin/candidates", "marketing1")]
		public async Task Чужая_роль_получает_403(string path, string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, path);

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

		/// <summary>
		/// ЧАСТЬ 16: сузили роль модератора — он больше не получает
		/// админские, кадровые, финансовые и учебные экраны. Рядом
		/// проверка, что студент не залезает в контроль пользователей.
		/// </summary>
		[Theory]
		[InlineData("/admin/users", "moderator1")]
		[InlineData("/admin/vacancies", "moderator1")]
		[InlineData("/admin/candidates", "moderator1")]
		[InlineData("/directions", "moderator1")]
		[InlineData("/students", "moderator1")]
		[InlineData("/admin/payroll", "moderator1")]
		[InlineData("/reports/teacher-load", "moderator1")]
		[InlineData("/admin/semesters", "moderator1")]
		[InlineData("/moderation/users", "student1")]
		[InlineData("/moderation/users", "teacher1")]
		public async Task Модератор_не_получает_чужие_экраны(string path, string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, path);

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

		/// <summary>Вакансиями управляет Recruiting, а не всякий внутри.</summary>
		[Theory]
		[InlineData("/admin/vacancies", "student1")]
		[InlineData("/admin/vacancies", "aspirant1")]
		[InlineData("/admin/vacancies", "accountant1")]
		[InlineData("/admin/vacancies/create", "aspirant1")]
		[InlineData("/admin/candidates", "student1")]
		[InlineData("/admin/candidates", "accountant1")]
		public async Task Соискатель_и_бухгалтер_не_управляют_вакансиями(string path, string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, path);

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

		/// <summary>
		/// FinanceAdmin: бухгалтер видит зарплату и оплату обучения, но не
		/// пользователей, аудит и корзину. Это решение D6.
		/// </summary>
		[Theory]
		[InlineData("/admin/users")]
		[InlineData("/admin/audit")]
		[InlineData("/admin/trash")]
		public async Task Бухгалтер_не_видит_админские_экраны(string path)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, "accountant1", path);

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

		/// <summary>
		/// EmployerOps: кабинет работодателя закрыт от бухгалтера, а
		/// ManageData (пользователи, аудит, база, корзина) — от него самого.
		/// </summary>
		[Fact]
		public async Task EmployerOps_не_для_бухгалтера()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			foreach (var path in new[] { "/employer", "/employer/substitutions" })
			{
				var (code, _) = await GetAsync(factory, "accountant1", path);
				Assert.Equal(HttpStatusCode.Forbidden, code);
			}
		}

		/// <summary>
		/// Работодатель не получает прав создавать и удалять занятия:
		/// политика Teaching его не включает, доступ к вакансиям не должен
		/// это исправлять.
		/// </summary>
		[Theory]
		[InlineData("/schedules")]
		[InlineData("/schedules/create")]
		[InlineData("/schedules/delete")]
		[InlineData("/groups")]
		[InlineData("/grades")]
		[InlineData("/attendances/create")]
		public async Task Работодатель_не_управляет_занятиями(string path)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, "employer1", path);

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

        [Theory]
        [InlineData("/schedules")]
        [InlineData("/schedules/create")]
        [InlineData("/grades")]
        public async Task Преподаватель_управляет_занятиями(string path)
        {
            await db.ResetAsync();
            using var factory = new AcademyFactory();

            var (code, _) = await GetAsync(factory, "teacher1", path);

            Assert.Equal(HttpStatusCode.OK, code);
        }

        /// <summary>
        /// Часть Б: окна учебного процесса открыты студенту в режиме
        /// просмотра. student1 без карточки — пустое состояние, но страница
        /// отдаётся, а не падает 403.
        /// </summary>
        [Theory]
        [InlineData("/students")]
        [InlineData("/groups")]
        [InlineData("/attendances")]
        [InlineData("/grades")]
        [InlineData("/exams")]
        [InlineData("/journal")]
        [InlineData("/session/vedomost")]
        public async Task Студент_открывает_окна_учебного_процесса(string path)
        {
            await db.ResetAsync();
            using var factory = new AcademyFactory();

            var (code, _) = await GetAsync(factory, "student1", path);

            Assert.Equal(HttpStatusCode.OK, code);
        }

        /// <summary>
        /// Запись остаётся у Teaching-ролей: кнопки «Создать»/«Массово»
        /// скрыты, но и прямой запрос страницы записи студенту не отдаётся.
        /// </summary>
        [Theory]
        [InlineData("/students/create")]
        [InlineData("/groups/edit")]
        [InlineData("/grades/create")]
        [InlineData("/grades/edit")]
        [InlineData("/attendances/bulk")]
        [InlineData("/exams/delete")]
        [InlineData("/schedules")]
        public async Task Студент_не_пишет_в_учебном_процессе(string path)
        {
            await db.ResetAsync();
            using var factory = new AcademyFactory();

            var (code, _) = await GetAsync(factory, "student1", path);

            Assert.Equal(HttpStatusCode.Forbidden, code);
        }

        /// <summary>
        /// Смена политики Teaching -> StudyProcessView не закрыла окна
        /// преподавателю и админу.
        /// </summary>
        [Theory]
        [InlineData("/students")]
        [InlineData("/groups")]
        [InlineData("/attendances")]
        [InlineData("/exams")]
        [InlineData("/journal")]
        [InlineData("/session/vedomost")]
        public async Task Преподаватель_открывает_окна_учебного_процесса(string path)
        {
            await db.ResetAsync();
            using var factory = new AcademyFactory();

            var (code, _) = await GetAsync(factory, "teacher1", path);

            Assert.Equal(HttpStatusCode.OK, code);
        }

        /// <summary>
        /// Серверное зажатие на группу: студент видит только свою группу —
        /// ни списка студентов, ни списка групп, ни выбора группы в журнале.
        /// Подмена query извне не поможет: фильтр применяется на сервере.
        /// </summary>
        [Fact]
        public async Task Студент_видит_только_свою_группу()
        {
            await db.ResetAsync();
            var seed = await SeedScopeAsync();

            using var factory = new AcademyFactory();
            using var client = factory.ClientFor("student1");

            // Кириллица в отданном HTML кодируется сущностями (&#x41F;...),
            // поэтому тело декодируется до проверок на вхождение.
            var studentsHtml = WebUtility.HtmlDecode(await client.GetStringAsync("/students"));
            Assert.Contains(seed.OwnStudentName, studentsHtml);
            Assert.DoesNotContain(seed.ForeignStudentName, studentsHtml);
            Assert.Contains(seed.OwnGroupLabel, studentsHtml);
            Assert.DoesNotContain(seed.ForeignGroupLabel, studentsHtml);

            var groupsHtml = WebUtility.HtmlDecode(await client.GetStringAsync("/groups"));
            Assert.Contains(seed.OwnGroupLabel, groupsHtml);
            Assert.DoesNotContain(seed.ForeignGroupLabel, groupsHtml);

            var journalHtml = WebUtility.HtmlDecode(await client.GetStringAsync("/journal"));
            Assert.DoesNotContain(seed.ForeignGroupLabel, journalHtml);
        }

        /// <summary>
        /// Прямые ссылки зажаты: свой профиль и своя группа открываются,
        /// чужие уводят на notfound — не отдают 403 (роль проходит) и не
        /// показывают чужие данные.
        /// </summary>
        [Fact]
        public async Task Прямые_ссылки_зажаты_на_группу()
        {
            await db.ResetAsync();
            var seed = await SeedScopeAsync();

            using var factory = new AcademyFactory();
            using var client = factory.ClientFor("student1");

            var ownProfile = await client.GetAsync($"/students/details?stud_id={seed.OwnStudentId}");
            Assert.Equal(HttpStatusCode.OK, ownProfile.StatusCode);

            using var foreignProfile = await client.GetAsync($"/students/details?stud_id={seed.ForeignStudentId}");
            Assert.Equal(HttpStatusCode.Found, foreignProfile.StatusCode);
            Assert.EndsWith("notfound", foreignProfile.Headers.Location?.ToString());

            var ownGroup = await client.GetAsync($"/groups/details?group_id={seed.OwnGroupId}");
            Assert.Equal(HttpStatusCode.OK, ownGroup.StatusCode);

            using var foreignGroup = await client.GetAsync($"/groups/details?group_id={seed.ForeignGroupId}");
            Assert.Equal(HttpStatusCode.Found, foreignGroup.StatusCode);
            Assert.EndsWith("notfound", foreignGroup.Headers.Location?.ToString());
        }

        /// <summary>
        /// Два студента в разных группах: student1 привязан к своей.
        /// Названия групп берутся разные и не вложенные в друг друга,
        /// иначе проверка «чужого не видно» ложилась бы на подстроку.
        /// </summary>
        private async Task<ScopeSeed> SeedScopeAsync()
        {
            await using var context = db.NewContext();

            static string Label(Group g)
                => string.IsNullOrWhiteSpace(g.group_name) ? $"№{g.group_id}" : g.group_name;

            var labels = (await context.Groups.AsNoTracking()
                    .OrderBy(g => g.group_id)
                    .Take(30)
                    .ToListAsync())
                .Select(g => (Group: g, Label: Label(g)))
                .GroupBy(x => x.Label)
                .Select(g => g.First())
                .ToList();

            var pair = labels
                .SelectMany(own => labels
                    .Where(foreign => foreign.Group.group_id != own.Group.group_id
                        && !own.Label.Contains(foreign.Label)
                        && !foreign.Label.Contains(own.Label))
                    .Select(foreign => (Own: own, Foreign: foreign)))
                .FirstOrDefault();

            Assert.True(pair.Own.Group is not null, "В справочнике групп нет двух подходящих названий.");

            const string ownStudentName = "Своегруппников";
            const string foreignStudentName = "Чужоявленов";

            var ownStudent = new Student
            {
                last_name = ownStudentName,
                first_name = "Студент",
                middle_name = "Тестовый",
                birth_date = new DateTime(2000, 1, 1),
                group = pair.Own.Group.group_id,
                filled_by_self = true,
                is_deleted = false
            };
            var foreignStudent = new Student
            {
                last_name = foreignStudentName,
                first_name = "Студент",
                middle_name = "Чужой",
                birth_date = new DateTime(2000, 2, 2),
                group = pair.Foreign.Group.group_id,
                filled_by_self = false,
                is_deleted = false
            };
            context.Students.AddRange(ownStudent, foreignStudent);
            await context.SaveChangesAsync();

            var user = await context.Users.SingleAsync(u => u.username == "student1");
            user.linked_id = ownStudent.stud_id;
            await context.SaveChangesAsync();

            return new ScopeSeed(
                ownStudent.stud_id, foreignStudent.stud_id,
                pair.Own.Group.group_id, pair.Foreign.Group.group_id,
                pair.Own.Label, pair.Foreign.Label,
                ownStudentName, foreignStudentName);
        }

        private sealed record ScopeSeed(
            int OwnStudentId, int ForeignStudentId,
            int OwnGroupId, int ForeignGroupId,
            string OwnGroupLabel, string ForeignGroupLabel,
            string OwnStudentName, string ForeignStudentName);


		/// <summary>
		/// Корень: общая лендинг-страница для всех ролей. Ни одна роль
		/// не должна уходить с "/" в свой кабинет — раньше Home.razor
		/// делал это по role_id, и «Панель» вела в кабинет.
		/// </summary>
		[Theory]
		[InlineData("employer1")]
		[InlineData("accountant1")]
		[InlineData("aspirant1")]
		[InlineData("student1")]
		[InlineData("teacher1")]
		[InlineData("engineer1")]
		[InlineData("marketing1")]
		[InlineData("tutor1")]
		[InlineData("admin")]
		[InlineData("moderator1")]
		public async Task Корень_показывает_лендинг_всем_ролям(string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, username, "/");

			Assert.Equal(HttpStatusCode.OK, code);
			Assert.Null(location);
		}

		/// <summary>
		/// Контент корня — лендинг, а не дашборд и не кабинет:
		/// заголовок дашборда раньше жил именно на "/".
		/// </summary>
		[Fact]
		public async Task Корень_показывает_лендинг_а_не_дашборд()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			using var client = factory.ClientFor("student1");
			var html = WebUtility.HtmlDecode(await client.GetStringAsync("/"));

			Assert.Contains("Учитесь у преподавателей", html);
			Assert.DoesNotContain("Панель управления", html);
		}

		/// <summary>Дашборд переехал на /dashboard: его открывает только ManageData.</summary>
		[Theory]
		[InlineData("admin")]
		[InlineData("moderator1")]
		public async Task Дашборд_открывается_admin_и_moderator(string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, "/dashboard");

			Assert.Equal(HttpStatusCode.OK, code);
		}

		/// <summary>Дашборд — внутренний экран admin/moderator, остальным 403.</summary>
		[Theory]
		[InlineData("student1")]
		[InlineData("teacher1")]
		[InlineData("accountant1")]
		[InlineData("employer1")]
		[InlineData("support1")]
		public async Task Дашборд_закрыт_для_чужих_ролей(string username)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, _) = await GetAsync(factory, username, "/dashboard");

			Assert.Equal(HttpStatusCode.Forbidden, code);
		}

		/// <summary>Дашборд анониму недоступен, как и любая защищённая страница.</summary>
		[Fact]
		public async Task Аноним_уходит_с_дашборда_на_вход()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, null, "/dashboard");

			Assert.Equal(HttpStatusCode.Found, code);
			Assert.Equal("/login", location);
		}

		/// <summary>
		/// Тестовый хост обязан быть подключён к тестовой базе. Блок
		/// миграций в Program.cs отрабатывает по строке подключения из
		/// конфигурации, и без этой проверки тесты молча били бы по рабочей
		/// базе PV_521_Import.
		/// </summary>
		[Fact]
		public void Тестовый_хост_подключён_к_тестовой_базе()
		{
			using var factory = new AcademyFactory();
			using var scope = factory.Services.CreateScope();

			var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AcademyAgainContext>>();
			using var context = dbFactory.CreateDbContext();
			var connection = context.Database.GetConnectionString();

			Assert.NotNull(connection);
			Assert.Contains(TestDatabase.Name, connection);
			Assert.DoesNotContain("PV_521_Import", connection);
		}
	}
}
