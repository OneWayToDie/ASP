using System.Data;
using System.Text;
using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Результат операции маркетинга: сообщение для страницы и признак успеха.</summary>
	public sealed record MarketingResult(bool Ok, string Message)
	{
		public static MarketingResult Success(string message) => new(true, message);

		public static MarketingResult Fail(string message) => new(false, message);
	}

	/// <summary>Данные формы кампании. Свойства изменяемые — их биндит @bind.</summary>
	public sealed class AdCampaignDraft
	{
		public string Name { get; set; } = string.Empty;
		public string? Channel { get; set; }
		public decimal Budget { get; set; }
		public decimal Spent { get; set; }
		public DateTime? StartsAt { get; set; }
		public DateTime? EndsAt { get; set; }
		public int Status { get; set; } = CampaignStatus.Draft;
		public string? Code { get; set; }
		public string? Note { get; set; }
	}

	/// <summary>Строка дашборда: кампания и её результат по заявкам.</summary>
	public sealed record CampaignStat(
		AdCampaign Campaign,
		int Leads,
		int Accepted,
		decimal? CostPerLead,
		int ConversionPercent);

	/// <summary>
	/// Реклама академии: кампании с бюджетом и атрибуция заявок на поступление
	/// по UTM-коду. Логика вынесена из .razor, чтобы проверки прав нельзя было
	/// обойти прямым вызовом компонента и чтобы они покрывались тестами.
	/// Маркетолог отвечает за рекламу, а не за набор персонала: вакансии — у
	/// работодателя. Ромеи в деньгах не считаем — платежи не связаны с
	/// кампаниями; показываем CPL и конверсию заявка → принята.
	/// </summary>
	public class MarketingService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit)
	{
		public const int AdminRoleId = 1;
		public const int MarketerRoleId = 9;

		/// <summary>Роли, которым разрешена реклама: admin (1), marketing (9).</summary>
		public static readonly int[] MarketerRoleIds = { AdminRoleId, MarketerRoleId };

		public static bool CanMarket(int? roleId) => roleId is int role && MarketerRoleIds.Contains(role);

		/// <summary>Цена заявки: расходы, делённые на число заявок.</summary>
		public static decimal? CostPerLead(decimal spent, int leads)
			=> leads > 0 ? Math.Round(spent / leads, 2) : null;

		/// <summary>Конверсия в процентах. Ноль заявок — ноль процентов.</summary>
		public static int ConversionPercent(int part, int total)
			=> total > 0 ? (int)Math.Round(part * 100.0 / total) : 0;

		/// <summary>
		/// UTM-код приводится к нижнему регистру, пробелы — в дефисы,
		/// посторонние символы выбрасываются. Пустой код — null.
		/// </summary>
		public static string? NormalizeCode(string? code)
		{
			if (string.IsNullOrWhiteSpace(code))
			{
				return null;
			}

			var builder = new StringBuilder(code.Length);
			var previousDash = false;
			foreach (var ch in code.Trim().ToLowerInvariant())
			{
				if (char.IsLetterOrDigit(ch))
				{
					builder.Append(ch);
					previousDash = false;
				}
				else if ((ch is '-' or '_' or ' ') && !previousDash && builder.Length > 0)
				{
					builder.Append(ch == ' ' ? '-' : ch);
					previousDash = true;
				}
			}

			var result = builder.ToString().Trim('-', '_');
			return result.Length > 50 ? result[..50] : (result.Length == 0 ? null : result);
		}

		#region Кампании

		/// <summary>
		/// Создание (campaignId = null) или правка кампании. Проверки прав,
		/// денег, дат и уникальности кода — на сервере.
		/// </summary>
		public async Task<MarketingResult> SaveCampaignAsync(
			int actorId, int? campaignId, AdCampaignDraft draft)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var actorError = await CheckMarketerAsync(db, actorId);
			if (actorError is not null)
			{
				return MarketingResult.Fail(actorError);
			}

			var name = draft.Name?.Trim() ?? string.Empty;
			if (name.Length is 0 or > 150)
			{
				return MarketingResult.Fail("Название кампании обязательно и не длиннее 150 символов.");
			}

			var channel = Clean(draft.Channel);
			if (channel is { Length: > 50 })
			{
				return MarketingResult.Fail("Канал не длиннее 50 символов.");
			}

			var note = Clean(draft.Note);
			if (note is { Length: > 500 })
			{
				return MarketingResult.Fail("Заметка не длиннее 500 символов.");
			}

			if (draft.Budget < 0 || draft.Spent < 0)
			{
				return MarketingResult.Fail("Бюджет и расходы не могут быть отрицательными.");
			}

			if (draft.StartsAt is DateTime start && draft.EndsAt is DateTime end && end < start)
			{
				return MarketingResult.Fail("Дата окончания раньше даты начала.");
			}

			if (!CampaignStatus.IsKnown(draft.Status))
			{
				return MarketingResult.Fail("Недопустимый статус кампании.");
			}

			var code = NormalizeCode(draft.Code);
			if (draft.Code is { Length: > 0 } rawCode && code is null)
			{
				return MarketingResult.Fail("Код кампании может состоять из букв, цифр, дефиса и подчёркивания.");
			}

			var taken = code is not null && await db.AdCampaigns.AsNoTracking()
				.AnyAsync(c => c.code == code && c.campaign_id != (campaignId ?? 0));
			if (taken)
			{
				return MarketingResult.Fail("Такой код кампании уже используется.");
			}

			AdCampaign entity;
			if (campaignId is int id)
			{
				var existing = await db.AdCampaigns.FirstOrDefaultAsync(c => c.campaign_id == id);
				if (existing is null)
				{
					return MarketingResult.Fail("Кампания не найдена.");
				}
				entity = existing;

				await audit.LogAsync(db, actorId, "marketing.campaign_edit", "AdCampaign", id.ToString(),
					oldValue: $"{entity.name}; бюджет {entity.budget}; факт {entity.spent}; статус {CampaignStatus.LabelFor(entity.status)}",
					newValue: $"{name}; бюджет {draft.Budget}; факт {draft.Spent}; статус {CampaignStatus.LabelFor(draft.Status)}");
			}
			else
			{
				entity = new AdCampaign
				{
					is_deleted = false,
					created_by = actorId,
					created_at = DateTime.Now
				};
				db.AdCampaigns.Add(entity);

				await audit.LogAsync(db, actorId, "marketing.campaign_create", "AdCampaign", null,
					newValue: $"{name}; бюджет {draft.Budget}; код {code ?? "—"}");
			}

			entity.name = name;
			entity.channel = channel;
			entity.budget = draft.Budget;
			entity.spent = draft.Spent;
			entity.starts_at = draft.StartsAt?.Date;
			entity.ends_at = draft.EndsAt?.Date;
			entity.status = draft.Status;
			entity.code = code;
			entity.note = note;

			try
			{
				await db.SaveChangesAsync();
			}
			catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
			{
				return MarketingResult.Fail("Такой код кампании уже используется.");
			}

			return MarketingResult.Success(campaignId is null
				? $"Кампания «{name}» создана."
				: $"Кампания «{name}» сохранена.");
		}

		/// <summary>Мягкое удаление кампании.</summary>
		public async Task<MarketingResult> DeleteCampaignAsync(int actorId, int campaignId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var actorError = await CheckMarketerAsync(db, actorId);
			if (actorError is not null)
			{
				return MarketingResult.Fail(actorError);
			}

			var campaign = await db.AdCampaigns.FirstOrDefaultAsync(c => c.campaign_id == campaignId);
			if (campaign is null)
			{
				return MarketingResult.Fail("Кампания не найдена.");
			}

			campaign.is_deleted = true;
			await audit.LogAsync(db, actorId, "marketing.campaign_delete", "AdCampaign", campaignId.ToString(),
				oldValue: campaign.name, newValue: "в корзине");
			await db.SaveChangesAsync();

			return MarketingResult.Success($"Кампания «{campaign.name}» удалена.");
		}

		#endregion

		#region Атрибуция и статистика

		/// <summary>
		/// id кампании по UTM-коду. Неактивные кампании тоже находятся:
		/// код уникален среди живых, а заявка могла прийти до смены статуса.
		/// </summary>
		public async Task<int?> FindCampaignIdByCodeAsync(string? code)
		{
			var normalized = NormalizeCode(code);
			if (normalized is null)
			{
				return null;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.AdCampaigns.AsNoTracking()
				.Where(c => c.code == normalized)
				.Select(c => (int?)c.campaign_id)
				.FirstOrDefaultAsync();
		}

		/// <summary>
		/// Кампании со статистикой по заявкам: число заявок, принятых, CPL и
		/// конверсия. Заявка привязана к кампании через campaign_id.
		/// </summary>
		public async Task<List<CampaignStat>> GetCampaignStatsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var campaigns = await db.AdCampaigns.AsNoTracking()
				.OrderByDescending(c => c.created_at)
				.ThenByDescending(c => c.campaign_id)
				.ToListAsync();

			var byCampaign = await db.AdmissionRequests.AsNoTracking()
				.Where(a => a.campaign_id != null)
				.GroupBy(a => a.campaign_id!.Value)
				.Select(g => new
				{
					CampaignId = g.Key,
					Leads = g.Count(),
					Accepted = g.Count(a => a.status == 1)
				})
				.ToListAsync();

			var map = byCampaign.ToDictionary(x => x.CampaignId);
			return campaigns.Select(c =>
			{
				map.TryGetValue(c.campaign_id, out var stats);
				var leads = stats?.Leads ?? 0;
				var accepted = stats?.Accepted ?? 0;
				return new CampaignStat(
					c,
					leads,
					accepted,
					CostPerLead(c.spent, leads),
					ConversionPercent(accepted, leads));
			}).ToList();
		}

		#endregion

		#region SEO

		/// <summary>
		/// Сохранение мета статической страницы. Пустые значения очищают поле,
		/// и страница возвращается к значению по умолчанию.
		/// </summary>
		public async Task<MarketingResult> SaveSeoMetaAsync(
			int actorId, string pageKey, string? title, string? description)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var actorError = await CheckMarketerAsync(db, actorId);
			if (actorError is not null)
			{
				return MarketingResult.Fail(actorError);
			}

			var key = pageKey?.Trim() ?? string.Empty;
			if (!SeoSeeder.Defaults.Any(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase)))
			{
				return MarketingResult.Fail("Неизвестная страница для мета-тегов.");
			}

			var cleanTitle = Clean(title);
			if (cleanTitle is { Length: > 200 })
			{
				return MarketingResult.Fail("Заголовок не длиннее 200 символов.");
			}

			var cleanDescription = Clean(description);
			if (cleanDescription is { Length: > 400 })
			{
				return MarketingResult.Fail("Описание не длиннее 400 символов.");
			}

			var meta = await db.SeoMetas.FirstOrDefaultAsync(s => s.page_key == key);
			if (meta is null)
			{
				meta = new SeoMeta { page_key = key };
				db.SeoMetas.Add(meta);
			}

			var oldTitle = meta.title ?? "—";
			meta.title = cleanTitle;
			meta.description = cleanDescription;
			meta.updated_at = DateTime.Now;
			meta.updated_by = actorId;

			await audit.LogAsync(db, actorId, "marketing.seo_edit", "SeoMeta", key,
				oldValue: oldTitle, newValue: cleanTitle ?? "—");
			await db.SaveChangesAsync();

			return MarketingResult.Success($"Мета страницы «{key}» сохранены.");
		}

		#endregion

		/// <summary>
		/// Проверка актора-маркетолога. Возвращает текст ошибки или null,
		/// если можно продолжать. Роль берётся из БД, а не из claim.
		/// </summary>
		private static async Task<string?> CheckMarketerAsync(AcademyAgainContext db, int actorId)
		{
			if (actorId <= 0)
			{
				return "Войдите под учётной записью.";
			}

			var roleId = await db.Users.AsNoTracking()
				.Where(u => u.user_id == actorId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			return CanMarket(roleId) ? null : "Недостаточно прав для управления рекламой.";
		}

		private static string? Clean(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();
	}
}
