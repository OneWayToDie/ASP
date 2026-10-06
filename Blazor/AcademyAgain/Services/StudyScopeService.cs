using AcademyAgain.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Студенческий контекст: карточка и её группа.</summary>
	public sealed record StudentScope(int StudentId, int? GroupId);

	/// <summary>
	/// Резолвит «кто я как студент» для окон учебного процесса: карточка по
	/// linked_id и её группа. Не-студентам возвращает null — страницы тогда
	/// работают в обычном режиме Teaching без зажатия на группу.
	///
	/// Роль читается из БД, а не из claim: тесты FakeAuthState кладут только
	/// логин, и проверка по role_id работает и там, и в cookie-сессии.
	/// </summary>
	public class StudyScopeService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuthenticationStateProvider auth)
	{
		private bool _resolved;
		private StudentScope? _scope;
		private bool _isStudent;

		/// <summary>Контекст студента или null, если текущий пользователь не студент.</summary>
		public async Task<StudentScope?> GetAsync()
		{
			if (_resolved)
			{
				return _scope;
			}
			_resolved = true;

			var state = await auth.GetAuthenticationStateAsync();
			var username = state.User.Identity?.Name;
			if (string.IsNullOrWhiteSpace(username))
			{
				return null;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var user = await db.Users.AsNoTracking()
				.Where(u => u.username == username)
				.Select(u => new { u.role_id, u.linked_id })
				.FirstOrDefaultAsync();
			if (user is null || user.role_id != StudentCardService.StudentRoleId)
			{
				return null;
			}
			_isStudent = true;

			if (user.linked_id is int linkedId)
			{
				var group = await db.Students.AsNoTracking()
					.Where(s => s.stud_id == linkedId)
					.Select(s => (int?)s.group)
					.FirstOrDefaultAsync();
				_scope = new StudentScope(linkedId, group);
			}
			return _scope;
		}

		/// <summary>Текущий пользователь — студент (даже без карточки).</summary>
		public async Task<bool> IsStudentAsync()
		{
			await GetAsync();
			return _isStudent;
		}

		/// <summary>
		/// Студенту виден профиль одногруппника или собственный. Преподавателю
		/// и админу — любой профиль.
		/// </summary>
		public async Task<bool> CanViewStudentAsync(int studentId)
		{
			var scope = await GetAsync();
			if (!_isStudent)
			{
				return true;
			}
			if (scope is null)
			{
				return false;
			}
			if (scope.StudentId == studentId)
			{
				return true;
			}
			if (scope.GroupId is not int groupId)
			{
				return false;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.Students.AsNoTracking()
				.AnyAsync(s => s.stud_id == studentId && s.group == groupId);
		}

		/// <summary>Студенту видна только его группа; не-студенту — любая.</summary>
		public async Task<bool> CanViewGroupAsync(int groupId)
		{
			var scope = await GetAsync();
			return !_isStudent || scope?.GroupId == groupId;
		}

		/// <summary>Занятие относится к группе студента.</summary>
		public async Task<bool> CanViewLessonAsync(long lessonId)
		{
			var scope = await GetAsync();
			if (!_isStudent)
			{
				return true;
			}
			if (scope?.GroupId is not int groupId)
			{
				return false;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.Schedule.AsNoTracking()
				.AnyAsync(s => s.lesson_id == lessonId && s.group == groupId);
		}
	}
}
