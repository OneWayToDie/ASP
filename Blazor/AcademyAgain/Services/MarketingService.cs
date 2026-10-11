using System.Data;
using System.Text;
using System.Text.RegularExpressions;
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

		#region Метрики

		/// <summary>Точка графика заявок: месяц и число заявок.</summary>
		public sealed record LeadPoint(DateTime Month, int Count);

		/// <summary>Разбивка заявок по источнику («откуда узнали»).</summary>
		public sealed record SourceStat(string Source, int Total, int Accepted, int ConversionPercent);

		/// <summary>Разбивка заявок по направлению обучения.</summary>
		public sealed record DirectionStat(string Direction, int Total, int Accepted, int ConversionPercent);

		/// <summary>
		/// Заявки по месяцам за выбранный период. Окно отсчитывается от первого
		/// числа текущего месяца назад, как в дашборде админа; null — «за всё
		/// время», от месяца первой заявки. Месяцы без заявок возвращаются
		/// нулями, чтобы график был ровным. Считаются все заявки, а не только
		/// привязанные к кампаниям: маркетологу важна вся воронка.
		/// </summary>
		public async Task<List<LeadPoint>> GetLeadTimelineAsync(int? months)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var firstOfCurrent = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
			DateTime? since = months is int m and > 0
				? firstOfCurrent.AddMonths(-(m - 1))
				: null;

			var rows = await db.AdmissionRequests.AsNoTracking()
				.Where(a => a.created_at != null && (since == null || a.created_at >= since))
				.GroupBy(a => new { a.created_at!.Value.Year, a.created_at!.Value.Month })
				.Select(g => new { g.Key.Year, g.Key.Month, Count = g.Count() })
				.ToListAsync();

			var counts = rows.ToDictionary(r => r.Year * 12 + r.Month, r => r.Count);

			var start = since ?? (rows.Count > 0
				? new DateTime(rows.Min(r => r.Year), rows.Min(r => r.Month), 1)
				: firstOfCurrent);

			var points = new List<LeadPoint>();
			for (var month = start; month <= firstOfCurrent; month = month.AddMonths(1))
			{
				points.Add(new LeadPoint(month, counts.TryGetValue(month.Year * 12 + month.Month, out var count) ? count : 0));
			}

			return points;
		}

		/// <summary>
		/// Заявки по источникам «Откуда узнали об академии». Заявка без
		/// источника попадает в «Без источника». Сортировка по убыванию числа.
		/// </summary>
		public async Task<List<SourceStat>> GetSourceStatsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var rows = await db.AdmissionRequests.AsNoTracking()
				.GroupBy(a => a.source)
				.Select(g => new { Source = g.Key, Total = g.Count(), Accepted = g.Count(a => a.status == 1) })
				.ToListAsync();

			return rows
				.OrderByDescending(r => r.Total)
				.ThenBy(r => string.IsNullOrWhiteSpace(r.Source) ? "Без источника" : r.Source, StringComparer.OrdinalIgnoreCase)
				.Select(r => new SourceStat(
					string.IsNullOrWhiteSpace(r.Source) ? "Без источника" : r.Source,
					r.Total,
					r.Accepted,
					ConversionPercent(r.Accepted, r.Total)))
				.ToList();
		}

		/// <summary>
		/// Заявки по направлениям обучения. Заявка без направления — «Не
		/// выбрано». Сортировка по убыванию числа.
		/// </summary>
		public async Task<List<DirectionStat>> GetDirectionStatsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var rows = await (
				from a in db.AdmissionRequests
				join d in db.Directions on a.direction_id equals d.direction_id into joined
				from d in joined.DefaultIfEmpty()
				group a by d.direction_name into g
				select new { Direction = g.Key, Total = g.Count(), Accepted = g.Count(x => x.status == 1) })
				.ToListAsync();

			return rows
				.OrderByDescending(r => r.Total)
				.ThenBy(r => string.IsNullOrWhiteSpace(r.Direction) ? "Не выбрано" : r.Direction, StringComparer.OrdinalIgnoreCase)
				.Select(r => new DirectionStat(
					string.IsNullOrWhiteSpace(r.Direction) ? "Не выбрано" : r.Direction,
					r.Total,
					r.Accepted,
					ConversionPercent(r.Accepted, r.Total)))
				.ToList();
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

		#region Аналитика

		/// <summary>Точка линейного графика: месяц и значение метрики.</summary>
		public sealed record MetricPoint(DateTime Month, decimal Value);

		/// <summary>Покупки по месяцам: покупатели и выручка по дате оплаты.</summary>
		public sealed record PurchasePoint(DateTime Month, int Buyers, decimal Revenue);

		/// <summary>Линия аналитики: метрика, подпись, цвет и значения по месяцам.</summary>
		public sealed record AnalyticsSeries(string Key, string Name, string Color, IReadOnlyList<decimal> Values);

		/// <summary>Аналитика за период: общая шкала месяцев и четыре линии.</summary>
		public sealed record AnalyticsData(IReadOnlyList<DateTime> Months, IReadOnlyList<AnalyticsSeries> Series);

		/// <summary>Настройка цвета линии: имя метрики, действующий цвет и кто/когда менял.</summary>
		public sealed record ChartColorItem(string Key, string Name, string Color, bool Custom, DateTime? ChangedAt);

		private sealed record MonthRow(int Year, int Month, decimal Value);

		private sealed record PurchaseRow(int Year, int Month, int Buyers, decimal Revenue);

		/// <summary>Цвета линий по умолчанию, пока маркетолог не сохранил свои.</summary>
		public static string DefaultColor(string key) => key switch
		{
			MetricSetting.KeyVisits => "#4e79a7",
			MetricSetting.KeyRegistrations => "#f28e2b",
			MetricSetting.KeyBuyers => "#59a14f",
			MetricSetting.KeyRevenue => "#e15759",
			_ => "#6c757d",
		};

		/// <summary>Человекочитаемая подпись метрики.</summary>
		public static string MetricName(string key) => key switch
		{
			MetricSetting.KeyVisits => "Посещаемость",
			MetricSetting.KeyRegistrations => "Регистрации",
			MetricSetting.KeyBuyers => "Покупатели",
			MetricSetting.KeyRevenue => "Выручка",
			_ => key,
		};

		/// <summary>
		/// Посещаемость по месяцам: сумма просмотров публичных страниц за
		/// месяц, собранная трекером VisitTracker. Окно считаем от первого
		/// числа текущего месяца назад, как заявки.
		/// </summary>
		public async Task<List<MetricPoint>> GetVisitTimelineAsync(int? months)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var since = AnalyticsSince(months);
			var rows = await db.SiteVisits.AsNoTracking()
				.Where(v => since == null || v.visit_date >= since)
				.GroupBy(v => new { v.visit_date.Year, v.visit_date.Month })
				.Select(g => new MonthRow(g.Key.Year, g.Key.Month, (decimal)g.Sum(v => v.hits)))
				.ToListAsync();
			return FillTimeline(rows, since);
		}

		/// <summary>
		/// Регистрации (заявки на поступление) по месяцам за тот же период,
		/// что и заявки в «Метриках».
		/// </summary>
		public async Task<List<MetricPoint>> GetRegistrationsAsync(int? months)
			=> (await GetLeadTimelineAsync(months))
				.Select(p => new MetricPoint(p.Month, p.Count))
				.ToList();

		/// <summary>
		/// Покупки по месяцам: покупатели (уникальные плательщики) и выручка
		/// (сумма платежей) по дате оплаты paid_at. Удалённые платежи и счета
		/// отсекаются глобальными фильтрами контекста.
		/// </summary>
		public async Task<List<PurchasePoint>> GetPurchaseTimelineAsync(int? months)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var since = AnalyticsSince(months);
			var rows = await (
				from p in db.StudentPayments
				join inv in db.StudentInvoices on p.invoice_id equals inv.invoice_id
				where since == null || p.paid_at >= since
				group new { p, inv } by new { p.paid_at.Year, p.paid_at.Month } into g
				select new PurchaseRow(
					g.Key.Year,
					g.Key.Month,
					g.Select(x => x.inv.user_id).Distinct().Count(),
					g.Sum(x => x.p.amount)))
				.ToListAsync();
			return FillPurchaseTimeline(rows, since);
		}

		/// <summary>
		/// Единый набор для графика сравнения: одна шкала месяцев и четыре
		/// линии с уже разрешёнными цветами. Режим «Сравнение в %» и
		/// «по отдельности» — дело представления, здесь значения натуральные.
		/// </summary>
		public async Task<AnalyticsData> GetAnalyticsAsync(int? months)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var firstOfCurrent = FirstDayOfCurrentMonth();
			var since = AnalyticsSince(months);

			var visits = await db.SiteVisits.AsNoTracking()
				.Where(v => since == null || v.visit_date >= since)
				.GroupBy(v => new { v.visit_date.Year, v.visit_date.Month })
				.Select(g => new MonthRow(g.Key.Year, g.Key.Month, (decimal)g.Sum(v => v.hits)))
				.ToListAsync();
			var leads = await db.AdmissionRequests.AsNoTracking()
				.Where(a => a.created_at != null && (since == null || a.created_at >= since))
				.GroupBy(a => new { a.created_at!.Value.Year, a.created_at!.Value.Month })
				.Select(g => new MonthRow(g.Key.Year, g.Key.Month, (decimal)g.Count()))
				.ToListAsync();
			var purchases = await (
				from p in db.StudentPayments
				join inv in db.StudentInvoices on p.invoice_id equals inv.invoice_id
				where since == null || p.paid_at >= since
				group new { p, inv } by new { p.paid_at.Year, p.paid_at.Month } into g
				select new {
					g.Key.Year,
					g.Key.Month,
					Buyers = g.Select(x => x.inv.user_id).Distinct().Count(),
					Revenue = g.Sum(x => x.p.amount) })
				.ToListAsync();

			var all = new List<(int Year, int Month)>();
			all.AddRange(visits.Select(r => (r.Year, r.Month)));
			all.AddRange(leads.Select(r => (r.Year, r.Month)));
			all.AddRange(purchases.Select(r => (r.Year, r.Month)));
			var start = since ?? (all.Count > 0
				? new DateTime(all.Min(m => m.Year), all.Min(m => m.Month), 1)
				: firstOfCurrent);

			var monthsList = new List<DateTime>();
			for (var month = start; month <= firstOfCurrent; month = month.AddMonths(1))
			{
				monthsList.Add(month);
			}

			decimal ValueAt(IReadOnlyList<MonthRow> rowsList, DateTime month)
				=> rowsList.Where(r => r.Year == month.Year && r.Month == month.Month).Select(r => r.Value).FirstOrDefault();

			decimal BuyersAt(DateTime month)
				=> purchases.Where(r => r.Year == month.Year && r.Month == month.Month).Select(r => (decimal)r.Buyers).FirstOrDefault();

			decimal RevenueAt(DateTime month)
				=> purchases.Where(r => r.Year == month.Year && r.Month == month.Month).Select(r => r.Revenue).FirstOrDefault();

			var colors = await LoadChartColorsAsync(db);

			var series = new List<AnalyticsSeries>
			{
				new(MetricSetting.KeyVisits, MetricName(MetricSetting.KeyVisits), colors[MetricSetting.KeyVisits],
					monthsList.Select(m => ValueAt(visits, m)).ToList()),
				new(MetricSetting.KeyRegistrations, MetricName(MetricSetting.KeyRegistrations), colors[MetricSetting.KeyRegistrations],
					monthsList.Select(m => ValueAt(leads, m)).ToList()),
				new(MetricSetting.KeyBuyers, MetricName(MetricSetting.KeyBuyers), colors[MetricSetting.KeyBuyers],
					monthsList.Select(m => BuyersAt(m)).ToList()),
				new(MetricSetting.KeyRevenue, MetricName(MetricSetting.KeyRevenue), colors[MetricSetting.KeyRevenue],
					monthsList.Select(m => RevenueAt(m)).ToList()),
			};

			return new AnalyticsData(monthsList, series);
		}

		/// <summary>Текущие цвета линий: сохранённые маркетологом, остальные — дефолтные.</summary>
		public async Task<List<ChartColorItem>> GetChartSettingsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var colors = await LoadChartColorItemsAsync(db);
			return colors;
		}

		/// <summary>
		/// Сохранение цвета линии. Цвет — код #RRGGBB, применяется сразу
		/// ко всем графикам аналитики. Проверка прав и аудит — на сервере.
		/// </summary>
		public async Task<MarketingResult> SaveChartSettingAsync(int actorId, string key, string color)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var actorError = await CheckMarketerAsync(db, actorId);
			if (actorError is not null)
			{
				return MarketingResult.Fail(actorError);
			}

			var cleanKey = key?.Trim() ?? string.Empty;
			if (!MetricSetting.Keys.Contains(cleanKey))
			{
				return MarketingResult.Fail("Неизвестная метрика графика.");
			}

			var cleanColor = color?.Trim().ToUpperInvariant() ?? string.Empty;
			if (!Regex.IsMatch(cleanColor, "^#[0-9A-F]{6}$"))
			{
				return MarketingResult.Fail("Цвет задайте как #RRGGBB, например #4e79a7.");
			}

			var setting = await db.MetricSettings.FirstOrDefaultAsync(s => s.key == cleanKey);
			var old = setting?.color ?? DefaultColor(cleanKey);
			if (setting is null)
			{
				setting = new MetricSetting { key = cleanKey };
				db.MetricSettings.Add(setting);
			}

			setting.color = cleanColor;
			setting.updated_at = DateTime.Now;
			setting.updated_by = actorId;

			await audit.LogAsync(db, actorId, "marketing.chart_color", "MetricSetting", cleanKey,
				oldValue: old, newValue: cleanColor);
			await db.SaveChangesAsync();

			return MarketingResult.Success($"Цвет линии «{MetricName(cleanKey)}» обновлён.");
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

		/// <summary>Первое число текущего месяца — нижняя граница окна графиков.</summary>
		private static DateTime FirstDayOfCurrentMonth()
			=> new(DateTime.Today.Year, DateTime.Today.Month, 1);

		/// <summary>Окно «1 мес» и т.п. отсчитывается от текущего месяца.</summary>
		private static DateTime? AnalyticsSince(int? months)
			=> months is int m and > 0
				? FirstDayOfCurrentMonth().AddMonths(-(m - 1))
				: null;

		/// <summary>Ровный ряд месяцев от стартового до текущего с нулями.</summary>
		private static List<MetricPoint> FillTimeline(IReadOnlyList<MonthRow> rows, DateTime? since)
		{
			var firstOfCurrent = FirstDayOfCurrentMonth();
			var start = since ?? (rows.Count > 0
				? new DateTime(rows.Min(r => r.Year), rows.Min(r => r.Month), 1)
				: firstOfCurrent);

			var map = rows.ToDictionary(r => r.Year * 12 + r.Month, r => r.Value);
			var points = new List<MetricPoint>();
			for (var month = start; month <= firstOfCurrent; month = month.AddMonths(1))
			{
				points.Add(new MetricPoint(
					month,
					map.TryGetValue(month.Year * 12 + month.Month, out var value) ? value : 0));
			}
			return points;
		}

		/// <summary>То же для покупок: месяцы без платежей — ноль покупателей и ноль выручки.</summary>
		private static List<PurchasePoint> FillPurchaseTimeline(IReadOnlyList<PurchaseRow> rows, DateTime? since)
		{
			var firstOfCurrent = FirstDayOfCurrentMonth();
			var start = since ?? (rows.Count > 0
				? new DateTime(rows.Min(r => r.Year), rows.Min(r => r.Month), 1)
				: firstOfCurrent);

			var map = rows.ToDictionary(r => r.Year * 12 + r.Month);
			var points = new List<PurchasePoint>();
			for (var month = start; month <= firstOfCurrent; month = month.AddMonths(1))
			{
				if (map.TryGetValue(month.Year * 12 + month.Month, out var row))
				{
					points.Add(new PurchasePoint(month, row.Buyers, row.Revenue));
				}
				else
				{
					points.Add(new PurchasePoint(month, 0, 0));
				}
			}
			return points;
		}

		/// <summary>Действующие цвета: сохранённые маркетологом поверх дефолтных.</summary>
		private static async Task<Dictionary<string, string>> LoadChartColorsAsync(AcademyAgainContext db)
		{
			var settings = await db.MetricSettings.AsNoTracking().ToListAsync();
			var colors = MetricSetting.Keys.ToDictionary(k => k, DefaultColor);
			foreach (var setting in settings)
			{
				if (colors.ContainsKey(setting.key))
				{
					colors[setting.key] = setting.color;
				}
			}
			return colors;
		}

		/// <summary>Список настроек цветов для панели «Цвета линий».</summary>
		private static async Task<List<ChartColorItem>> LoadChartColorItemsAsync(AcademyAgainContext db)
		{
			var settings = await db.MetricSettings.AsNoTracking().ToListAsync();
			var map = settings.ToDictionary(s => s.key);
			return MetricSetting.Keys
				.Select(k => map.TryGetValue(k, out var s)
					? new ChartColorItem(k, MetricName(k), s.color, true, s.updated_at)
					: new ChartColorItem(k, MetricName(k), DefaultColor(k), false, null))
				.ToList();
		}
	}
}
