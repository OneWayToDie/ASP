using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Helpers
{
	/// <summary>Значения мета по умолчанию для статической страницы.</summary>
	public sealed record SeoDefault(string Key, string Label, string Title, string Description);

	/// <summary>
	/// Начальные мета-теги девяти статических страниц. Сидирование
	/// идемпотентное: уже существующие строки не перезаписываются, поэтому
	/// правки маркетолога переживают перезапуск. Тестовая база чистит
	/// таблицу и пересеивает значения заново.
	/// </summary>
	public static class SeoSeeder
	{
		public static readonly IReadOnlyList<SeoDefault> Defaults =
		[
			new("home", "Главная",
				"Академия — обучение по направлениям",
				"Учитесь у преподавателей-практиков: направления, преподаватели, новости и поступление."),
			new("news", "Новости",
				"Новости академии",
				"События, анонсы и объявления академии."),
			new("teachers", "Преподаватели",
				"Преподаватели академии",
				"Каталог преподавателей: направления, дисциплины и расписание занятий."),
			new("vacancies", "Вакансии",
				"Вакансии академии",
				"Открытые вакансии академии и отклик на них."),
			new("admission", "Поступление",
				"Поступление в академию",
				"Оставьте заявку на поступление — приёмная комиссия свяжется с вами."),
			new("about", "О академии",
				"О академии",
				"О академии: направления обучения, подход и контакты."),
			new("contacts", "Контакты",
				"Контакты академии",
				"Как связаться с академией: адрес, телефон и почта."),
			new("applicants", "Абитуриентам",
				"Абитуриентам",
				"Информация для абитуриентов: документы, сроки и порядок поступления."),
			new("businesscard", "Визитная карточка",
				"Визитная карточка",
				"Публичная визитная карточка участника академии."),
		];

		public static async Task SeedAsync(AcademyAgainContext context)
		{
			var existing = await context.SeoMetas.AsNoTracking()
				.Select(s => s.page_key)
				.ToListAsync();
			var known = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);

			var added = false;
			foreach (var item in Defaults)
			{
				if (known.Contains(item.Key))
				{
					continue;
				}

				context.SeoMetas.Add(new SeoMeta
				{
					page_key = item.Key,
					title = item.Title,
					description = item.Description,
					updated_at = DateTime.Now
				});
				added = true;
			}

			if (added)
			{
				await context.SaveChangesAsync();
			}
		}
	}
}
