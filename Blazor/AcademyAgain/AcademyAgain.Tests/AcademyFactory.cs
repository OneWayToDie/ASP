using System.Security.Claims;
using System.Text.Encodings.Web;
using AcademyAgain.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Тестовый хост приложения. Строка подключения подменяется на тестовую
	/// базу: иначе блок миграций в Program.cs отработал бы по рабочей базе
	/// PV_521_Import. Подмена идёт переменной окружения, потому что
	/// CreateBuilder читает конфигурацию раньше, чем к фабрике применяются
	/// её собственные настройки, и иначе подмена была бы слишком поздно.
	/// </summary>
	/// внутренний, а не public: Program тоже internal, и public-наследник
	/// от internal-базы не компилируется.
	internal sealed class AcademyFactory : WebApplicationFactory<Program>
	{
		public const string TestUserHeader = "X-Test-User";

		public AcademyFactory()
		{
			Environment.SetEnvironmentVariable(
				"ConnectionStrings__AcademyAgainContext",
				TestDatabase.ConnectionString);
		}

		protected override void ConfigureWebHost(IWebHostBuilder builder)
		{
			builder.UseEnvironment("Development");
			builder.ConfigureTestServices(services =>
			{
				// Тестовая схема вместо cookie: логином рулит заголовок,
				// иначе каждому запросу пришлось бы заводить сессию.
				services.AddAuthentication(TestAuthHandler.SchemeName)
					.AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);
			});
		}

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
			Environment.SetEnvironmentVariable("ConnectionStrings__AcademyAgainContext", null);
		}

		/// <summary>Клиент без следования редиректам: иначе 302 не различить.</summary>
		public HttpClient ClientFor(string? username)
		{
			var client = CreateClient(new WebApplicationFactoryClientOptions
			{
				BaseAddress = new Uri("https://localhost"),
				AllowAutoRedirect = false,
				HandleCookies = true
			});

			if (username is not null)
			{
				client.DefaultRequestHeaders.Add(TestUserHeader, username);
			}

			return client;
		}
	}

	/// <summary>Аутентификация по заголовку X-Test-User: роль берётся из БД.</summary>
	public sealed class TestAuthHandler(
		IOptionsMonitor<AuthenticationSchemeOptions> options,
		ILoggerFactory logger,
		UrlEncoder encoder,
		IDbContextFactory<AcademyAgainContext> dbFactory)
		: AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
	{
		public const string SchemeName = "Test";

		protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
		{
			if (!Request.Headers.TryGetValue(AcademyFactory.TestUserHeader, out var header))
			{
				return AuthenticateResult.NoResult();
			}

			var username = header.ToString();
			if (string.IsNullOrWhiteSpace(username))
			{
				return AuthenticateResult.NoResult();
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var user = await db.Users.AsNoTracking()
				.Where(u => u.username == username)
				.Select(u => new { u.username, u.role_id })
				.FirstOrDefaultAsync();
			if (user is null)
			{
				// Неизвестный логин — аноним, а не ошибка авторизации: так
				// тест на «чужую роль» не отличался бы от теста на мусор.
				return AuthenticateResult.NoResult();
			}

			// Политики в Program.cs требуют РОЛЬ ПО ИМЕНИ, а не role_id,
			// поэтому в claim кладётся role_name.
			var roleName = await db.Roles.AsNoTracking()
				.Where(r => r.role_id == user.role_id)
				.Select(r => r.role_name)
				.FirstOrDefaultAsync();

			var claims = new List<Claim>
			{
				new(ClaimTypes.Name, user.username),
				new(ClaimTypes.NameIdentifier, user.username),
			};
			if (roleName is not null)
			{
				claims.Add(new Claim(ClaimTypes.Role, roleName));
			}

			var identity = new ClaimsIdentity(claims, SchemeName);
			return AuthenticateResult.Success(new AuthenticationTicket(
				new ClaimsPrincipal(identity), SchemeName));
		}

		protected override Task HandleChallengeAsync(AuthenticationProperties properties)
		{
			// Как у cookie-обработчика: не выдаём 401, а уводим на вход —
			// именно это поведение проверяют тесты редиректов.
			Response.StatusCode = StatusCodes.Status302Found;
			Response.Headers.Location = "/login";
			return Task.CompletedTask;
		}
	}
}
