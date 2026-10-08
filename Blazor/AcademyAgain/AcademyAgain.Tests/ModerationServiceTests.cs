using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Контроль пользователей (ЧАСТЬ 16): редактирование чужых профилей,
	/// мягкие ограничения (закрыть профиль, заглушить общение) и
	/// блокировка аккаунта. Проверяется серверная сторона: правила
	/// обязаны держаться при прямом вызове сервиса, а не только в UI.
	/// </summary>
	[Collection("db")]
	public sealed class ModerationServiceTests(DatabaseFixture db)
	{
		private const int AdminRole = 1;
		private const int TeacherRole = 2;
		private const int StudentRole = 3;
		private const int ModeratorRole = 4;

		private static ProfileEdit ValidEdit() => new()
		{
			LastName = "Иванов",
			FirstName = "Пётр",
			MiddleName = "Ильич",
			// Уникальный: на Users стоит уникальный индекс по email.
			Email = $"mod-{Guid.NewGuid():N}@test.local",
			Contact = "+7 900 000-00-00",
			Bio = "Новое описание.",
			Tagline = "Новый девиз"
		};

		private static (string LastName, string FirstName, string? Bio, string? Tagline, int RoleId) StateOf(string username)
		{
			using var context = new AcademyAgainContext(TestDatabase.Options());
			var user = context.Users.AsNoTracking().Single(u => u.username == username);
			return (user.last_name, user.first_name, user.bio, user.tagline, user.role_id);
		}

		private static (bool Locked, string? Reason, bool Muted, string? MuteReason, int Status) FlagsOf(string username)
		{
			using var context = new AcademyAgainContext(TestDatabase.Options());
			var user = context.Users.AsNoTracking().Single(u => u.username == username);
			return (user.profile_locked, user.profile_lock_reason, user.muted, user.mute_reason, user.status);
		}

		#region Редактирование профиля

		[Fact]
		public async Task Модератор_правит_профиль_студента_и_пишет_в_журнал()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Student, ValidEdit());

			Assert.True(result.Ok, result.Message);
			var state = StateOf("student1");
			Assert.Equal("Иванов", state.LastName);
			Assert.Equal("Пётр", state.FirstName);
			Assert.Equal("Новое описание.", state.Bio);

			using var context = db.NewContext();
			var log = await context.AuditLogs.AsNoTracking()
				.SingleAsync(a => a.action == "moderation.profile_edit");
			Assert.Equal(db.Moderator, log.user_id);
			Assert.Equal(db.Student.ToString(), log.entity_id);
		}

		[Fact]
		public async Task Модератор_не_правит_профиль_администратора()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Admin, ValidEdit());

			Assert.False(result.Ok);
			Assert.Contains("только администратор", result.Message);
			Assert.NotEqual("Иванов", StateOf("admin").LastName);
		}

		[Fact]
		public async Task Администратор_правит_профиль_модератора()
		{
			await db.ResetAsync();

			var result = await db.Moderations("admin")
				.EditProfileAsync(db.Admin, db.Moderator, ValidEdit());

			Assert.True(result.Ok, result.Message);
			Assert.Equal("Иванов", StateOf("moderator1").LastName);
		}

		[Fact]
		public async Task Без_прав_модерации_правка_отклоняется()
		{
			await db.ResetAsync();

			var result = await db.Moderations("student1")
				.EditProfileAsync(db.Student, db.UserId("teacher1"), ValidEdit());

			Assert.False(result.Ok);
			Assert.Contains("Недостаточно прав", result.Message);
		}

		[Fact]
		public async Task Свой_профиль_через_контроль_не_правится()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Moderator, ValidEdit());

			Assert.False(result.Ok);
			Assert.Contains("собственной учётной записи", result.Message);
		}

		[Theory]
		[InlineData("", "Фамилия")]
		[InlineData("Очень длинная фамилия больше пятидесяти символов вот так вот точно хватит", "Фамилия")]
		public async Task Пустая_или_длинная_фамилия_отклоняется(string lastName, string expected)
		{
			await db.ResetAsync();
			var edit = ValidEdit();
			edit.LastName = lastName;

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Student, edit);

			Assert.False(result.Ok);
			Assert.Contains(expected, result.Message);
		}

		[Fact]
		public async Task Email_без_этой_свинки_отклоняется()
		{
			await db.ResetAsync();
			var edit = ValidEdit();
			edit.Email = "почта-без-собаки";

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Student, edit);

			Assert.False(result.Ok);
			Assert.Contains("@", result.Message);
		}

		[Fact]
		public async Task Длинное_описание_отклоняется()
		{
			await db.ResetAsync();
			var edit = ValidEdit();
			edit.Bio = new string('а', 301);

			var result = await db.Moderations("moderator1")
				.EditProfileAsync(db.Moderator, db.Student, edit);

			Assert.False(result.Ok);
			Assert.Contains("300", result.Message);
		}

		#endregion

		#region Закрытие профиля

		[Fact]
		public async Task Закрыть_профиль_можно_только_с_причиной()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Student, true, "   ");

			Assert.False(result.Ok);
			Assert.Contains("причину", result.Message);
			Assert.False(FlagsOf("student1").Locked);
		}

		[Fact]
		public async Task Закрытие_и_открытие_профиля_меняет_флаг_и_причину()
		{
			await db.ResetAsync();

			var closed = await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Student, true, "нецензурный контент");
			Assert.True(closed.Ok, closed.Message);

			var flags = FlagsOf("student1");
			Assert.True(flags.Locked);
			Assert.Equal("нецензурный контент", flags.Reason);

			var reopened = await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Student, false, null);
			Assert.True(reopened.Ok, reopened.Message);

			flags = FlagsOf("student1");
			Assert.False(flags.Locked);
			Assert.Null(flags.Reason);
		}

		[Fact]
		public async Task Повторное_закрытие_отклоняется()
		{
			await db.ResetAsync();
			await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Student, true, "причина");

			var second = await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Student, true, "другая причина");

			Assert.False(second.Ok);
			Assert.Contains("уже закрыт", second.Message);
		}

		[Fact]
		public async Task Закрыть_профиль_администратора_модератору_нельзя()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.SetProfileLockAsync(db.Moderator, db.Admin, true, "причина");

			Assert.False(result.Ok);
			Assert.Contains("только администратор", result.Message);
			Assert.False(FlagsOf("admin").Locked);
		}

		#endregion

		#region Заглушка общения

		[Fact]
		public async Task Заглушить_студента_можно()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.SetMuteAsync(db.Moderator, db.Student, true, "мат в чате");

			Assert.True(result.Ok, result.Message);
			var flags = FlagsOf("student1");
			Assert.True(flags.Muted);
			Assert.Equal("мат в чате", flags.MuteReason);

			using var context = db.NewContext();
			Assert.True(await context.AuditLogs.AsNoTracking()
				.AnyAsync(a => a.action == "moderation.mute"));
		}

		[Fact]
		public async Task Заглушить_преподавателя_нельзя()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.SetMuteAsync(db.Moderator, db.UserId("teacher1"), true, "причина");

			Assert.False(result.Ok);
			Assert.Contains("студента или абитуриента", result.Message);
			Assert.False(FlagsOf("teacher1").Muted);
		}

		[Fact]
		public async Task Разглушка_снимает_флаг_и_причину()
		{
			await db.ResetAsync();
			await db.Moderations("moderator1")
				.SetMuteAsync(db.Moderator, db.Student, true, "мат в чате");

			var result = await db.Moderations("moderator1")
				.SetMuteAsync(db.Moderator, db.Student, false, null);

			Assert.True(result.Ok, result.Message);
			var flags = FlagsOf("student1");
			Assert.False(flags.Muted);
			Assert.Null(flags.MuteReason);
		}

		#endregion

		#region Блокировка аккаунта

		[Fact]
		public async Task Блокировка_и_разблокировка_меняют_статус()
		{
			await db.ResetAsync();

			var banned = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Student, 2);
			Assert.True(banned.Ok, banned.Message);
			Assert.Equal(2, FlagsOf("student1").Status);

			var second = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Student, 2);
			Assert.False(second.Ok);
			Assert.Contains("уже заблокирован", second.Message);

			var unbanned = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Student, 1);
			Assert.True(unbanned.Ok, unbanned.Message);
			Assert.Equal(1, FlagsOf("student1").Status);

			using var context = db.NewContext();
			Assert.Equal(2, await context.AuditLogs.AsNoTracking()
				.CountAsync(a => a.action == "moderation.ban" || a.action == "moderation.unban"));
		}

		[Fact]
		public async Task Недопустимый_статус_отклоняется()
		{
			await db.ResetAsync();

			var result = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Student, 3);

			Assert.False(result.Ok);
			Assert.Contains("Недопустимый", result.Message);
		}

		[Fact]
		public async Task Заблокировать_себя_нельзя()
		{
			await db.ResetAsync();
			var before = FlagsOf("moderator1").Status;

			var result = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Moderator, 2);

			Assert.False(result.Ok);
			Assert.Contains("собственной учётной записи", result.Message);
			Assert.Equal(before, FlagsOf("moderator1").Status);
		}

		[Fact]
		public async Task Заблокировать_администратора_модератору_нельзя()
		{
			await db.ResetAsync();
			var before = FlagsOf("admin").Status;

			var result = await db.Moderations("moderator1")
				.SetStatusAsync(db.Moderator, db.Admin, 2);

			Assert.False(result.Ok);
			Assert.Contains("только администратор", result.Message);
			Assert.Equal(before, FlagsOf("admin").Status);
		}

		#endregion

		#region Служебные проверки ролей

		[Fact]
		public async Task Ролевая_сетка_модерации_соответствует_политике()
		{
			await db.ResetAsync();

			// Сервис страхует те же роли, что политика Moderation в Program.cs.
			Assert.True(ModerationService.CanModerate(AdminRole));
			Assert.True(ModerationService.CanModerate(ModeratorRole));
			Assert.False(ModerationService.CanModerate(StudentRole));
			Assert.False(ModerationService.CanModerate(TeacherRole));
			Assert.False(ModerationService.CanModerate(null));

			// Глушить можно только студента и абитуриента.
			Assert.True(ModerationService.IsMuteable(StudentRole));
			Assert.True(ModerationService.IsMuteable(5));
			Assert.False(ModerationService.IsMuteable(TeacherRole));
			Assert.False(ModerationService.IsMuteable(ModeratorRole));
			Assert.False(ModerationService.IsMuteable(null));
		}

		#endregion
	}
}
