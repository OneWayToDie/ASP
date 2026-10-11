using AcademyAgain.Helpers;
using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// ЧАСТЬ 17: реклама академии. Кампании, атрибуция заявок по UTM-коду,
	/// CPL/конверсия и мета-теги страниц.
	/// </summary>
	[Collection("db")]
	public sealed class MarketingServiceTests(DatabaseFixture db)
	{
		private const int AdminRole = 1;
		private const int StudentRole = 3;
		private const int ModeratorRole = 4;
		private const int AspirantRole = 6;
		private const int AccountantRole = 8;
		private const int MarketingRole = 9;

		private static AdCampaignDraft Draft(
			string name = "Весенняя кампания",
			string? code = "spring",
			decimal budget = 10000m,
			decimal spent = 2500m,
			int status = CampaignStatus.Active,
			string? channel = "поиск")
			=> new()
			{
				Name = name,
				Code = code,
				Budget = budget,
				Spent = spent,
				Status = status,
				Channel = channel,
				StartsAt = new DateTime(2026, 3, 1),
				EndsAt = new DateTime(2026, 3, 31)
			};

		/// <summary>Прямая кампания в обход формы — для проверок статистики.</summary>
		private async Task<int> CampaignAsync(decimal spent, string code = "direct")
		{
			using var context = db.NewContext();
			var campaign = new AdCampaign
			{
				name = "Кампания",
				channel = "соцсети",
				budget = 1000m,
				spent = spent,
				status = CampaignStatus.Active,
				code = code,
				is_deleted = false,
				created_at = DateTime.Now
			};
			context.AdCampaigns.Add(campaign);
			await context.SaveChangesAsync();
			return campaign.campaign_id;
		}

		private async Task LeadAsync(int campaignId, int status)
		{
			using var context = db.NewContext();
			context.AdmissionRequests.Add(new AdmissionRequest
			{
				full_name = "Тестов Тест",
				contact = "test@academy.local",
				status = status,
				source = "Соцсети",
				campaign_id = campaignId,
				is_deleted = false,
				created_at = DateTime.Now
			});
			await context.SaveChangesAsync();
		}

		/// <summary>
		/// Заявка напрямую в БД — для проверок метрик, где важны дата,
		/// источник и направление. id не возвращается: тестам нужны только
		/// агрегаты.
		/// </summary>
		private async Task AddLeadAsync(
			int status,
			DateTime? createdAt = null,
			string? source = null,
			int? directionId = null,
			int? campaignId = null,
			bool isDeleted = false)
		{
			using var context = db.NewContext();
			context.AdmissionRequests.Add(new AdmissionRequest
			{
				full_name = "Тестов Тест",
				contact = "test@academy.local",
				status = status,
				source = source,
				direction_id = directionId,
				campaign_id = campaignId,
				is_deleted = isDeleted,
				created_at = createdAt ?? DateTime.Now
			});
			await context.SaveChangesAsync();
		}

		/// <summary>Заход на публичную страницу напрямую через трекер.</summary>
		private async Task VisitAsync(string path, DateTime? day = null)
			=> await VisitTracker.TrackAsync(path, (day ?? DateTime.Today).Date, db.Factory);

		/// <summary>
		/// Счёт и платёж по нему — для проверок покупок и выручки по дате
		/// оплаты. course_id разный, иначе уникальный индекс счёта
		/// «пользователь + курс + год» не даст создать вторую строку.
		/// </summary>
		private async Task PaymentAsync(
			int userId, decimal amount, DateTime? paidAt = null, bool deleted = false, int courseId = 1)
		{
			using var context = db.NewContext();
			var when = paidAt ?? DateTime.Today;
			var invoice = new StudentInvoice
			{
				user_id = userId,
				course_id = courseId,
				amount = amount,
				period = new DateTime(when.Year, 1, 1),
				status = StudentInvoice.StatusPaid,
				created_at = when,
				is_deleted = false
			};
			context.StudentInvoices.Add(invoice);
			await context.SaveChangesAsync();

			context.StudentPayments.Add(new StudentPayment
			{
				invoice_id = invoice.invoice_id,
				paid_at = when,
				amount = amount,
				method = 1,
				is_deleted = deleted
			});
			await context.SaveChangesAsync();
		}

		#region Права

		[Theory]
		[InlineData("admin")]
		[InlineData("marketing1")]
		public async Task Маркетолог_и_админ_создают_кампанию(string username)
		{
			await db.ResetAsync();
			var service = db.Marketing(username);

			var result = await service.SaveCampaignAsync(db.UserId(username), null, Draft());

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			Assert.Equal(1, await context.AdCampaigns.IgnoreQueryFilters().CountAsync());
		}

		[Theory]
		[InlineData("student1")]
		[InlineData("aspirant1")]
		[InlineData("accountant1")]
		[InlineData("teacher1")]
		[InlineData("moderator1")]
		[InlineData("employer1")]
		[InlineData("tutor1")]
		public async Task Чужая_роль_кампанию_создать_не_может(string username)
		{
			await db.ResetAsync();
			var service = db.Marketing(username);

			var result = await service.SaveCampaignAsync(db.UserId(username), null, Draft());

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(0, await context.AdCampaigns.IgnoreQueryFilters().CountAsync());
		}

		[Fact]
		public async Task Кампания_без_актора_не_создаётся()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			Assert.False((await service.SaveCampaignAsync(0, null, Draft())).Ok);
		}

		#endregion

		#region Кампании

		[Fact]
		public async Task Созданная_кампания_пишет_аудит()
		{
			await db.ResetAsync();
			var service = db.Marketing("marketing1");

			var result = await service.SaveCampaignAsync(db.UserId("marketing1"), null, Draft());

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var log = await context.AuditLogs.AsNoTracking()
				.SingleAsync(a => a.action == "marketing.campaign_create");
			Assert.Equal(db.UserId("marketing1"), log.user_id);
			Assert.Equal("AdCampaign", log.entity);
		}

		[Fact]
		public async Task Код_кампании_нормализуется()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var result = await service.SaveCampaignAsync(db.UserId("admin"), null, Draft(code: "  Spring Sale  "));

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var campaign = await context.AdCampaigns.AsNoTracking().SingleAsync();
			Assert.Equal("spring-sale", campaign.code);
		}

		[Fact]
		public async Task Повторный_код_кампании_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");
			Assert.True((await service.SaveCampaignAsync(db.UserId("admin"), null, Draft(code: "spring"))).Ok);

			var second = await service.SaveCampaignAsync(db.UserId("admin"), null, Draft(name: "Другая", code: "spring"));

			Assert.False(second.Ok);
			using var context = db.NewContext();
			Assert.Equal(1, await context.AdCampaigns.IgnoreQueryFilters().CountAsync());
		}

		[Fact]
		public async Task Отрицательный_бюджет_не_проходит()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var result = await service.SaveCampaignAsync(db.UserId("admin"), null, Draft(budget: -1));

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Правка_кампании_меняет_поля()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");
			Assert.True((await service.SaveCampaignAsync(db.UserId("admin"), null, Draft())).Ok);

			int campaignId;
			using (var context = db.NewContext())
			{
				campaignId = await context.AdCampaigns.AsNoTracking().Select(c => c.campaign_id).SingleAsync();
			}

			var result = await service.SaveCampaignAsync(db.UserId("admin"), campaignId,
				Draft(name: "Обновлённая", budget: 5000m, spent: 5000m, status: CampaignStatus.Finished, code: "spring"));

			Assert.True(result.Ok, result.Message);
			using var check = db.NewContext();
			var campaign = await check.AdCampaigns.AsNoTracking().SingleAsync();
			Assert.Equal("Обновлённая", campaign.name);
			Assert.Equal(5000m, campaign.spent);
			Assert.Equal(CampaignStatus.Finished, campaign.status);
			Assert.Equal(1, await check.AuditLogs.AsNoTracking()
				.CountAsync(a => a.action == "marketing.campaign_edit"));
		}

		[Fact]
		public async Task Удалённая_кампания_уходит_в_корзину()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");
			Assert.True((await service.SaveCampaignAsync(db.UserId("admin"), null, Draft())).Ok);
			int campaignId;
			using (var context = db.NewContext())
			{
				campaignId = await context.AdCampaigns.AsNoTracking()
					.Select(c => c.campaign_id).SingleAsync();
			}

			var result = await service.DeleteCampaignAsync(db.UserId("admin"), campaignId);

			Assert.True(result.Ok, result.Message);
			using var check = db.NewContext();
			Assert.Equal(0, await check.AdCampaigns.AsNoTracking().CountAsync());
			Assert.True((await check.AdCampaigns.IgnoreQueryFilters().SingleAsync()).is_deleted);
		}

		#endregion

		#region Атрибуция, CPL и конверсия

		[Fact]
		public async Task Атрибуция_находит_кампанию_по_коду()
		{
			await db.ResetAsync();
			var campaignId = await CampaignAsync(0m, "spring-sale");
			var service = db.Marketing("admin");

			Assert.Equal(campaignId, await service.FindCampaignIdByCodeAsync("SPRING-SALE"));
			Assert.Equal(campaignId, await service.FindCampaignIdByCodeAsync(" Spring Sale "));
			Assert.Null(await service.FindCampaignIdByCodeAsync("unknown"));
			Assert.Null(await service.FindCampaignIdByCodeAsync(null));
		}

		[Fact]
		public async Task Статистика_считает_заявки_принятых_и_CPL()
		{
			await db.ResetAsync();
			var campaignId = await CampaignAsync(spent: 300m);
			await LeadAsync(campaignId, status: 1);
			await LeadAsync(campaignId, status: 0);
			var service = db.Marketing("admin");

			var stat = (await service.GetCampaignStatsAsync()).Single();

			Assert.Equal(2, stat.Leads);
			Assert.Equal(1, stat.Accepted);
			Assert.Equal(150m, stat.CostPerLead);
			Assert.Equal(50, stat.ConversionPercent);
		}

		[Fact]
		public void CPL_без_заявок_пуст()
		{
			Assert.Null(MarketingService.CostPerLead(300m, 0));
			Assert.Equal(150m, MarketingService.CostPerLead(300m, 2));
		}

		[Fact]
		public void Конверсия_без_заявок_ноль()
		{
			Assert.Equal(0, MarketingService.ConversionPercent(0, 0));
			Assert.Equal(50, MarketingService.ConversionPercent(1, 2));
		}

		#endregion

		#region Метрики

		[Fact]
		public async Task График_заявок_ограничивается_окном()
		{
			await db.ResetAsync();
			var today = DateTime.Today;
			var firstOfCurrent = new DateTime(today.Year, today.Month, 1);

			// Заявка старше окна 3 мес не попадает; в текущем месяце — две,
			// в двух предыдущих — ни одной (проверяем ровный ноль).
			await AddLeadAsync(0, firstOfCurrent.AddMonths(-4).AddDays(5));
			await AddLeadAsync(0, today);
			await AddLeadAsync(1, today.AddHours(-1));
			var service = db.Marketing("admin");

			var timeline = await service.GetLeadTimelineAsync(3);

			Assert.Equal(3, timeline.Count);
			Assert.Equal(firstOfCurrent.AddMonths(-2), timeline[0].Month);
			Assert.Equal(0, timeline[0].Count);
			Assert.Equal(0, timeline[1].Count);
			Assert.Equal(2, timeline[2].Count);
		}

		[Fact]
		public async Task График_за_всё_время_начинается_с_первой_заявки()
		{
			await db.ResetAsync();
			var firstOfCurrent = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

			await AddLeadAsync(0, firstOfCurrent.AddMonths(-6).AddDays(3));
			await AddLeadAsync(1, firstOfCurrent.AddMonths(-5).AddDays(3));
			var service = db.Marketing("admin");

			var timeline = await service.GetLeadTimelineAsync(null);

			Assert.Equal(7, timeline.Count);
			Assert.Equal(firstOfCurrent.AddMonths(-6), timeline[0].Month);
			Assert.Equal(1, timeline[0].Count);
			Assert.Equal(1, timeline[1].Count);
			Assert.Equal(0, timeline[6].Count);
		}

		[Fact]
		public async Task График_пустых_метрик_ровный()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var timeline = await service.GetLeadTimelineAsync(6);
			var sources = await service.GetSourceStatsAsync();
			var directions = await service.GetDirectionStatsAsync();

			Assert.Equal(6, timeline.Count);
			Assert.All(timeline, p => Assert.Equal(0, p.Count));
			Assert.Empty(sources);
			Assert.Empty(directions);
		}

		[Fact]
		public async Task Источники_группируются_и_считают_конверсию()
		{
			await db.ResetAsync();
			await AddLeadAsync(1, source: "Соцсети");
			await AddLeadAsync(1, source: "Соцсети");
			await AddLeadAsync(0, source: "Поиск");
			await AddLeadAsync(0, source: null);
			var service = db.Marketing("admin");

			var sources = await service.GetSourceStatsAsync();

			Assert.Equal(3, sources.Count);
			Assert.Equal("Соцсети", sources[0].Source);
			Assert.Equal(2, sources[0].Total);
			Assert.Equal(2, sources[0].Accepted);
			Assert.Equal(100, sources[0].ConversionPercent);
			Assert.Equal("Без источника", sources[1].Source);
			Assert.Equal(1, sources[1].Total);
			Assert.Equal(0, sources[1].Accepted);
			Assert.Equal(0, sources[1].ConversionPercent);
			Assert.Equal("Поиск", sources[2].Source);
			Assert.Equal(1, sources[2].Total);
		}

		[Fact]
		public async Task Направления_подтягивают_имена_из_справочника()
		{
			await db.ResetAsync();
			var directionId = 1;
			await AddLeadAsync(1, directionId: directionId);
			await AddLeadAsync(0, directionId: directionId);
			await AddLeadAsync(0, directionId: null);
			var service = db.Marketing("admin");

			var directions = await service.GetDirectionStatsAsync();

			Assert.Equal(2, directions.Count);
			Assert.True(directions[0].Direction.Length > 0);
			Assert.Equal(2, directions[0].Total);
			Assert.Equal(1, directions[0].Accepted);
			Assert.Equal(50, directions[0].ConversionPercent);
			Assert.Equal("Не выбрано", directions[1].Direction);
			Assert.Equal(1, directions[1].Total);
			Assert.Equal(0, directions[1].ConversionPercent);
		}

		#endregion

		#region SEO

		[Fact]
		public async Task Мета_страницы_сохраняется()
		{
			await db.ResetAsync();
			var service = db.Marketing("marketing1");

			var result = await service.SaveSeoMetaAsync(
				db.UserId("marketing1"), "home", "Новый заголовок", "Новое описание");

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var meta = await context.SeoMetas.AsNoTracking().SingleAsync(s => s.page_key == "home");
			Assert.Equal("Новый заголовок", meta.title);
			Assert.Equal("Новое описание", meta.description);
			Assert.Equal(db.UserId("marketing1"), meta.updated_by);
		}

		[Fact]
		public async Task Мета_неизвестной_страницы_отклоняется()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var result = await service.SaveSeoMetaAsync(db.UserId("admin"), "no-such-page", "x", "y");

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Мета_чужой_ролью_не_меняется()
		{
			await db.ResetAsync();
			var service = db.Marketing("moderator1");

			var result = await service.SaveSeoMetaAsync(db.UserId("moderator1"), "home", "x", "y");

			Assert.False(result.Ok);
		}

		#endregion

		#region Аналитика

		[Theory]
		[InlineData("/")]
		[InlineData("/about")]
		[InlineData("/admission")]
		[InlineData("/applicants")]
		[InlineData("/contacts")]
		[InlineData("/news")]
		[InlineData("/news/12")]
		[InlineData("/teachers/catalog")]
		[InlineData("/teachers/card/3")]
		[InlineData("/vacancies")]
		[InlineData("/vacancies/4/apply")]
		[InlineData("/u/ivan")]
		public void Публичные_страницы_считаются(string path)
			=> Assert.True(VisitTracker.IsPublicPagePath(path));

		[Theory]
		[InlineData("/login")]
		[InlineData("/register")]
		[InlineData("/admin/users")]
		[InlineData("/dashboard")]
		[InlineData("/marketing")]
		[InlineData("/profile")]
		[InlineData("/search")]
		[InlineData("/portfolio")]
		[InlineData("/css/site.css")]
		[InlineData("/js/app.js")]
		[InlineData("/_framework/blazor.server.js")]
		[InlineData("/photo/5")]
		[InlineData("/homework/file/3")]
		[InlineData("/chatHub")]
		[InlineData("/sitemap.xml")]
		[InlineData("")]
		public void Служебные_и_личные_страницы_не_считаются(string path)
			=> Assert.False(VisitTracker.IsPublicPagePath(path));

		[Fact]
		public async Task Трекер_инкрементирует_один_путь_за_день()
		{
			await db.ResetAsync();

			await VisitAsync("/");
			await VisitAsync("/");
			await VisitAsync("/");

			using var context = db.NewContext();
			var visit = await context.SiteVisits.AsNoTracking().SingleAsync();
			Assert.Equal("/", visit.path);
			Assert.Equal(3, visit.hits);
			Assert.Equal(DateTime.Today, visit.visit_date);
		}

		[Fact]
		public async Task Трекер_разделяет_путь_и_дату()
		{
			await db.ResetAsync();
			var yesterday = DateTime.Today.AddDays(-1);

			await VisitAsync("/", yesterday);
			await VisitAsync("/news", yesterday);
			await VisitAsync("/", DateTime.Today);

			using var context = db.NewContext();
			Assert.Equal(3, await context.SiteVisits.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task График_посещаемости_ограничивается_окном()
		{
			await db.ResetAsync();
			var firstOfCurrent = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

			await VisitAsync("/", firstOfCurrent.AddMonths(-4).AddDays(5));
			await VisitAsync("/", DateTime.Today);
			await VisitAsync("/about", DateTime.Today);
			var service = db.Marketing("admin");

			var timeline = await service.GetVisitTimelineAsync(3);

			Assert.Equal(3, timeline.Count);
			Assert.Equal(firstOfCurrent.AddMonths(-2), timeline[0].Month);
			Assert.Equal(0, timeline[0].Value);
			Assert.Equal(0, timeline[1].Value);
			Assert.Equal(2, timeline[2].Value);
		}

		[Fact]
		public async Task Регистрации_совпадают_с_заявками()
		{
			await db.ResetAsync();
			var firstOfCurrent = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
			await AddLeadAsync(0, firstOfCurrent.AddMonths(-1).AddDays(3));
			await AddLeadAsync(1, DateTime.Today);
			var service = db.Marketing("admin");

			var registrations = await service.GetRegistrationsAsync(3);

			Assert.Equal(3, registrations.Count);
			Assert.Equal(1, registrations[1].Value);
			Assert.Equal(1, registrations[2].Value);
		}

		[Fact]
		public async Task Покупки_считают_покупателей_и_выручку()
		{
			await db.ResetAsync();
			var firstOfCurrent = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
			var buyer = db.UserId("student1");
			var second = db.UserId("aspirant1");

			await PaymentAsync(buyer, 1000m, DateTime.Today, courseId: 1);
			await PaymentAsync(buyer, 500m, DateTime.Today, courseId: 2);
			await PaymentAsync(second, 700m, DateTime.Today, courseId: 1);
			await PaymentAsync(buyer, 999m, firstOfCurrent.AddMonths(-5), courseId: 3);
			var service = db.Marketing("admin");

			var timeline = await service.GetPurchaseTimelineAsync(3);

			Assert.Equal(3, timeline.Count);
			Assert.Equal(0, timeline[0].Revenue);
			Assert.Equal(0, timeline[1].Buyers);
			Assert.Equal(2, timeline[2].Buyers);
			Assert.Equal(2200m, timeline[2].Revenue);
		}

		[Fact]
		public async Task Удалённый_платёж_в_выручку_не_идёт()
		{
			await db.ResetAsync();
			await PaymentAsync(db.UserId("student1"), 1000m, DateTime.Today, courseId: 1);
			await PaymentAsync(db.UserId("student1"), 500m, DateTime.Today, courseId: 2, deleted: true);
			var service = db.Marketing("admin");

			var timeline = await service.GetPurchaseTimelineAsync(1);

			Assert.Equal(1000m, timeline[^1].Revenue);
			Assert.Equal(1, timeline[^1].Buyers);
		}

		[Fact]
		public async Task Аналитика_отдаёт_четыре_линии()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var data = await service.GetAnalyticsAsync(6);

			Assert.Equal(6, data.Months.Count);
			Assert.Equal(
				new[] { MetricSetting.KeyVisits, MetricSetting.KeyRegistrations, MetricSetting.KeyBuyers, MetricSetting.KeyRevenue },
				data.Series.Select(s => s.Key));
			Assert.All(data.Series, s => Assert.Equal(6, s.Values.Count));
			Assert.Equal(MarketingService.DefaultColor(MetricSetting.KeyVisits), data.Series[0].Color);
		}

		[Fact]
		public async Task Цвет_по_умолчанию_пока_не_сохранён()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var items = await service.GetChartSettingsAsync();

			Assert.Equal(4, items.Count);
			Assert.All(items, item => Assert.False(item.Custom));
			Assert.Equal(MarketingService.DefaultColor(MetricSetting.KeyRevenue), items[^1].Color);
		}

		[Fact]
		public async Task Цвет_сохраняется_и_пишет_аудит()
		{
			await db.ResetAsync();
			var service = db.Marketing("marketing1");

			var result = await service.SaveChartSettingAsync(
				db.UserId("marketing1"), MetricSetting.KeyVisits, "#123456");

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var setting = await context.MetricSettings.AsNoTracking().SingleAsync();
			Assert.Equal("#123456", setting.color);
			Assert.Equal(db.UserId("marketing1"), setting.updated_by);
			var log = await context.AuditLogs.AsNoTracking()
				.SingleAsync(a => a.action == "marketing.chart_color");
			Assert.Equal("MetricSetting", log.entity);
			Assert.Equal("#123456", log.new_value);
		}

		[Theory]
		[InlineData("#12345")]
		[InlineData("123456")]
		[InlineData("red")]
		[InlineData("")]
		public async Task Некорректный_цвет_отклоняется(string color)
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var result = await service.SaveChartSettingAsync(
				db.UserId("admin"), MetricSetting.KeyVisits, color);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(0, await context.MetricSettings.CountAsync());
		}

		[Fact]
		public async Task Неизвестная_метрика_цвета_отклоняется()
		{
			await db.ResetAsync();
			var service = db.Marketing("admin");

			var result = await service.SaveChartSettingAsync(db.UserId("admin"), "unknown", "#123456");

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Чужая_роль_цвет_не_меняет()
		{
			await db.ResetAsync();
			var service = db.Marketing("moderator1");

			var result = await service.SaveChartSettingAsync(
				db.UserId("moderator1"), MetricSetting.KeyVisits, "#123456");

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Equal(0, await context.MetricSettings.CountAsync());
		}

		#endregion

		[Fact]
		public void Набор_ролей_маркетолога_совпадает_с_политикой()
		{
			// MarketingAccess = admin, marketing; ContentManage добавляет
			// ещё модератора, но сервис рекламы его не пускает.
			Assert.Equal(new[] { AdminRole, MarketingRole }, MarketingService.MarketerRoleIds);
			Assert.True(MarketingService.CanMarket(AdminRole));
			Assert.True(MarketingService.CanMarket(MarketingRole));
			Assert.False(MarketingService.CanMarket(ModeratorRole));
			Assert.False(MarketingService.CanMarket(StudentRole));
			Assert.False(MarketingService.CanMarket(AspirantRole));
			Assert.False(MarketingService.CanMarket(AccountantRole));
			Assert.False(MarketingService.CanMarket(null));
		}
	}
}
