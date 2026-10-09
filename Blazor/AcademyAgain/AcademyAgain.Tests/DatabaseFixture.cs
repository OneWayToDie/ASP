using AcademyAgain.Helpers;
using AcademyAgain.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Фикстура на весь прогон: база создаётся и сидится один раз, а перед
	/// каждым тестом чистится. Создавать базу на каждый тест слишком медленно
	/// (миграции), а полагаться на уникальные id тесты не могут: айдишники
	/// после чистки продолжаются.
	/// </summary>
	public sealed class DatabaseFixture : IAsyncLifetime
	{
		public DbContextOptions<AcademyAgainContext> Options { get; } = TestDatabase.Options();

		public IDbContextFactory<AcademyAgainContext> Factory { get; private set; } = default!;

		public async Task InitializeAsync()
		{
			await TestDatabase.CreateAsync();
			await TestDatabase.SeedAsync();
			Factory = new TestContextFactory(Options);
		}

		public Task DisposeAsync() => Task.CompletedTask;

		public AcademyAgainContext NewContext() => new(Options);

		/// <summary>Готовит базу к следующему тесту.</summary>
		public Task ResetAsync() => TestDatabase.ResetAsync();

		/// <summary>
		/// Настоящий CurrentUser, которому подставлен логин: claim Username ->
		/// БД. Так тесты идут по тому же пути, что и приложение, только без
		/// поднятия конвейера авторизации.
		/// </summary>
		public CurrentUser CurrentUserFor(string username)
			=> new(Factory, new FakeAuthState(username));

		public AuditLogger AuditFor(string username) => new(CurrentUserFor(username));

		public VacancyService Vacancies(string username)
			=> new(Factory, AuditFor(username));

		/// <summary>Контроль пользователей (ЧАСТЬ 16).</summary>
		public ModerationService Moderations(string username)
			=> new(Factory, AuditFor(username));

		/// <summary>Реклама и мета-теги (ЧАСТЬ 17).</summary>
		public MarketingService Marketing(string username)
			=> new(Factory, AuditFor(username));

		public StudentPaymentService Payments(string username)
		{
			var user = CurrentUserFor(username);
			return new StudentPaymentService(Factory, new AuditLogger(user), user);
		}

		public StudentCardService Cards(string username)
		{
			var user = CurrentUserFor(username);
			return new StudentCardService(Factory, new AuditLogger(user), user);
		}

		/// <summary>
		/// Домашние работы: сервису нужен StudyScopeService с тем же
		/// AuthenticationStateProvider, что и CurrentUser, иначе студент
		/// «не студент» и сдать не может.
		/// </summary>
		public HomeworkService Homeworks(string username)
		{
			var auth = new FakeAuthState(username);
			var user = new CurrentUser(Factory, auth);
			return new HomeworkService(Factory, new AuditLogger(user), user,
				new StudyScopeService(Factory, auth));
		}

		public PayrollService Payroll(string username)
			=> new(Factory, AuditFor(username), CurrentUserFor(username));

		/// <summary>
		/// Увольнение ходит в расчёт за доплатой, поэтому нужен настоящий
		/// PayrollService с тем же AuditLogger: начисление пишет в журнал
		/// от имени того, кто увольняет.
		/// </summary>
		public DismissalService Dismissals(string username)
		{
			var current = CurrentUserFor(username);
			var audit = new AuditLogger(current);
			return new DismissalService(Factory, new PayrollService(Factory, audit, current), audit);
		}

		/// <summary>user_id по логину. Ноль, если пользователя нет.</summary>
		public int UserId(string username)
		{
			using var db = new AcademyAgainContext(Options);
			return db.Users.AsNoTracking()
				.Where(u => u.username == username)
				.Select(u => u.user_id)
				.FirstOrDefault();
		}

		/// <summary>Тестовые аккаунты из DemoAccountsSeeder.</summary>
		public int Admin => UserId("admin");

		public int Student => UserId("student1");

		/// <summary>Соискатель: роль 6, единственная, кто откликается на вакансии.</summary>
		public int Aspirant => UserId("aspirant1");

		public int Accountant => UserId("accountant1");

		public int Employer => UserId("employer1");

		public int Moderator => UserId("moderator1");

		/// <summary>id курса по названию.</summary>
		public int CourseId(string name)
		{
			using var db = new AcademyAgainContext(Options);
			return db.Courses.AsNoTracking()
				.Where(c => c.name == name)
				.Select(c => c.course_id)
				.FirstOrDefault();
		}
	}

	[CollectionDefinition("db")]
	public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>;

	/// <summary>
	/// Отдаёт одного пользователя по имени логина из заголовка X-Test-User.
	/// Нужен и сервисным тестам (через CurrentUser), и HTTP-тестам
	/// (вместо cookie-аутентификации).
	/// </summary>
	public sealed class FakeAuthState(string? username = null) : AuthenticationStateProvider
	{
		public static FakeAuthState ForHeader(string? username) => new(username);

		public static FakeAuthState Anonymous() => new(null);

		public override Task<AuthenticationState> GetAuthenticationStateAsync()
		{
			var claims = string.IsNullOrWhiteSpace(username)
				? Array.Empty<Claim>()
				: [new Claim(ClaimTypes.Name, username)];

			return Task.FromResult(new AuthenticationState(
				new ClaimsPrincipal(new ClaimsIdentity(claims, username is null ? null : "test"))));
		}
	}
}
