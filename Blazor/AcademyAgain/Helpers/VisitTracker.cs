using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Собственный счётчик посещаемости публичного сайта. Учитывается
	/// только первый (запрос страницы) GET анонима, вернувший HTML 200;
	/// статика, служебные и личные страницы не считаются. Храним агрегат
	/// «день + путь», по одному просмотру страницы днём — один инкремент,
	/// поэтому объём данных растёт слабо.
	/// </summary>
	public static class VisitTracker
	{
		/// <summary>Точные адреса публичных страниц (без слеша на конце).</summary>
		private static readonly HashSet<string> ExactPublicPaths = new(StringComparer.OrdinalIgnoreCase)
		{
			"/",
			"/about",
			"/admission",
			"/applicants",
			"/contacts",
		};

		/// <summary>
		/// Префиксы публичных разделов. Совпадение по началу пути после
		/// точных адресов: /news и /news/12 считаются одним разделом,
		/// карточка /u/{login} — как визит на визитку преподавателя.
		/// </summary>
		private static readonly string[] PublicPrefixes =
		[
			"/news",
			"/teachers",
			"/vacancies",
			"/u/",
		];

		public static bool IsPublicPagePath(string path)
		{
			if (string.IsNullOrEmpty(path))
			{
				return false;
			}

			path = NormalizePath(path);

			if (ExactPublicPaths.Contains(path))
			{
				return true;
			}

			foreach (var prefix in PublicPrefixes)
			{
				if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
			}

			return false;
		}

		/// <summary>/news/ и /news равны, а пустой путь — это главная.</summary>
		private static string NormalizePath(string path)
		{
			path = path.TrimEnd('/');
			return path.Length == 0 ? "/" : path;
		}

		/// <summary>
		/// Встраивание в конвейер: считаем запрос только после того, как
		/// обработчик ответил 200. Такого запроса достаточно для middleware,
		/// вызывающего next первым.
		/// </summary>
		public static void UseVisitTracking(this Microsoft.AspNetCore.Builder.WebApplication app)
		{
			app.Use(async (context, next) =>
			{
				await next();

				if (context.Response.HasStarted || context.Response.StatusCode != StatusCodes.Status200OK)
				{
					return;
				}

				await TryTrackAsync(context);
			});
		}

		public static async Task TryTrackAsync(Microsoft.AspNetCore.Http.HttpContext context)
		{
			if (!HttpMethods.IsGet(context.Request.Method)
				|| context.User.Identity?.IsAuthenticated == true
				|| !IsPublicPagePath(context.Request.Path.Value ?? ""))
			{
				return;
			}

			var dbFactory = context.RequestServices
				.GetRequiredService<IDbContextFactory<AcademyAgainContext>>();
			await TrackAsync(context.Request.Path.Value!, DateTime.Today, dbFactory);
		}

		/// <summary>
		/// Инкремент счётчика дня и пути. Первый визит создаёт строку,
		/// уникальный индекс день+путь защищает от дублей при параллельных
		/// запросах: проигравший гонку повторяет инкремент.
		/// </summary>
		public static async Task TrackAsync(
			string path,
			DateTime day,
			IDbContextFactory<AcademyAgainContext> dbFactory)
		{
			path = NormalizePath(path);

			await using var db = await dbFactory.CreateDbContextAsync();

			var affected = await db.SiteVisits
				.Where(v => v.visit_date == day && v.path == path)
				.ExecuteUpdateAsync(s => s.SetProperty(v => v.hits, v => v.hits + 1));

			if (affected > 0)
			{
				return;
			}

			db.SiteVisits.Add(new SiteVisit { visit_date = day, path = path, hits = 1 });
			try
			{
				await db.SaveChangesAsync();
			}
			catch (DbUpdateException)
			{
				// Гонка: запись создал параллельный запрос — инкрементируем её.
				await db.SiteVisits
					.Where(v => v.visit_date == day && v.path == path)
					.ExecuteUpdateAsync(s => s.SetProperty(v => v.hits, v => v.hits + 1));
			}
		}
	}
}