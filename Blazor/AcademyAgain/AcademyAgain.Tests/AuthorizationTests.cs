using System.Net;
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
		[InlineData("/admin/users", "moderator1")]
		[InlineData("/admin/payroll", "accountant1")]
		[InlineData("/admin/payroll", "employer1")]
		[InlineData("/admin/student-payments", "accountant1")]
		[InlineData("/accountant", "accountant1")]
		[InlineData("/employer", "employer1")]
		[InlineData("/employer/substitutions", "employer1")]
		[InlineData("/admin/candidates", "employer1")]
		[InlineData("/admin/vacancies", "moderator1")]
		[InlineData("/admin/database", "admin")]
		[InlineData("/marketing", "marketing1")]
		[InlineData("/tutor", "tutor1")]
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
		public async Task Чужая_роль_получает_403(string path, string username)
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

		/// <summary>Кабинет роли: вход ведёт на свой экран, а не на общий /.</summary>
		[Theory]
		[InlineData("employer1", "/employer")]
		[InlineData("accountant1", "/accountant")]
		[InlineData("aspirant1", "/aspirant")]
		[InlineData("student1", "/student")]
		[InlineData("teacher1", "/teacher")]
		[InlineData("engineer1", "/engineer")]
		[InlineData("marketing1", "/marketing")]
		[InlineData("tutor1", "/tutor")]
		public async Task Вход_ведёт_на_свой_кабинет(string username, string expected)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, username, "/");

			// Роль 6 не должна видеть внутренний дашборд на /: её уводит
			// на свой кабинет, иначе соискатель получил бы чужую сводку.
			Assert.Equal(HttpStatusCode.Found, code);
			Assert.EndsWith(expected, location);
		}

		[Fact]
		public async Task Админ_остаётся_на_внутреннем_дашборде()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();

			var (code, location) = await GetAsync(factory, "admin", "/");

			Assert.Equal(HttpStatusCode.OK, code);
			Assert.Null(location);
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
