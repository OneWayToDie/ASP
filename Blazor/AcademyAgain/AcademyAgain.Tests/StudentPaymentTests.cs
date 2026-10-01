using AcademyAgain.Helpers;
using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Кейсы 6.3в: оплата обучения. Перенесены из приёмочного прогона,
	/// которым закрывался чекпоинт 6.
	/// </summary>
	[Collection("db")]
	public sealed class StudentPaymentTests(DatabaseFixture db)
	{
		private const string CsharpCourse = "C# и разработка приложений на .NET";
		private const string WebCourse = "Веб-разработка на ASP.NET и фронтенд";

		/// <summary>Правило цены из CourseSeeder: 250 ₽ за час, округление до 1000.</summary>
		private static decimal PriceFor(int hours)
			=> decimal.Ceiling(hours * 250m / 1000m) * 1000m;

		private int CsharpId => db.CourseId(CsharpCourse);
		private int WebId => db.CourseId(WebCourse);

		[Fact]
		public async Task Сид_заполняет_курсы_состав_часы_и_цены()
		{
			await db.ResetAsync();

			using var context = db.NewContext();

			Assert.Equal(15, await context.Courses.AsNoTracking().CountAsync());
			Assert.Equal(90, await context.CourseDisciplines.AsNoTracking().CountAsync());
			Assert.Equal(37, await context.CourseDisciplines.AsNoTracking()
				.Select(l => l.discipline_id).Distinct().CountAsync());

			var lessons = await context.Disciplines.AsNoTracking()
				.ToDictionaryAsync(d => d.discipline_id, d => d.number_of_lessons);

			var courses = await context.Courses.AsNoTracking()
				.OrderBy(c => c.course_id)
				.ToListAsync();

			foreach (var course in courses)
			{
				var links = await context.CourseDisciplines.AsNoTracking()
					.Where(l => l.course_id == course.course_id)
					.ToListAsync();
				Assert.NotEmpty(links);

				// Цена не задаётся руками, а считается по часам: иначе сид
				// разъехался бы с составом курса при первой правке.
				var hours = links.Sum(l => lessons[l.discipline_id]);
				Assert.Equal(PriceFor(hours), course.price);
			}

			Assert.Equal(98, await HoursAsync(CsharpId));
			Assert.Equal(25000m, await PriceAsync(CsharpId));
			Assert.Equal(102, await HoursAsync(WebId));
			Assert.Equal(26000m, await PriceAsync(WebId));
		}

		[Fact]
		public async Task Счёт_берёт_цену_курса_снимком()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			var result = await payments.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, year);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var invoice = await context.StudentInvoices.AsNoTracking()
				.SingleAsync(i => i.user_id == db.Student && i.course_id == CsharpId);

			Assert.Equal(25000m, invoice.amount);
			Assert.Equal(StudentInvoice.StatusNew, invoice.status);
			Assert.Equal(StudentInvoice.YearStart(year), invoice.period);
		}

		[Fact]
		public async Task Повторный_счёт_на_тот_же_курс_и_год_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			await payments.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, year);
			var second = await payments.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, year);

			Assert.False(second.Ok);

			using var context = db.NewContext();
			Assert.Equal(1, await context.StudentInvoices.AsNoTracking()
				.CountAsync(i => i.user_id == db.Student && i.course_id == CsharpId));
		}

		[Fact]
		public async Task Счёт_несуществующему_студенту_и_несуществующему_курсу_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			Assert.False((await payments.CreateInvoiceAsync(db.Admin, 999999, CsharpId, year)).Ok);
			Assert.False((await payments.CreateInvoiceAsync(db.Admin, db.Student, 999999, year)).Ok);
			Assert.False((await payments.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, 1899)).Ok);
		}

		[Fact]
		public async Task Частичная_оплата_не_меняет_статус_в_базе()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			var result = await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, "КВ-1", null);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var invoice = await context.StudentInvoices.AsNoTracking()
				.SingleAsync(i => i.invoice_id == invoiceId);
			var paid = await context.StudentPayments.AsNoTracking()
				.Where(p => p.invoice_id == invoiceId).SumAsync(p => p.amount);

			Assert.Equal(10000m, paid);
			Assert.Equal(StudentInvoice.StatusNew, invoice.status);

			// «Частично оплачен» не хранится, а вычисляется по деньгам.
			Assert.Equal("частично оплачен", StudentPaymentService.StateLabel(invoice.status, paid, invoice.amount));
			Assert.Equal("text-bg-warning", StudentPaymentService.StateBadge(invoice.status, paid, invoice.amount));
		}

		[Fact]
		public async Task Переплата_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, null, null);
			var over = await payments.AddPaymentAsync(db.Admin, invoiceId, 16000m, PaymentMethods.Card, null, null);

			Assert.False(over.Ok);
			Assert.Equal(10000m, await payments.GetPaidAsync(invoiceId));
			Assert.Equal(15000m, await payments.GetDebtAsync(invoiceId));
		}

		[Fact]
		public async Task Доплата_закрывает_долг_и_переводит_счёт_в_оплаченный()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, null, null);
			var result = await payments.AddPaymentAsync(db.Admin, invoiceId, 15000m, PaymentMethods.Sbp, null, null);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			Assert.Equal(StudentInvoice.StatusPaid, await context.StudentInvoices.AsNoTracking()
				.Where(i => i.invoice_id == invoiceId).Select(i => i.status).SingleAsync());

			var after = await payments.AddPaymentAsync(db.Admin, invoiceId, 1m, PaymentMethods.Card, null, null);
			Assert.False(after.Ok);
			Assert.Equal(0m, await payments.GetDebtAsync(invoiceId));
		}

		[Fact]
		public async Task Платёж_на_несуществующий_счёт_и_с_плохой_суммой_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			Assert.False((await payments.AddPaymentAsync(db.Admin, 999999, 100m, PaymentMethods.Card, null, null)).Ok);
			Assert.False((await payments.AddPaymentAsync(db.Admin, invoiceId, 0m, PaymentMethods.Card, null, null)).Ok);
			Assert.False((await payments.AddPaymentAsync(db.Admin, invoiceId, -100m, PaymentMethods.Card, null, null)).Ok);
			Assert.False((await payments.AddPaymentAsync(db.Admin, invoiceId, 100m, 99, null, null)).Ok);
		}

		[Fact]
		public async Task Отмена_счёта_с_платежами_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, null, null);
			var cancel = await payments.CancelInvoiceAsync(db.Admin, invoiceId);

			Assert.False(cancel.Ok);
			using var context = db.NewContext();
			Assert.Equal(StudentInvoice.StatusNew, await context.StudentInvoices.AsNoTracking()
				.Where(i => i.invoice_id == invoiceId).Select(i => i.status).SingleAsync());
		}

		[Fact]
		public async Task Отмена_счёта_без_платежей_проходит_один_раз()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			var first = await payments.CancelInvoiceAsync(db.Admin, invoiceId);
			var second = await payments.CancelInvoiceAsync(db.Admin, invoiceId);

			Assert.True(first.Ok, first.Message);
			Assert.False(second.Ok);
			Assert.False((await payments.CancelInvoiceAsync(db.Admin, 999999)).Ok);

			using var context = db.NewContext();
			Assert.Equal(StudentInvoice.StatusCancelled, await context.StudentInvoices.AsNoTracking()
				.Where(i => i.invoice_id == invoiceId).Select(i => i.status).SingleAsync());
		}

		[Fact]
		public async Task Оплата_аннулированного_счёта_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.CancelInvoiceAsync(db.Admin, invoiceId);
			var pay = await payments.AddPaymentAsync(db.Admin, invoiceId, 100m, PaymentMethods.Card, null, null);

			Assert.False(pay.Ok);
		}

		[Fact]
		public async Task Изменение_цены_не_трогает_уже_выставленный_счёт()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;
			var invoiceId = await CreateCsharpInvoiceAsync(payments, year);

			var updated = await payments.UpdateCourseAsync(db.Admin, CsharpId, CsharpCourse, 99000m);
			Assert.True(updated.Ok, updated.Message);

			// Счёт хранит снимок цены на момент выставления.
			Assert.Equal(25000m, await payments.GetDebtAsync(invoiceId));

			var next = await payments.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, year + 1);
			Assert.True(next.Ok, next.Message);

			using var context = db.NewContext();
			Assert.Equal(99000m, await context.StudentInvoices.AsNoTracking()
				.Where(i => i.period == StudentInvoice.YearStart(year + 1)).Select(i => i.amount).SingleAsync());
		}

		[Fact]
		public async Task Счёт_нестуденту_отклоняется()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");

			Assert.False((await payments.CreateInvoiceAsync(db.Admin, db.Admin, CsharpId, DateTime.Today.Year)).Ok);
			Assert.False((await payments.CreateInvoiceAsync(db.Admin, db.Employer, CsharpId, DateTime.Today.Year)).Ok);
		}

		[Fact]
		public async Task Бухгалтер_не_правит_справочники_даже_через_сервис()
		{
			await db.ResetAsync();
			var accountant = db.Payments("accountant1");

			var price = await accountant.UpdateCourseAsync(db.Accountant, CsharpId, "Правка бухгалтером", 111m);
			var composition = await accountant.UpdateCourseDisciplinesAsync(db.Accountant, CsharpId, [4, 6]);
			var org = await accountant.UpdateOrgSettingsAsync(db.Accountant, new OrgSettingsModel(
				"7701234567", "770101001", "1107746030000", "Банк", "40702810100000000001",
				"044525225", "Москва", "a@b.ru", "+7 495 000-00-00"));

			Assert.False(price.Ok);
			Assert.False(composition.Ok);
			Assert.False(org.Ok);

			using var context = db.NewContext();
			Assert.Equal(25000m, await context.Courses.AsNoTracking()
				.Where(c => c.course_id == CsharpId).Select(c => c.price).SingleAsync());
			Assert.Null(await context.OrgSettings.AsNoTracking().Select(s => s.inn).SingleAsync());
		}

		[Fact]
		public async Task Модератор_тоже_не_правит_справочники()
		{
			await db.ResetAsync();
			var moderator = db.Payments("moderator1");

			Assert.False(await moderator.CanEditMasterDataAsync(db.Moderator));

			var price = await moderator.UpdateCourseAsync(db.Moderator, CsharpId, CsharpCourse, 1m);
			var composition = await moderator.UpdateCourseDisciplinesAsync(db.Moderator, CsharpId, [4, 6]);

			Assert.False(price.Ok);
			Assert.False(composition.Ok);
		}

		[Fact]
		public async Task Несуществующий_актор_не_получает_права()
		{
			await db.ResetAsync();
			var payments = db.Payments("ghost");

			Assert.False(await payments.CanEditMasterDataAsync(999999));
			Assert.False(await payments.CanEditMasterDataAsync());
		}

		[Fact]
		public async Task Admin_и_работодатель_правят_справочники()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");
			var employer = db.Payments("employer1");

			Assert.True(await admin.CanEditMasterDataAsync(db.Admin));
			Assert.True(await employer.CanEditMasterDataAsync(db.Employer));
			Assert.False(await admin.CanEditMasterDataAsync(db.Accountant));

			var price = await admin.UpdateCourseAsync(db.Admin, CsharpId, CsharpCourse, 31000m);
			Assert.True(price.Ok, price.Message);

			var org = await employer.UpdateOrgSettingsAsync(db.Employer, new OrgSettingsModel(
				"7701234567", "770101001", "1107746030000", "Тестовый банк", "40702810100000000001",
				"044525225", "Москва", "test@example.com", "+7 495 000-00-00"));
			Assert.True(org.Ok, org.Message);

			using var context = db.NewContext();
			Assert.Equal(31000m, await context.Courses.AsNoTracking()
				.Where(c => c.course_id == CsharpId).Select(c => c.price).SingleAsync());
			Assert.Equal("7701234567", await context.OrgSettings.AsNoTracking().Select(s => s.inn).SingleAsync());
		}

		[Fact]
		public async Task Пустое_название_и_отрицательная_цена_отклоняются()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");

			Assert.False((await admin.UpdateCourseAsync(db.Admin, CsharpId, "   ", 100m)).Ok);
			Assert.False((await admin.UpdateCourseAsync(db.Admin, CsharpId, CsharpCourse, -1m)).Ok);
			Assert.False((await admin.UpdateCourseAsync(db.Admin, 999999, "Нет такого", 100m)).Ok);
		}

		[Fact]
		public async Task Состав_с_несуществующей_дисциплиной_отклоняется()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");

			var result = await admin.UpdateCourseDisciplinesAsync(db.Admin, CsharpId, [4, 999999]);

			Assert.False(result.Ok);
			Assert.True((await GetCompositionAsync(CsharpId)).Count > 2);
		}

		[Fact]
		public async Task Реквизиты_остаются_одной_строкой()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");

			await admin.UpdateOrgSettingsAsync(db.Admin, new OrgSettingsModel(
				"7701111111", "770101001", "1107746030000", "Банк", "40702810100000000002",
				"044525225", "Казань", "a@b.ru", "+7 900"));
			await admin.UpdateOrgSettingsAsync(db.Admin, new OrgSettingsModel(
				"7702222222", "770101001", "1107746030000", "Банк", "40702810100000000003",
				"044525225", "Казань", "c@d.ru", "+7 901"));

			using var context = db.NewContext();
			Assert.Equal(1, await context.OrgSettings.CountAsync());
			Assert.Equal("7702222222", await context.OrgSettings.AsNoTracking().Select(s => s.inn).SingleAsync());
		}

		[Fact]
		public async Task Аннулированный_счёт_не_попадает_в_сводку_и_долг()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			var paidId = await CreateCsharpInvoiceAsync(payments, year);
			await payments.AddPaymentAsync(db.Admin, paidId, 25000m, PaymentMethods.Card, null, null);

			var cancelledId = await CreateWebInvoiceAsync(payments, year);
			Assert.True((await payments.CancelInvoiceAsync(db.Admin, cancelledId)).Ok);

			var summary = await payments.GetSummaryAsync(year);

			// Аннулированный счёт не выставлялся и долга не создаёт, но в
			// списке он остаётся видимым.
			Assert.Equal(1, summary.InvoicesCount);
			Assert.Equal(25000m, summary.TotalAmount);
			Assert.Equal(25000m, summary.TotalPaid);
			Assert.Equal(0m, summary.TotalDebt);
			Assert.Equal(0m, await payments.GetTotalDebtAsync(year));
			Assert.Empty(await payments.GetTopDebtorsAsync(year));
			Assert.Equal(2, (await payments.GetInvoicesAsync(year)).Count);
		}

		[Fact]
		public async Task Сводка_считает_долг_и_частично_оплаченные()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			await CreateCsharpInvoiceAsync(payments, year);
			await CreateWebInvoiceAsync(payments, year);

			var summary = await payments.GetSummaryAsync(year);
			Assert.Equal(2, summary.InvoicesCount);
			Assert.Equal(51000m, summary.TotalAmount);
			Assert.Equal(0m, summary.TotalPaid);
			Assert.Equal(51000m, summary.TotalDebt);
			Assert.Equal(0, summary.PartiallyPaidCount);

			await payments.AddPaymentAsync(db.Admin, await LastInvoiceIdAsync(CsharpId), 10000m,
				PaymentMethods.Card, null, null);

			var after = await payments.GetSummaryAsync(year);
			Assert.Equal(1, after.PartiallyPaidCount);
			Assert.Equal(10000m, after.TotalPaid);
			Assert.Equal(41000m, after.TotalDebt);

			var top = await payments.GetTopDebtorsAsync(year);
			Assert.Single(top);
			Assert.Equal(41000m, top[0].Debt);
			Assert.Equal(2, top[0].InvoicesCount);
		}

		[Fact]
		public async Task Фильтр_по_состоянию_отделяет_частичную_оплату()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			await CreateCsharpInvoiceAsync(payments, year);
			var paidId = await CreateWebInvoiceAsync(payments, year);
			await payments.AddPaymentAsync(db.Admin, paidId, 13000m, PaymentMethods.Card, null, null);
			await payments.AddPaymentAsync(db.Admin, paidId, 13000m, PaymentMethods.Card, null, null);

			Assert.Single(await payments.GetInvoicesAsync(year, null, 0));
			Assert.Empty(await payments.GetInvoicesAsync(year, null, 1));
			Assert.Single(await payments.GetInvoicesAsync(year, null, 2));
		}

		[Fact]
		public async Task Поиск_находит_по_студенту_и_по_курсу()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var year = DateTime.Today.Year;

			await CreateCsharpInvoiceAsync(payments, year);
			await CreateWebInvoiceAsync(payments, year);

			// Фамилия студента student1 из DemoAccountsSeeder.
			var byStudent = await payments.GetInvoicesAsync(null, "Сидоров");
			Assert.Equal(2, byStudent.Count);

			var byCourse = await payments.GetInvoicesAsync(year, "Веб-разработка");
			Assert.Single(byCourse);
			Assert.Equal(WebId, byCourse[0].CourseId);

			// Счёт не оплачен, поэтому долг равен всей сумме.
			Assert.Equal(26000m, byCourse[0].Amount);
			Assert.Equal(26000m, byCourse[0].Debt);

			var byOtherYear = await payments.GetInvoicesAsync(year - 1, null);
			Assert.Empty(byOtherYear);
			Assert.Empty(await payments.GetInvoicesAsync(null, "несуществующий"));
		}

		[Fact]
		public async Task Список_студентов_для_оплаты_содержит_только_студентов()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");

			var all = await payments.GetStudentsAsync();
			Assert.Contains(all, s => s.UserId == db.Student);
			Assert.DoesNotContain(all, s => s.UserId == db.Accountant);
			Assert.DoesNotContain(all, s => s.UserId == db.Admin);

			Assert.Contains(await payments.GetStudentsAsync("Сидоров"), s => s.UserId == db.Student);
			Assert.Empty(await payments.GetStudentsAsync("несуществующий"));
		}

		[Fact]
		public async Task Список_курсов_отдаёт_состав_и_цену()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");

			var courses = await payments.GetCoursesAsync();
			Assert.Equal(15, courses.Count);

			var course = courses.Single(c => c.CourseId == CsharpId);
			Assert.Equal(CsharpCourse, course.Name);
			Assert.Equal(25000m, course.Price);
			Assert.Equal(98, course.Hours);
			Assert.Equal(4, course.Disciplines.Count);
			Assert.Equal(0, course.InvoicesCount);

			var options = await payments.GetCourseOptionsAsync();
			Assert.Equal(15, options.Count);
			Assert.Contains(options, o => o.Name == WebCourse && o.Price == 26000m);
		}

		[Fact]
		public async Task Состав_курса_мягко_удаляется_и_возвращается()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");

			var before = await GetCompositionAsync(CsharpId);
			Assert.Equal(4, before.Count);

			var trimmed = before.Take(2).ToList();
			var update = await admin.UpdateCourseDisciplinesAsync(db.Admin, CsharpId, trimmed);
			Assert.True(update.Ok, update.Message);
			Assert.Equal(trimmed, await GetCompositionAsync(CsharpId));

			// История не теряется: мягко удалённые строки остаются в базе.
			using (var all = db.NewContext())
			{
				Assert.Equal(before.Count, await all.CourseDisciplines.IgnoreQueryFilters()
					.CountAsync(l => l.course_id == CsharpId));
			}

			// Возврат ранее удалённой дисциплины не должен падать на PK.
			var restored = await admin.UpdateCourseDisciplinesAsync(db.Admin, CsharpId, before);
			Assert.True(restored.Ok, restored.Message);
			Assert.Equal(before, await GetCompositionAsync(CsharpId));
		}

		[Fact]
		public async Task Состав_курса_не_дублируется()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");

			var result = await admin.UpdateCourseDisciplinesAsync(db.Admin, CsharpId, [4, 4, 6]);

			Assert.True(result.Ok, result.Message);
			Assert.Equal([4, 6], await GetCompositionAsync(CsharpId));
		}

		[Fact]
		public void Методы_оплаты_возвращают_подписи()
		{
			Assert.Equal("Карта", PaymentMethods.LabelFor(PaymentMethods.Card));
			Assert.Equal("СБП", PaymentMethods.LabelFor(PaymentMethods.Sbp));
			Assert.Equal("Наличные", PaymentMethods.LabelFor(PaymentMethods.Cash));
			Assert.Equal("Перевод", PaymentMethods.LabelFor(PaymentMethods.Transfer));

			// Значение приходит из базы: неизвестный код не должен ронять
			// разметку и не должен проходить валидацию.
			Assert.False(string.IsNullOrWhiteSpace(PaymentMethods.LabelFor(0)));
			Assert.False(string.IsNullOrWhiteSpace(PaymentMethods.LabelFor(99)));
			Assert.False(PaymentMethods.IsKnown(0));
			Assert.False(PaymentMethods.IsKnown(99));
			foreach (var method in PaymentMethods.All)
			{
				Assert.True(PaymentMethods.IsKnown(method));
			}
		}

		[Fact]
		public async Task Аудит_пишет_все_операции_с_актором()
		{
			await db.ResetAsync();
			var admin = db.Payments("admin");
			var year = DateTime.Today.Year;

			var invoiceId = await CreateCsharpInvoiceAsync(admin, year);
			await admin.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, "КВ-2", null);
			await admin.UpdateCourseAsync(db.Admin, CsharpId, CsharpCourse, 33000m);
			await admin.UpdateCourseDisciplinesAsync(db.Admin, CsharpId, [4, 6]);
			await admin.UpdateOrgSettingsAsync(db.Admin, new OrgSettingsModel(
				"7701234567", "770101001", "1107746030000", "Банк", "40702810100000000001",
				"044525225", "Москва", "a@b.ru", "+7 495"));
			var webId = await CreateWebInvoiceAsync(admin, year);
			await admin.CancelInvoiceAsync(db.Admin, webId);

			var wanted = new[]
			{
				"student.invoice.create", "student.payment.create", "student.invoice.cancel",
				"course.update", "course.disciplines.update", "orgsettings.update"
			};

			using var context = db.NewContext();
			var rows = await context.AuditLogs.AsNoTracking()
				.Where(l => wanted.Contains(l.action))
				.ToListAsync();

			foreach (var action in wanted)
			{
				Assert.Contains(rows, l => l.action == action);
			}

			// Запись без user_id означала бы, что сервис забыл передать актора.
			Assert.DoesNotContain(rows, l => l.user_id is null);
			Assert.DoesNotContain(rows, l => l.user_id != db.Admin);
		}

		[Fact]
		public async Task Отклонённая_операция_не_попадает_в_аудит()
		{
			await db.ResetAsync();
			var accountant = db.Payments("accountant1");

			await accountant.UpdateCourseAsync(db.Accountant, CsharpId, CsharpCourse, 1m);
			await accountant.AddPaymentAsync(db.Accountant, 999999, 100m, PaymentMethods.Card, null, null);

			using var context = db.NewContext();
			Assert.Equal(0, await context.AuditLogs.AsNoTracking()
				.CountAsync(l => l.user_id == db.Accountant));
		}

		[Fact]
		public async Task Три_частичных_платежа_закрывают_долг_по_шагам()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Card, null, null);
			await payments.AddPaymentAsync(db.Admin, invoiceId, 10000m, PaymentMethods.Sbp, null, null);
			Assert.Equal(StudentInvoice.StatusNew, await StatusAsync(invoiceId));

			var last = await payments.AddPaymentAsync(db.Admin, invoiceId, 5000m, PaymentMethods.Cash, "КВ-3", null);
			Assert.True(last.Ok, last.Message);
			Assert.Equal(StudentInvoice.StatusPaid, await StatusAsync(invoiceId));
			Assert.Equal(3, await PaymentCountAsync(invoiceId));
		}

		[Fact]
		public async Task Дата_платежа_сохраняется_как_передана()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);
			var when = new DateTime(2026, 3, 4, 5, 6, 7);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 100m, PaymentMethods.Card, "  КВ-4  ", when);

			using var context = db.NewContext();
			var payment = await context.StudentPayments.AsNoTracking()
				.SingleAsync(p => p.invoice_id == invoiceId);

			Assert.Equal(when, payment.paid_at);

			// Номер квитанции обрезается, а пустая строка становится null.
			Assert.Equal("КВ-4", payment.receipt_no);
		}
		[Fact]
		public async Task Пустой_номер_квитанции_сохраняется_как_null()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			var invoiceId = await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			await payments.AddPaymentAsync(db.Admin, invoiceId, 100m, PaymentMethods.Card, "   ", null);

			using var context = db.NewContext();
			Assert.Null(await context.StudentPayments.AsNoTracking()
				.Where(p => p.invoice_id == invoiceId).Select(p => p.receipt_no).SingleAsync());
		}

		[Fact]
		public async Task Нулевая_оплата_не_создаёт_долга_и_блокировок()
		{
			await db.ResetAsync();
			var payments = db.Payments("admin");
			await CreateCsharpInvoiceAsync(payments, DateTime.Today.Year);

			// Правило «оплачено > 30% -> доступ к занятиям» намеренно не
			// включено (4Д.4). Проверяем, что сервис и не заводит блокировок.
			using var context = db.NewContext();
			Assert.Equal(1, await context.Users.AsNoTracking()
				.Where(u => u.user_id == db.Student).Select(u => u.status).SingleAsync());
			Assert.Empty(await context.SupportBans.AsNoTracking().Where(b => b.user_id == db.Student).ToListAsync());
			Assert.Equal(25000m, await payments.GetTotalDebtAsync(DateTime.Today.Year));
		}

		private async Task<int> CreateCsharpInvoiceAsync(StudentPaymentService payments, int year)
			=> await CreateInvoiceAsync(payments, CsharpId, year);

		private async Task<int> CreateWebInvoiceAsync(StudentPaymentService payments, int year)
			=> await CreateInvoiceAsync(payments, WebId, year);

		#region Права на деньги

		/// <summary>
		/// Проверку на странице обойти можно прямым вызовом сервиса, а
		/// страница не единственная точка входа. Политика Payroll при этом
		/// отпускает модератора и работодателя: ведомость оплат им нужна
		/// целиком, чтобы знать долг академии.
		/// </summary>
		[Fact]
		public async Task Счёт_выставляет_только_админ_и_бухгалтер()
		{
			await db.ResetAsync();
			var year = DateTime.Today.Year;

			foreach (var who in new[] { "employer1", "moderator1", "teacher1", "student1" })
			{
				var denied = await db.Payments(who).CreateInvoiceAsync(db.UserId(who), db.Student, CsharpId, year);
				Assert.False(denied.Ok, who);
				Assert.Contains("администратор или бухгалтер", denied.Message);
			}

			// Ни одна попытка не записалась: чужой счёт в базе не появился.
			Assert.Equal(0, await db.NewContext().StudentInvoices.AsNoTracking().CountAsync());

			Assert.True((await db.Payments("admin")
				.CreateInvoiceAsync(db.Admin, db.Student, CsharpId, year)).Ok);
			Assert.True((await db.Payments("accountant1")
				.CreateInvoiceAsync(db.Accountant, db.Student, WebId, year)).Ok);
		}

		[Fact]
		public async Task Оплату_принимает_только_админ_и_бухгалтер()
		{
			await db.ResetAsync();
			var invoiceId = await CreateInvoiceAsync(db.Payments("admin"), CsharpId, DateTime.Today.Year);

			foreach (var who in new[] { "employer1", "moderator1", "teacher1", "student1" })
			{
				var denied = await db.Payments(who).AddPaymentAsync(
					db.UserId(who), invoiceId, 1_000m, PaymentMethods.Card, null, null);
				Assert.False(denied.Ok, who);
				Assert.Contains("администратор или бухгалтер", denied.Message);
			}

			Assert.Equal(0, await PaymentCountAsync(invoiceId));

			Assert.True((await db.Payments("accountant1").AddPaymentAsync(
				db.Accountant, invoiceId, 1_000m, PaymentMethods.Card, null, null)).Ok);
			Assert.Equal(1, await PaymentCountAsync(invoiceId));
		}

		[Fact]
		public async Task Отменять_счёт_может_только_админ_и_бухгалтер()
		{
			await db.ResetAsync();
			var invoiceId = await CreateInvoiceAsync(db.Payments("admin"), CsharpId, DateTime.Today.Year);

			foreach (var who in new[] { "employer1", "moderator1", "teacher1" })
			{
				var denied = await db.Payments(who).CancelInvoiceAsync(db.UserId(who), invoiceId);
				Assert.False(denied.Ok, who);
				Assert.Contains("администратор или бухгалтер", denied.Message);
			}

			Assert.Equal(StudentInvoice.StatusNew, await StatusAsync(invoiceId));

			Assert.True((await db.Payments("accountant1").CancelInvoiceAsync(db.Accountant, invoiceId)).Ok);
			Assert.Equal(StudentInvoice.StatusCancelled, await StatusAsync(invoiceId));
		}

		[Fact]
		public async Task Право_на_приём_оплаты_читается_по_роли()
		{
			await db.ResetAsync();

			Assert.True(await db.Payments("admin").CanAcceptPaymentsAsync());
			Assert.True(await db.Payments("accountant1").CanAcceptPaymentsAsync());

			Assert.False(await db.Payments("employer1").CanAcceptPaymentsAsync());
			Assert.False(await db.Payments("moderator1").CanAcceptPaymentsAsync());
			Assert.False(await db.Payments("teacher1").CanAcceptPaymentsAsync());
			Assert.False(await db.Payments("student1").CanAcceptPaymentsAsync());
		}

		/// <summary>
		/// Асимметрия намеренная. Цены, состав и реквизиты - собственные данные
		/// организации, работодатель их ведёт. Деньги - нет.
		/// </summary>
		[Fact]
		public async Task Работодатель_правит_справочники_но_не_принимает_оплату()
		{
			await db.ResetAsync();
			var employer = db.Payments("employer1");

			Assert.True(await employer.CanEditMasterDataAsync());
			Assert.False(await employer.CanAcceptPaymentsAsync());
		}

		#endregion

		private async Task<int> CreateInvoiceAsync(StudentPaymentService payments, int courseId, int year)
		{
			var result = await payments.CreateInvoiceAsync(db.Admin, db.Student, courseId, year);
			Assert.True(result.Ok, result.Message);
			return await LastInvoiceIdAsync(courseId);
		}

		private async Task<int> LastInvoiceIdAsync(int courseId)
		{
			using var context = db.NewContext();
			return await context.StudentInvoices.AsNoTracking()
				.Where(i => i.user_id == db.Student && i.course_id == courseId)
				.OrderByDescending(i => i.invoice_id)
				.Select(i => i.invoice_id)
				.FirstAsync();
		}

		private async Task<int> StatusAsync(int invoiceId)
		{
			using var context = db.NewContext();
			return await context.StudentInvoices.AsNoTracking()
				.Where(i => i.invoice_id == invoiceId).Select(i => i.status).SingleAsync();
		}

		private async Task<int> PaymentCountAsync(int invoiceId)
		{
			using var context = db.NewContext();
			return await context.StudentPayments.AsNoTracking().CountAsync(p => p.invoice_id == invoiceId);
		}

		private async Task<int> HoursAsync(int courseId)
		{
			using var context = db.NewContext();
			var lessons = await context.Disciplines.AsNoTracking()
				.ToDictionaryAsync(d => d.discipline_id, d => d.number_of_lessons);
			var ids = await context.CourseDisciplines.AsNoTracking()
				.Where(l => l.course_id == courseId)
				.Select(l => l.discipline_id)
				.ToListAsync();
			return ids.Sum(id => lessons[id]);
		}

		private async Task<decimal> PriceAsync(int courseId)
		{
			using var context = db.NewContext();
			return await context.Courses.AsNoTracking()
				.Where(c => c.course_id == courseId).Select(c => c.price).SingleAsync();
		}

		private async Task<List<int>> GetCompositionAsync(int courseId)
		{
			using var context = db.NewContext();
			return await context.CourseDisciplines.AsNoTracking()
				.Where(l => l.course_id == courseId)
				.Select(l => l.discipline_id)
				.OrderBy(id => id)
				.ToListAsync();
		}
	}
}
