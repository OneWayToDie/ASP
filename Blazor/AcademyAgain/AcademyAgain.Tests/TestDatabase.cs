using AcademyAgain.Helpers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Тестовая БД на LocalDB. Основная база разработки не трогается: строки
	/// подключения разные, и имя базы здесь фиксированное.
	/// Имя можно переопределить переменной окружения ACADEMY_TEST_DB —
	/// это нужно, когда тесты гоняют параллельно в разных сессиях.
	/// </summary>
	public static class TestDatabase
	{
		public const string DefaultName = "PV_521_Tests";

		public static string ConnectionString =>
			$"Server=(localdb)\\MSSQLLocalDB;Database={Name};Trusted_Connection=True;"
			+ "Connect Timeout=60;TrustServerCertificate=True;Encrypt=False";

		public static string Name =>
			Environment.GetEnvironmentVariable("ACADEMY_TEST_DB") is { Length: > 0 } custom
				? custom
				: DefaultName;

		/// <summary>
		/// База-источник справочников. Берётся из appsettings приложения, но
		/// только на чтение: копируется в базу целиком лишь база знаний.
		/// Переопределяется переменной окружения ACADEMY_SOURCE_DB.
		/// </summary>
		public static string SourceConnectionString =>
			Environment.GetEnvironmentVariable("ACADEMY_SOURCE_DB") is { Length: > 0 } custom
				? custom
				: new ConfigurationBuilder()
					.SetBasePath(AppContext.BaseDirectory)
					.AddJsonFile("appsettings.json", optional: false)
					.Build()
					.GetConnectionString("AcademyAgainContext")
				?? throw new InvalidOperationException(
					"Не найдена строка подключения AcademyAgainContext в appsettings.json.");

		public static DbContextOptions<AcademyAgainContext> Options()
			=> new DbContextOptionsBuilder<AcademyAgainContext>()
				.UseSqlServer(ConnectionString)
				.Options;

		/// <summary>
		/// Справочники, которых нет в миграциях: они пришли с импортом
		/// PV_521_Import, и на них завязан CourseSeeder (направления 1-10,
		/// дисциплины 1-38). Без них чистая база не поднимается.
		/// Порядок не важен: внешние ключи на время копирования выключаются.
		/// </summary>
		private static readonly string[] ReferenceTables =
		[
			"Directions",
			"Disciplines",
			"Groups",
			"DaysOFF",
			"Holidays",
			"SessionRules",
			"DisciplinesDirectionsRelation",
			"RequiredDisciplines",
			"CompleteDisciplines",
			"DependentDisciplines",
		];

		/// <summary>
		/// Создаёт базу с нуля, накатывает миграции и переносит справочники.
		/// Дальше базу чистят таблицами, а не пересоздают: миграции на каждый
		/// тест — минуты.
		/// </summary>
		public static async Task CreateAsync()
		{
			await using (var db = new AcademyAgainContext(Options()))
			{
				await db.Database.EnsureDeletedAsync();
				await db.Database.MigrateAsync();
			}

			await CopyReferenceDataAsync();
		}

		/// <summary>
		/// Коллация, которой созданы таблицы тестовой базы. У базы-источника
		/// она другая (кириллическая, 1049), и SqlBulkCopy отказывается
		/// переливать строки при несовпадении.
		/// </summary>
		private const string TargetCollation = "SQL_Latin1_General_CP1_CI_AS";

		private static async Task CopyReferenceDataAsync()
		{
			await using var source = new SqlConnection(SourceConnectionString);
			await source.OpenAsync();

			// KeepIdentity — чтобы id справочников совпали с базой-источником
			// (CourseSeeder жёстко ссылается на направления 1-10 и
			// дисциплины 1-38). CheckConstraints — FK на время копирования
			// выключаются, справочники ссылаются друг на друга в любом порядке.
			using var bulk = new SqlBulkCopy(
				ConnectionString,
				SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.KeepIdentity)
			{
				DestinationTableName = "Directions",
				EnableStreaming = true,
			};

			foreach (var table in ReferenceTables)
			{
				bulk.DestinationTableName = table;
				using var command = new SqlCommand(await SelectWithCollationAsync(source, table), source);
				using var reader = await command.ExecuteReaderAsync();
				await bulk.WriteToServerAsync(reader);
			}
		}

		/// <summary>
		/// Текстовые колонки приводятся к коллации целевой базы прямо в
		/// SELECT: SqlBulkCopy отказывается переливать строки при несовпадении
		/// коллаций, а задать их иначе он не позволяет.
		/// </summary>
		private static async Task<string> SelectWithCollationAsync(SqlConnection source, string table)
		{
			const string sql = @"
SELECT c.name AS ColumnName,
       CASE WHEN t.name IN ('nvarchar', 'nchar') THEN 1 ELSE 0 END AS IsText
FROM sys.columns c
JOIN sys.tables tb ON tb.object_id = c.object_id
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE tb.name = @table
ORDER BY c.column_id";

			await using var command = new SqlCommand(sql, source);
			command.Parameters.AddWithValue("@table", table);

			var columns = new List<string>();
			await using (var reader = await command.ExecuteReaderAsync())
			{
				while (await reader.ReadAsync())
				{
					var name = reader.GetString(0);
					columns.Add(reader.GetInt32(1) == 1
						? $"[{name}] COLLATE {TargetCollation} AS [{name}]"
						: $"[{name}]");
				}
			}

			return $"SELECT {string.Join(", ", columns)} FROM [{table}]";
		}

		/// <summary>
		/// Базовый набор данных, как в Program.cs: без него в тестах не будет
		/// ни ролей, ни демо-пользователей, ни курсов.
		/// </summary>
		public static async Task SeedAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			await AuthStore.SeedAsync(db);
			await SupportSeeder.SeedAsync(db);
			await DemoAccountsSeeder.SeedAsync(db);
			await PraiseSeeder.SeedAsync(db);
			await CourseSeeder.SeedAsync(db);

			await SnapshotCoursesAsync();
			await SnapshotUsersAsync();
		}

		#region Пользователи: снимок и возврат

		private sealed record UserSnapshot(
			int UserId, int RoleId, int Status, int? LinkedId, DateTime? FireDate, string? FireReason,
			string LastName, string FirstName, string? MiddleName, string? Email, string? Contact,
			string? Bio, string? Tagline,
			bool ProfileLocked, string? ProfileLockReason, int? ProfileLockedBy,
			bool Muted, string? MuteReason, int? MutedBy);

		private static List<UserSnapshot> _users = [];

		/// <summary>
		/// Таблица Users не чистится — демо-аккаунты нужны тестам как опора.
		/// Но приём на работу меняет у соискателя роль, статус и linked_id,
		/// увольнение добавляет дату и причину, а контроль пользователей
		/// (ЧАСТЬ 16) — ФИО, контакты и флаги модерации, и без возврата
		/// «преподаватель» из одного теста остался бы соискателем во всех
		/// следующих, а закрытый профиль — закрытым. Поэтому снимок есть,
		/// как и у курсов.
		/// </summary>
		private static async Task SnapshotUsersAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			_users = await db.Users.AsNoTracking()
				.Select(u => new UserSnapshot(
					u.user_id, u.role_id, u.status, u.linked_id, u.fire_date, u.fire_reason,
					u.last_name, u.first_name, u.middle_name, u.email, u.contact,
					u.bio, u.tagline,
					u.profile_locked, u.profile_lock_reason, u.profile_locked_by,
					u.muted, u.mute_reason, u.muted_by))
				.ToListAsync();
		}

		private static async Task RestoreUsersAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			var users = await db.Users.ToListAsync();

			foreach (var user in users)
			{
				var saved = _users.FirstOrDefault(u => u.UserId == user.user_id);
				if (saved is null)
				{
					continue;
				}

				user.role_id = saved.RoleId;
				user.status = saved.Status;
				user.linked_id = saved.LinkedId;
				user.fire_date = saved.FireDate;
				user.fire_reason = saved.FireReason;
				user.last_name = saved.LastName;
				user.first_name = saved.FirstName;
				user.middle_name = saved.MiddleName;
				user.email = saved.Email;
				user.contact = saved.Contact;
				user.bio = saved.Bio;
				user.tagline = saved.Tagline;
				user.profile_locked = saved.ProfileLocked;
				user.profile_lock_reason = saved.ProfileLockReason;
				user.profile_locked_by = saved.ProfileLockedBy;
				user.muted = saved.Muted;
				user.mute_reason = saved.MuteReason;
				user.muted_by = saved.MutedBy;
			}

			await db.SaveChangesAsync();
		}

		#endregion

		#region Курсы: снимок и возврат

		private sealed record CourseSnapshot(int CourseId, string Name, int DirectionId, decimal Price);

		private sealed record LinkSnapshot(int CourseId, int DisciplineId, bool IsDeleted);

		private static List<CourseSnapshot> _courses = [];
		private static List<LinkSnapshot> _links = [];

		/// <summary>
		/// Курсы и их состав — единственные справочники, которые тесты
		/// меняют, а сид повторно их не наполняет. Поэтому состояние после
		/// сида сохраняется и возвращается перед каждым тестом: иначе правка
		/// цены в одном тесте ломает все следующие.
		/// </summary>
		private static async Task SnapshotCoursesAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			_courses = await db.Courses.AsNoTracking()
				.Select(c => new CourseSnapshot(c.course_id, c.name, c.direction_id, c.price))
				.ToListAsync();
			_links = await db.CourseDisciplines.AsNoTracking()
				.Select(l => new LinkSnapshot(l.course_id, l.discipline_id, l.is_deleted))
				.ToListAsync();
		}

		private static async Task RestoreCoursesAsync()
		{
			await using var db = new AcademyAgainContext(Options());

			var courses = await db.Courses.ToListAsync();
			var links = await db.CourseDisciplines.IgnoreQueryFilters().ToListAsync();

			foreach (var course in courses)
			{
				var saved = _courses.FirstOrDefault(c => c.CourseId == course.course_id);
				if (saved is null)
				{
					continue;
				}
				course.name = saved.Name;
				course.direction_id = saved.DirectionId;
				course.price = saved.Price;
			}

			foreach (var link in links)
			{
				var saved = _links.FirstOrDefault(l => l.CourseId == link.course_id && l.DisciplineId == link.discipline_id);
				if (saved is not null)
				{
					link.is_deleted = saved.IsDeleted;
				}
			}

			await db.SaveChangesAsync();
		}

		#endregion

		/// <summary>
		/// Чистит таблицы, в которые пишут тесты. Порядок важен: сначала
		/// зависимые строки, потом родительские, иначе FK не даст удалить.
		/// Справочники (Roles, Directions, Disciplines, Groups, Courses) и
		/// демо-пользователи остаются: тесты считают на них опорные значения.
		/// </summary>
		private static readonly string[] WipeOrder =
		[
			"SiteVisits",
			"MetricSettings",
			"HomeworkFiles",
			"HomeworkSubmissions",
			"Homeworks",
			"StudentPayments",
			"StudentInvoices",
			"AuditLogs",
			"PayrollDebts",
			"PayrollCorrections",
			"BankPayments",
			"Salary",
			"PayPeriods",
			"PayrollParty",
			"Schedule",
			"VacancyApplications",
			"CandidateRequests",
			"Vacancies",
			"AdmissionRequests",
			"AdCampaigns",
			"SeoMetas",
			"TeachersDisciplinesRelation",
			"TeachersGroupsRelation",
			"Teachers",
			"Students",
		];

		public static async Task ResetAsync()
		{
			await using (var db = new AcademyAgainContext(Options()))
			{
				foreach (var table in WipeOrder)
				{
					// Имена таблиц — из константы выше, не из пользовательского
					// ввода, поэтому подстановка в SQL здесь безопасна.
#pragma warning disable EF1002
					await db.Database.ExecuteSqlRawAsync($"DELETE FROM [{table}]");
#pragma warning restore EF1002
				}
			}

			await RestoreCoursesAsync();
			await RestoreUsersAsync();
			await ClearOrgSettingsAsync();
			await ReseedSeoAsync();
		}

		/// <summary>
		/// Мета-теги страниц вытираются вместе с таблицей, поэтому после
		/// каждого теста возвращаются значения по умолчанию — иначе тест,
		/// изменивший заголовок, оставил бы его всем следующим.
		/// </summary>
		private static async Task ReseedSeoAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			await SeoSeeder.SeedAsync(db);
		}

		/// <summary>
		/// Реквизиты сидятся пустыми и заполняются бухгалтером, поэтому
		/// каждый тест должен видеть их незаполненными.
		/// </summary>
		private static async Task ClearOrgSettingsAsync()
		{
			await using var db = new AcademyAgainContext(Options());
			var settings = await db.OrgSettings.ToListAsync();

			foreach (var row in settings)
			{
				row.inn = null;
				row.kpp = null;
				row.ogrn = null;
				row.bank_name = null;
				row.account = null;
				row.bik = null;
				row.address = null;
				row.email = null;
				row.phone = null;
			}

			await db.SaveChangesAsync();
		}
	}

	/// <summary>
	/// Фабрика контекстов для сервисов. Сервисы получают
	/// IDbContextFactory, поэтому тестам нужна именно она, а не один контекст.
	/// </summary>
	public sealed class TestContextFactory(DbContextOptions<AcademyAgainContext> options)
		: IDbContextFactory<AcademyAgainContext>
	{
		public AcademyAgainContext CreateDbContext() => new(options);

		public Task<AcademyAgainContext> CreateDbContextAsync()
			=> Task.FromResult(new AcademyAgainContext(options));
	}
}
