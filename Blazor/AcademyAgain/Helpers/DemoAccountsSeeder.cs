using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Helpers
{
	/// <summary>
	/// По одному демо-аккаунту на каждый тип пользователя, чтобы можно было
	/// зайти под каждой ролью и не искать пароль в хешах. Учётные данные лежат
	/// в файле пользователей на рабочем столе.
	/// Учебный проект: пароли тут намеренно простые и общие. В боевой системе
	/// такие аккаунты и пароль вида Demo2026! недопустимы, см. часть 10 плана.
	/// </summary>
	public static class DemoAccountsSeeder
	{
		public const string DefaultPassword = "Demo2026!";

		public static async Task SeedAsync(AcademyAgainContext context)
		{
			var accounts = new (int Role, string Login, string Last, string First, string Middle)[]
			{
				(2, "teacher1", "Иванова", "Мария", "Петровна"),
				(3, "student1", "Сидоров", "Артём", "Игоревич"),
				(4, "moderator1", "Кузнецова", "Ольга", "Викторовна"),
				(5, "candidate1", "Фомин", "Илья", "Андреевич"),
				(6, "aspirant1", "Гусева", "Дарья", "Сергеевна"),
				(8, "accountant1", "Белова", "Вера", "Игоревна"),
				(9, "marketing1", "Тарасов", "Павел", "Олегович"),
				(10, "tutor1", "Кириллова", "Алина", "Дмитриевна"),
				(11, "engineer1", "Морозов", "Иван", "Алексеевич"),
				(12, "employer1", "Орлов", "Дмитрий", "Петрович")
			};

			var existing = await context.Users.AsNoTracking()
				.Where(u => accounts.Select(a => a.Login).Contains(u.username))
				.Select(u => u.username)
				.ToHashSetAsync();

			foreach (var a in accounts)
			{
				if (existing.Contains(a.Login))
				{
					continue;
				}

				context.Users.Add(new User
				{
					username = a.Login,
					password_hash = AuthStore.HashPassword(DefaultPassword),
					role_id = a.Role,
					status = 1,
					last_name = a.Last,
					first_name = a.First,
					middle_name = a.Middle,
					email = $"{a.Login}@academy.local"
				});
			}

			await context.SaveChangesAsync();
		}
	}
}
