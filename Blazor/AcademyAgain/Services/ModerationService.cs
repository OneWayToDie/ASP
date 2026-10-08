using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Результат операции модерации: сообщение для страницы и признак успеха.</summary>
	public sealed record ModerationResult(bool Ok, string Message)
	{
		public static ModerationResult Success(string message) => new(true, message);

		public static ModerationResult Fail(string message) => new(false, message);
	}

	/// <summary>
	/// Данные формы редактирования чужого профиля. Пустые строки означают
	/// «очистить», для фото и баннера есть отдельные флаги: там пусто —
	/// это не «ничего не менять», а «удалить». Свойства изменяемые —
	/// страница привязывает к ним поля формы через @bind.
	/// </summary>
	public sealed class ProfileEdit
	{
		public string LastName { get; set; } = string.Empty;
		public string FirstName { get; set; } = string.Empty;
		public string? MiddleName { get; set; }
		public string? Email { get; set; }
		public string? Contact { get; set; }
		public string? Bio { get; set; }
		public string? Tagline { get; set; }
		public byte[]? Photo { get; set; }
		public bool ClearPhoto { get; set; }
		public byte[]? Banner { get; set; }
		public bool ClearBanner { get; set; }
	}

	/// <summary>
	/// Контроль пользователей: редактирование чужих профилей, мягкие
	/// ограничения (закрыть заполнение профиля, заглушить общение) и
	/// блокировка аккаунта. Логика вынесена из .razor, чтобы проверки
	/// прав нельзя было обойти прямым вызовом компонента и чтобы они
	/// покрывались тестами.
	///
	/// Правила (задача заказчика, ЧАСТЬ 16):
	///   - модератор и админ делают всё, кроме админских аккаунтов —
	///     их правит только админ (проверка на сервере, не только в UI);
	///   - заглушить общение можно только студенту и абитуриенту:
	///     это заготовка под будущий чат ученик-учитель, сейчас флаг
	///     действует в support-чате;
	///   - закрыть заполнение профиля можно любому не-админу: человек
	///     остаётся в системе, но описания и фото сам не меняет.
	/// </summary>
	public class ModerationService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit)
	{
		public const int AdminRoleId = 1;
		public const int ModeratorRoleId = 4;

		/// <summary>Роли, которым можно заглушить общение: student (3), candidate (5).</summary>
		public static readonly int[] MuteableRoleIds = { 3, 5 };

		/// <summary>Есть ли у аккаунта право на операции модерации.</summary>
		public static bool CanModerate(int? roleId) =>
			roleId is AdminRoleId or ModeratorRoleId;

		/// <summary>Можно ли этому пользователю заглушить общение.</summary>
		public static bool IsMuteable(int? roleId) =>
			roleId is int role && MuteableRoleIds.Contains(role);

		/// <summary>
		/// Общая проверка для всех операций: актор — модератор или админ,
		/// цель существует, цель не админ (если актор не админ) и цель —
		/// не сам актор (иначе можно заглушить или заблокировать себя).
		/// </summary>
		private static async Task<(User? Actor, User? Target, string? Error)> GuardAsync(
			AcademyAgainContext db, int actorId, int userId)
		{
			if (actorId <= 0)
			{
				return (null, null, "Войдите под учётной записью.");
			}

			var actor = await db.Users.FindAsync(actorId);
			if (actor is null || !CanModerate(actor.role_id))
			{
				return (null, null, "Недостаточно прав для контроля пользователей.");
			}

			if (userId <= 0)
			{
				return (actor, null, "Пользователь не найден.");
			}

			if (userId == actorId)
			{
				return (actor, null, "Нельзя применить это к собственной учётной записи.");
			}

			var target = await db.Users.FindAsync(userId);
			if (target is null)
			{
				return (actor, null, "Пользователь не найден.");
			}

			if (target.role_id == AdminRoleId && actor.role_id != AdminRoleId)
			{
				return (actor, null, "Учётную запись администратора может править только администратор.");
			}

			return (actor, target, null);
		}

		private static string? ValidateContact(string? email, string? contact)
		{
			if (email is { Length: > 100 })
			{
				return "Email слишком длинный (максимум 100 символов).";
			}
			if (!string.IsNullOrWhiteSpace(email) && !email.Contains('@'))
			{
				return "Email должен содержать «@».";
			}
			if (contact is { Length: > 100 })
			{
				return "Контакт слишком длинный (максимум 100 символов).";
			}
			return null;
		}

		/// <summary>
		/// Редактирование чужого профиля: ФИО, контакты, описание, тэглайн,
		/// аватар и баннер. Пустые строки стирают значение — как и флаги
		/// ClearPhoto/ClearBanner. Всё пишется в журнал аудита.
		/// </summary>
		public async Task<ModerationResult> EditProfileAsync(int actorId, int userId, ProfileEdit edit)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var (actor, target, error) = await GuardAsync(db, actorId, userId);
			if (error is not null || target is null || actor is null)
			{
				return ModerationResult.Fail(error ?? "Пользователь не найден.");
			}

			var lastName = edit.LastName?.Trim() ?? string.Empty;
			var firstName = edit.FirstName?.Trim() ?? string.Empty;
			if (lastName.Length is 0 or > 50)
			{
				return ModerationResult.Fail("Фамилия обязательна и не длиннее 50 символов.");
			}
			if (firstName.Length is 0 or > 50)
			{
				return ModerationResult.Fail("Имя обязательно и не длиннее 50 символов.");
			}

			var middleName = string.IsNullOrWhiteSpace(edit.MiddleName) ? null : edit.MiddleName.Trim();
			if (middleName is { Length: > 50 })
			{
				return ModerationResult.Fail("Отчество не длиннее 50 символов.");
			}

			var email = string.IsNullOrWhiteSpace(edit.Email) ? null : edit.Email.Trim();
			var contact = string.IsNullOrWhiteSpace(edit.Contact) ? null : edit.Contact.Trim();
			var contactError = ValidateContact(email, contact);
			if (contactError is not null)
			{
				return ModerationResult.Fail(contactError);
			}

			var bio = edit.Bio?.Trim();
			if (bio is { Length: > 300 })
			{
				return ModerationResult.Fail("Описание не длиннее 300 символов.");
			}
			var tagline = edit.Tagline?.Trim();
			if (tagline is { Length: > 80 })
			{
				return ModerationResult.Fail("Тэглайн не длиннее 80 символов.");
			}

			if (edit.Photo is { } photo && photo.Length > 5_000_000)
			{
				return ModerationResult.Fail("Аватар слишком большой (максимум 5 МБ).");
			}
			if (edit.Photo is { } photoCheck && Photo.DataSrc(photoCheck) is null)
			{
				return ModerationResult.Fail("Аватар: неподдерживаемый формат изображения.");
			}
			if (edit.Banner is { } banner && banner.Length > 5_000_000)
			{
				return ModerationResult.Fail("Баннер слишком большой (максимум 5 МБ).");
			}
			if (edit.Banner is { } bannerCheck && Photo.DataSrc(bannerCheck) is null)
			{
				return ModerationResult.Fail("Баннер: неподдерживаемый формат изображения.");
			}

			var before = new List<string>
			{
				$"{target.last_name} {target.first_name} {target.middle_name}".Trim(),
				target.email ?? "—",
				target.contact ?? "—",
				$"описание: {target.bio ?? "пусто"}",
				$"тэглайн: {target.tagline ?? "пусто"}",
				$"аватар: {(target.photo is { Length: > 0 } ? "есть" : "нет")}",
				$"баннер: {(target.banner is { Length: > 0 } ? "есть" : "нет")}"
			};

			target.last_name = lastName;
			target.first_name = firstName;
			target.middle_name = middleName;
			target.email = email;
			target.contact = contact;
			target.bio = string.IsNullOrWhiteSpace(bio) ? null : bio;
			target.tagline = string.IsNullOrWhiteSpace(tagline) ? null : tagline;
			if (edit.Photo is not null)
			{
				target.photo = edit.Photo;
			}
			if (edit.ClearPhoto)
			{
				target.photo = null;
			}
			if (edit.Banner is not null)
			{
				target.banner = edit.Banner;
			}
			if (edit.ClearBanner)
			{
				target.banner = null;
			}

			var after = new List<string>
			{
				$"{target.last_name} {target.first_name} {target.middle_name}".Trim(),
				target.email ?? "—",
				target.contact ?? "—",
				$"описание: {target.bio ?? "пусто"}",
				$"тэглайн: {target.tagline ?? "пусто"}",
				$"аватар: {(target.photo is { Length: > 0 } ? "есть" : "нет")}",
				$"баннер: {(target.banner is { Length: > 0 } ? "есть" : "нет")}"
			};

			await audit.LogAsync(db, actor.user_id, "moderation.profile_edit", "User",
				target.user_id.ToString(),
				oldValue: string.Join("; ", before),
				newValue: string.Join("; ", after));
			await db.SaveChangesAsync();

			return ModerationResult.Success($"Профиль пользователя {target.username} обновлён.");
		}

		/// <summary>
		/// Закрыть/открыть заполнение профиля. При закрытии причина
		/// обязательна — человек должен понимать, за что его «заморозили».
		/// </summary>
		public async Task<ModerationResult> SetProfileLockAsync(int actorId, int userId, bool locked, string? reason)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var (actor, target, error) = await GuardAsync(db, actorId, userId);
			if (error is not null || target is null || actor is null)
			{
				return ModerationResult.Fail(error ?? "Пользователь не найден.");
			}

			reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
			if (locked && reason is null)
			{
				return ModerationResult.Fail("Укажите причину закрытия профиля.");
			}
			if (reason is { Length: > 500 })
			{
				return ModerationResult.Fail("Причина слишком длинная (максимум 500 символов).");
			}
			if (target.profile_locked == locked)
			{
				return ModerationResult.Fail(locked
					? "Профиль этого пользователя уже закрыт."
					: "Профиль этого пользователя и так открыт.");
			}

			var oldReason = target.profile_lock_reason;
			target.profile_locked = locked;
			target.profile_lock_reason = locked ? reason : null;
			target.profile_locked_by = locked ? actor.user_id : null;

			await audit.LogAsync(db, actor.user_id,
				locked ? "moderation.profile_lock" : "moderation.profile_unlock",
				"User", target.user_id.ToString(),
				oldValue: locked ? "открыт" : $"закрыт, причина: {oldReason}",
				newValue: locked ? $"закрыт, причина: {reason}" : "открыт");
			await db.SaveChangesAsync();

			return ModerationResult.Success(locked
				? $"Заполнение профиля пользователя {target.username} закрыто."
				: $"Заполнение профиля пользователя {target.username} открыто.");
		}

		/// <summary>
		/// Заглушить/разглушить общение. Только студент и абитуриент —
		/// остальным кнопка не показывается, и здесь это тоже проверяется.
		/// </summary>
		public async Task<ModerationResult> SetMuteAsync(int actorId, int userId, bool muted, string? reason)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var (actor, target, error) = await GuardAsync(db, actorId, userId);
			if (error is not null || target is null || actor is null)
			{
				return ModerationResult.Fail(error ?? "Пользователь не найден.");
			}

			if (!IsMuteable(target.role_id))
			{
				return ModerationResult.Fail("Общение можно заглушить только у студента или абитуриента.");
			}

			reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
			if (muted && reason is null)
			{
				return ModerationResult.Fail("Укажите причину заглушки.");
			}
			if (reason is { Length: > 500 })
			{
				return ModerationResult.Fail("Причина слишком длинная (максимум 500 символов).");
			}
			if (target.muted == muted)
			{
				return ModerationResult.Fail(muted
					? "Пользователь уже заглушён."
					: "Пользователь и так может общаться.");
			}

			var oldReason = target.mute_reason;
			target.muted = muted;
			target.mute_reason = muted ? reason : null;
			target.muted_by = muted ? actor.user_id : null;

			await audit.LogAsync(db, actor.user_id,
				muted ? "moderation.mute" : "moderation.unmute",
				"User", target.user_id.ToString(),
				oldValue: muted ? "может общаться" : $"заглушён, причина: {oldReason}",
				newValue: muted ? $"заглушён, причина: {reason}" : "может общаться");
			await db.SaveChangesAsync();

			return ModerationResult.Success(muted
				? $"Общение пользователя {target.username} заглушено."
				: $"Общение пользователя {target.username} разрешено.");
		}

		/// <summary>
		/// Блокировка/разблокировка аккаунта (status 2/1) — перенесено из
		/// UserManager в контроль пользователей. Вход закрывается сразу:
		/// OnValidatePrincipal отзывает cookie на следующем запросе.
		/// </summary>
		public async Task<ModerationResult> SetStatusAsync(int actorId, int userId, int status)
		{
			if (status is not (1 or 2))
			{
				return ModerationResult.Fail("Недопустимый статус.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var (actor, target, error) = await GuardAsync(db, actorId, userId);
			if (error is not null || target is null || actor is null)
			{
				return ModerationResult.Fail(error ?? "Пользователь не найден.");
			}

			if (target.status == status)
			{
				return ModerationResult.Fail(status == 2
					? "Пользователь уже заблокирован."
					: "Пользователь и так активен.");
			}

			var oldLabel = target.status == 0 ? "ожидает подтверждения"
				: target.status == 1 ? "активен" : "заблокирован";
			target.status = status;
			var newLabel = status == 1 ? "активен" : "заблокирован";

			await audit.LogAsync(db, actor.user_id,
				status == 2 ? "moderation.ban" : "moderation.unban",
				"User", target.user_id.ToString(),
				oldValue: oldLabel, newValue: newLabel);
			await db.SaveChangesAsync();

			return ModerationResult.Success(status == 2
				? $"Пользователь {target.username} заблокирован."
				: $"Пользователь {target.username} разблокирован.");
		}
	}
}
