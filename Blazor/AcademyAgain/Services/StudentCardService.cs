using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>
	/// Черновик карточки: данные из профиля плюс то, что дописал студент.
	/// Класс, а не record: страница биндит поля напрямую через @bind.
	/// </summary>
	public class StudentCardDraft
	{
		public int? StudentId { get; set; }

		public string LastName { get; set; } = string.Empty;

		public string FirstName { get; set; } = string.Empty;

		public string? MiddleName { get; set; }

		public DateTime? BirthDate { get; set; }

		public string? Email { get; set; }

		public string? Phone { get; set; }

		public int? Group { get; set; }

		public bool FilledBySelf { get; set; }

		public byte[]? Photo { get; set; }
	}

	/// <summary>
	/// Карточка студента: студент заполняет её сам, без администратора.
	///
	/// Страница отдаёт форму-шаблон, предзаполненную данными учётной записи,
	/// а сервис создаёт запись Student и привязывает её к аккаунту
	/// (user.linked_id). Группа студентом не выбирается — её назначает
	/// академия, поэтому в dto её нет, а при правке поле не трогается.
	///
	/// Проверка роли живёт здесь, а не только в атрибуте страницы: обойти
	/// страницу можно прямым вызовом сервиса.
	/// </summary>
	public class StudentCardService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit,
		CurrentUser currentUser)
	{
		/// <summary>Роль студента.</summary>
		public const int StudentRoleId = 3;

		/// <summary>
		/// Черновик для формы: пустая карточка, предзаполненная из профиля,
		/// либо уже существующая карточка аккаунта.
		/// </summary>
		public async Task<StudentCardDraft?> GetDraftAsync()
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is not int id)
			{
				return null;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var user = await db.Users.AsNoTracking()
				.FirstOrDefaultAsync(u => u.user_id == id);
			if (user is null)
			{
				return null;
			}

			if (user.linked_id is int linkedId)
			{
				var card = await db.Students.AsNoTracking()
					.FirstOrDefaultAsync(s => s.stud_id == linkedId);
				if (card is not null)
				{
					return new StudentCardDraft
					{
						StudentId = card.stud_id,
						LastName = card.last_name,
						FirstName = card.first_name,
						MiddleName = card.middle_name,
						BirthDate = card.birth_date,
						Email = card.email,
						Phone = card.phone,
						Group = card.group,
						FilledBySelf = card.filled_by_self,
						Photo = card.photo
					};
				}
			}

			return new StudentCardDraft
			{
				StudentId = null,
				LastName = user.last_name,
				FirstName = user.first_name,
				MiddleName = user.middle_name,
				BirthDate = null,
				Email = user.email,
				Phone = user.contact,
				Group = null,
				FilledBySelf = false,
				Photo = null
			};
		}

		/// <summary>
		/// Создание карточки самим студентом. Данные ФИО берутся из dto
		/// (предзаполнены из профиля), группа не принимается вовсе.
		/// photo — уже проверенная картинка или null, removePhoto — снять фото.
		/// </summary>
		public async Task<PayrollResult> FillCardAsync(StudentCardDraft draft, byte[]? photo = null)
		{
			if (await CheckStudentRoleAsync() is { } denied)
			{
				return PayrollResult.Fail(denied);
			}
			if (Validate(draft) is { } error)
			{
				return PayrollResult.Fail(error);
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var userId = await currentUser.GetIdAsync();
			if (userId is not int id)
			{
				return PayrollResult.Fail("Пользователь не найден.");
			}

			var user = await db.Users.FirstOrDefaultAsync(u => u.user_id == id);
			if (user is null)
			{
				return PayrollResult.Fail("Пользователь не найден.");
			}
			if (user.linked_id is not null)
			{
				return PayrollResult.Fail("К вашему аккаунту уже привязана карточка студента.");
			}
			if (await db.Students.IgnoreQueryFilters()
					.AnyAsync(s => s.email == draft.Email && s.last_name == draft.LastName && s.first_name == draft.FirstName))
			{
				return PayrollResult.Fail(
					"Карточка с такими фамилией, именем и почтой уже существует. Найдите её в профиле и привяжите.");
			}

			var card = new Student
			{
				last_name = draft.LastName.Trim(),
				first_name = draft.FirstName.Trim(),
				middle_name = Clean(draft.MiddleName),
				birth_date = draft.BirthDate!.Value,
				email = Clean(draft.Email),
				phone = Clean(draft.Phone),
				photo = photo,
				group = null,
				filled_by_self = true,
				is_deleted = false
			};
			db.Students.Add(card);
			await db.SaveChangesAsync();

			user.linked_id = card.stud_id;
			await db.SaveChangesAsync();

			await audit.LogAsync(db, id, "student.card.fill", "Students", card.stud_id.ToString(),
				newValue: FullName(card));
			await db.SaveChangesAsync();

			return PayrollResult.Success("Карточка создана и привязана к вашему аккаунту.");
		}

		/// <summary>
		/// Правка своей карточки. Группу студент менять не может — она
		/// переносится из существующей записи как есть.
		/// photo — новая картинка (null — не менять), removePhoto — снять фото.
		/// </summary>
		public async Task<PayrollResult> UpdateOwnCardAsync(
			StudentCardDraft draft, byte[]? photo = null, bool removePhoto = false)
		{
			if (await CheckStudentRoleAsync() is { } denied)
			{
				return PayrollResult.Fail(denied);
			}
			if (Validate(draft) is { } error)
			{
				return PayrollResult.Fail(error);
			}
			if (draft.StudentId is not int cardId)
			{
				return PayrollResult.Fail("Карточка не найдена.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var userId = await currentUser.GetIdAsync();
			if (userId is not int id)
			{
				return PayrollResult.Fail("Пользователь не найден.");
			}

			var user = await db.Users.AsNoTracking()
				.FirstOrDefaultAsync(u => u.user_id == id);
			if (user is null || user.linked_id != cardId)
			{
				return PayrollResult.Fail("Это не ваша карточка.");
			}

			var card = await db.Students.FirstOrDefaultAsync(s => s.stud_id == cardId);
			if (card is null)
			{
				return PayrollResult.Fail("Карточка не найдена.");
			}

			var before = FullName(card);
			card.last_name = draft.LastName.Trim();
			card.first_name = draft.FirstName.Trim();
			card.middle_name = Clean(draft.MiddleName);
			card.birth_date = draft.BirthDate!.Value;
			card.email = Clean(draft.Email);
			card.phone = Clean(draft.Phone);
			if (removePhoto)
			{
				card.photo = null;
			}
			else if (photo is not null)
			{
				card.photo = photo;
			}
			await db.SaveChangesAsync();

			await audit.LogAsync(db, id, "student.card.update", "Students", card.stud_id.ToString(),
				oldValue: before, newValue: FullName(card));
			await db.SaveChangesAsync();

			return PayrollResult.Success("Карточка сохранена.");
		}

		private static string? Clean(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();

		private static string FullName(Student s)
			=> string.Join(" ", new[] { s.last_name, s.first_name, s.middle_name }
				.Where(x => !string.IsNullOrWhiteSpace(x)));

		private static string? Validate(StudentCardDraft draft)
		{
			if (string.IsNullOrWhiteSpace(draft.LastName) || draft.LastName.Trim().Length > 50)
			{
				return "Фамилия обязательна и не длиннее 50 символов.";
			}
			if (string.IsNullOrWhiteSpace(draft.FirstName) || draft.FirstName.Trim().Length > 50)
			{
				return "Имя обязательно и не длиннее 50 символов.";
			}
			if (draft.MiddleName is { Length: > 50 })
			{
				return "Отчество не длиннее 50 символов.";
			}
			if (draft.BirthDate is not DateTime birth)
			{
				return "Дата рождения обязательна.";
			}
			if (birth < new DateTime(1900, 1, 1) || birth > DateTime.Today)
			{
				return "Дата рождения указана неверно.";
			}
			if (draft.Email is { Length: > 50 })
			{
				return "Электронная почта не длиннее 50 символов.";
			}
			if (draft.Phone is { Length: > 16 })
			{
				return "Телефон не длиннее 16 символов.";
			}
			return null;
		}

		/// <summary>Текст отказа для не-студента или null, если роль подходит.</summary>
		private async Task<string?> CheckStudentRoleAsync()
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is not int id)
			{
				return "Пользователь не найден.";
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var roleId = await db.Users.AsNoTracking()
				.Where(u => u.user_id == id)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			return roleId == StudentRoleId
				? null
				: "Карточку студента заполняет только студент.";
		}
	}
}
