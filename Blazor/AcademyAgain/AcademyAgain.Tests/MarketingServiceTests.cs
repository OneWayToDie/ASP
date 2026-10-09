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
