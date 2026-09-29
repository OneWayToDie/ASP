using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Базовые курсы и реквизиты. Состав курсов собран из живой БД
	/// 29.09.2026: направление -> все его дисциплины, крупное направление
	/// «Разработка ПО» (24 дисциплины) разбито на 6 программ, потому что
	/// 24 предмета в одном курсе — это шесть разных программ.
	///
	/// Цена ЗАГЛУШЕЧНАЯ: 250 ₽ за академический час, округление до 1000 ₽,
	/// ровно половина вверх (98 ч -> 25 000). Настоящие цены ставит admin
	/// или работодатель на /admin/student-payments, уже выставленные счёты
	/// цену не меняют — в счёте лежит снимок.
	///
	/// Сид идемпотентен: если курсы уже есть, ничего не трогает.
	/// </summary>
	public static class CourseSeeder
	{
		private static readonly (int Direction, string Name, decimal Price, int[] Disciplines)[] Courses =
		{
			(1, "C++: основы и ООП", 42000m, [1, 2, 3, 5]),
			(1, "C# и разработка приложений на .NET", 25000m, [4, 6, 7, 11]),
			(1, "Веб-разработка на ASP.NET и фронтенд", 26000m, [12, 36, 14, 15, 37]),
			(1, "PHP, MySQL, NodeJS и React", 21000m, [16, 17, 18, 19]),
			(1, "Java и облачные технологии", 20000m, [35, 38, 10]),
			(1, "Системное и сетевое администрирование", 46000m, [8, 9, 31, 32, 34]),
			(2, "Сетевые технологии и системное администрирование", 70000m, [27, 28, 29, 30, 31, 32, 33, 34]),
			(3, "Компьютерная графика и дизайн", 47000m, [20, 21, 22, 23, 25, 26]),
			(4, "РПО", 62000m, [3, 8, 9, 10, 13, 14, 15, 16]),
			(5, "1С: программирование и администрирование", 64000m, [1, 2, 3, 5, 7, 8, 9, 10]),
			(6, "back-end разработка", 38000m, [3, 8, 9, 10, 14, 15, 16]),
			(7, "DevOps-инженерия", 48000m, [3, 9, 10, 32, 33, 34]),
			(8, "GameDev Junior", 27000m, [3, 8, 9, 10, 16]),
			(9, "Motion design", 61000m, [3, 4, 6, 7, 8, 9, 10, 11, 12, 14, 15]),
			(10, "SEO-специалист", 32000m, [14, 15, 16, 17, 18, 19])
		};

		public static async Task SeedAsync(AcademyAgainContext context)
		{
			if (!await context.Courses.AnyAsync())
			{
				foreach (var draft in Courses)
				{
					context.Courses.Add(new Course
					{
						name = draft.Name,
						direction_id = draft.Direction,
						price = draft.Price,
						is_deleted = false
					});
				}
				// course_id раздаётся только после вставки, а навигационных
				// свойств в моделях этого проекта нет — связи добавляем вторым шагом.
				await context.SaveChangesAsync();

				// Курс ищется по названию, а не по позиции в массиве: идентификаторы
				// после удаления и повторного сида продолжатся с нового значения, и
				// пара «позиция -> course_id» разъехалась бы.
				var courses = await context.Courses.AsNoTracking()
					.ToDictionaryAsync(c => c.name, c => c.course_id);

				foreach (var draft in Courses)
				{
					if (!courses.TryGetValue(draft.Name, out var courseId))
					{
						continue;
					}

					foreach (var disciplineId in draft.Disciplines)
					{
						context.CourseDisciplines.Add(new CourseDiscipline
						{
							course_id = courseId,
							discipline_id = disciplineId,
							is_deleted = false
						});
					}
				}
			}

			// Реквизиты: одна строка, создаётся пустой. Заполняет admin
			// или работодатель на странице оплаты обучения.
			if (!await context.OrgSettings.AnyAsync())
			{
				context.OrgSettings.Add(new OrgSettings { setting_id = OrgSettings.SingletonId });
			}

			await context.SaveChangesAsync();
		}
	}
}
