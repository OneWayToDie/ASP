using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Файл, присланный студентом в форме сдачи.</summary>
	public sealed record HomeworkFileInput(string FileName, byte[] Content);

	/// <summary>Форма задания: страница биндит поля напрямую через @bind.</summary>
	public class HomeworkDraft
	{
		public long? HomeworkId { get; set; }

		public long LessonId { get; set; }

		public string Title { get; set; } = string.Empty;

		public string? Description { get; set; }

		public DateTime? DueDate { get; set; }
	}

	/// <summary>Файл сдачи для показа и скачивания.</summary>
	public sealed record HomeworkFileInfo(long FileId, string FileName, int SizeBytes);

	/// <summary>Одна сдача в списке преподавателя.</summary>
	public sealed record HomeworkSubmissionRow(
		long SubmissionId,
		string StudentName,
		DateTime SubmittedAt,
		string? GithubUrl,
		string? Comment,
		IReadOnlyList<HomeworkFileInfo> Files);

	/// <summary>Строка списка заданий (преподавательский и студенческий вид).</summary>
	public sealed class HomeworkRow
	{
		public long HomeworkId { get; init; }

		public long LessonId { get; init; }

		public string Title { get; init; } = string.Empty;

		public string? Description { get; init; }

		public DateTime? DueDate { get; init; }

		/// <summary>Дисциплина и дата занятия, к которому привязано задание.</summary>
		public string LessonLabel { get; init; } = string.Empty;

		public string GroupLabel { get; init; } = string.Empty;

		public int SubmissionCount { get; init; }

		/// <summary>Своя сдача — только у студента.</summary>
		public HomeworkSubmissionRow? MySubmission { get; init; }

		public bool IsMine => MySubmission is not null;
	}

	/// <summary>Пункт выпадающего списка занятий на форме создания задания.</summary>
	public sealed record HomeworkLessonOption(long LessonId, string Label);

	/// <summary>
	/// Домашние задания: преподаватель создаёт задание к занятию, студент
	/// сдаёт ссылку на GitHub и/или файлы, преподаватель скачивает файлы
	/// без оценок. Дедлайн информационный — после него сдача не блокируется.
	///
	/// Роль читается из БД (как в StudyScopeService), чтобы проверка работала
	/// и в cookie-сессии, и в тестах с FakeAuthState.
	/// </summary>
	public class HomeworkService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit,
		CurrentUser currentUser,
		StudyScopeService studyScope)
	{
		/// <summary>Роли, которым доступно ведение заданий (политика Teaching).</summary>
		private static readonly int[] TeachingRoleIds = [1, 2, 4];

		/// <summary>Роль студента.</summary>
		private const int StudentRoleId = 3;

		/// <summary>Максимальный размер одного файла — 20 МБ.</summary>
		public const long MaxFileSizeBytes = 20_000_000;

		/// <summary>Максимум файлов в одной сдаче.</summary>
		public const int MaxFilesPerSubmission = 10;

		/// <summary>Разрешённые расширения файлов сдачи.</summary>
		public static readonly string[] AllowedExtensions =
		[
			".cs", ".csproj", ".sln", ".py", ".js", ".ts", ".java",
			".cpp", ".h", ".hpp", ".html", ".css", ".json", ".xml",
			".md", ".txt", ".zip", ".rar", ".7z"
		];

		/// <summary>
		/// Список заданий для текущего пользователя: преподаватель видит все,
		/// студент — задания своей группы плюс свою сдачу.
		/// </summary>
		public async Task<List<HomeworkRow>> ListAsync()
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is null)
			{
				return [];
			}
			var roleId = await GetRoleIdAsync(userId.Value);

			await using var db = await dbFactory.CreateDbContextAsync();

			int? studentId = null;
			int? groupId = null;
			if (roleId == StudentRoleId)
			{
				var scope = await studyScope.GetAsync();
				if (scope is null || scope.GroupId is null)
				{
					return [];
				}
				studentId = scope.StudentId;
				groupId = scope.GroupId;
			}
			else if (roleId is null || !Array.Exists(TeachingRoleIds, r => r == roleId.Value))
			{
				return [];
			}

			var homeworks = await db.Homeworks.AsNoTracking()
				.OrderByDescending(h => h.due_date)
				.ThenByDescending(h => h.homework_id)
				.ToListAsync();
			var lessons = await db.Schedule.AsNoTracking()
				.ToDictionaryAsync(s => s.lesson_id);
			var disciplines = await db.Disciplines.AsNoTracking()
				.ToDictionaryAsync(d => d.discipline_id);
			var groups = await db.Groups.AsNoTracking()
				.ToDictionaryAsync(g => g.group_id);

			if (groupId is int gid)
			{
				homeworks = homeworks
					.Where(h => lessons.TryGetValue(h.lesson_id, out var l) && l.group == gid)
					.ToList();
			}

			var homeworkIds = homeworks.Select(h => h.homework_id).ToList();
			var submissions = await db.HomeworkSubmissions.AsNoTracking()
				.Where(s => homeworkIds.Contains(s.homework_id))
				.ToListAsync();

			List<HomeworkFile> files;
			if (studentId is int sid)
			{
				var mySubmissionIds = submissions
					.Where(s => s.student_id == sid)
					.Select(s => s.submission_id)
					.ToList();
				files = await db.HomeworkFiles.AsNoTracking()
					.Where(f => mySubmissionIds.Contains(f.submission_id))
					.ToListAsync();
			}
			else
			{
				files = [];
			}

			return homeworks.Select(h =>
			{
				lessons.TryGetValue(h.lesson_id, out var lesson);
				var mine = studentId is int sid2
					? submissions.FirstOrDefault(s => s.homework_id == h.homework_id && s.student_id == sid2)
					: null;
				return new HomeworkRow
				{
					HomeworkId = h.homework_id,
					LessonId = h.lesson_id,
					Title = h.title,
					Description = h.description,
					DueDate = h.due_date,
					LessonLabel = LessonLabel(lesson, disciplines),
					GroupLabel = lesson is not null && groups.TryGetValue(lesson.group, out var g)
						? GroupLabel(g)
						: string.Empty,
					SubmissionCount = submissions.Count(s => s.homework_id == h.homework_id),
					MySubmission = mine is null
						? null
						: new HomeworkSubmissionRow(
							mine.submission_id,
							string.Empty,
							mine.submitted_at,
							mine.github_url,
							mine.comment,
							files
								.Where(f => f.submission_id == mine.submission_id)
								.Select(f => new HomeworkFileInfo(f.file_id, f.file_name, f.size_bytes))
								.ToList())
				};
			}).ToList();
		}

		/// <summary>Черновик для формы создания: пустое задание к выбранному занятию.</summary>
		public HomeworkDraft DraftForLesson(long lessonId)
			=> new() { LessonId = lessonId };

		/// <summary>Черновик существующего задания для правки или null.</summary>
		public async Task<HomeworkDraft?> GetDraftAsync(long homeworkId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var hw = await db.Homeworks.AsNoTracking()
				.FirstOrDefaultAsync(h => h.homework_id == homeworkId);
			return hw is null
				? null
				: new HomeworkDraft
				{
					HomeworkId = hw.homework_id,
					LessonId = hw.lesson_id,
					Title = hw.title,
					Description = hw.description,
					DueDate = hw.due_date
				};
		}

		/// <summary>Занятия для выпадающего списка на форме создания/правки.</summary>
		public async Task<List<HomeworkLessonOption>> LessonOptionsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var lessons = await db.Schedule.AsNoTracking()
				.OrderBy(s => s.date)
				.ThenBy(s => s.lesson_id)
				.ToListAsync();
			var disciplines = await db.Disciplines.AsNoTracking()
				.ToDictionaryAsync(d => d.discipline_id);
			var groups = await db.Groups.AsNoTracking()
				.ToDictionaryAsync(g => g.group_id);

			return lessons.Select(s =>
			{
				var parts = new List<string>();
				if (disciplines.TryGetValue(s.discipline, out var d)
					&& !string.IsNullOrWhiteSpace(d.discipline_name))
				{
					parts.Add(d.discipline_name);
				}
				if (groups.TryGetValue(s.group, out var g))
				{
					parts.Add(GroupLabel(g));
				}
				if (s.date is DateTime date)
				{
					parts.Add(date.ToString("dd.MM.yyyy"));
				}
				if (s.time is TimeSpan time)
				{
					parts.Add(time.ToString(@"hh\:mm"));
				}
				var label = parts.Count > 0
					? string.Join(", ", parts)
					: $"Занятие №{s.lesson_id}";
				return new HomeworkLessonOption(s.lesson_id, $"№{s.lesson_id} — {label}");
			}).ToList();
		}

		/// <summary>Создание задания преподавателем.</summary>
		public async Task<PayrollResult> CreateAsync(HomeworkDraft draft)
		{
			if (await CheckTeachingRoleAsync() is { } denied)
			{
				return PayrollResult.Fail(denied);
			}
			if (Validate(draft) is { } error)
			{
				return PayrollResult.Fail(error);
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			if (!await db.Schedule.AnyAsync(s => s.lesson_id == draft.LessonId))
			{
				return PayrollResult.Fail("Занятие не найдено.");
			}

			var hw = new Homework
			{
				lesson_id = draft.LessonId,
				title = draft.Title.Trim(),
				description = Clean(draft.Description),
				due_date = draft.DueDate,
				created_by = await currentUser.GetIdAsync(),
				is_deleted = false
			};
			db.Homeworks.Add(hw);
			await db.SaveChangesAsync();

			await audit.LogAsync(db, await currentUser.GetIdAsync(),
				"homework.create", "Homeworks", hw.homework_id.ToString(),
				newValue: hw.title);
			await db.SaveChangesAsync();

			return PayrollResult.Success("Задание создано.");
		}

		/// <summary>Правка задания.</summary>
		public async Task<PayrollResult> UpdateAsync(HomeworkDraft draft)
		{
			if (await CheckTeachingRoleAsync() is { } denied)
			{
				return PayrollResult.Fail(denied);
			}
			if (Validate(draft) is { } error)
			{
				return PayrollResult.Fail(error);
			}
			if (draft.HomeworkId is not long homeworkId)
			{
				return PayrollResult.Fail("Задание не найдено.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var hw = await db.Homeworks.FirstOrDefaultAsync(h => h.homework_id == homeworkId);
			if (hw is null)
			{
				return PayrollResult.Fail("Задание не найдено.");
			}
			if (!await db.Schedule.AnyAsync(s => s.lesson_id == draft.LessonId))
			{
				return PayrollResult.Fail("Занятие не найдено.");
			}

			var before = hw.title;
			hw.lesson_id = draft.LessonId;
			hw.title = draft.Title.Trim();
			hw.description = Clean(draft.Description);
			hw.due_date = draft.DueDate;
			await db.SaveChangesAsync();

			await audit.LogAsync(db, await currentUser.GetIdAsync(),
				"homework.update", "Homeworks", hw.homework_id.ToString(),
				oldValue: before, newValue: hw.title);
			await db.SaveChangesAsync();

			return PayrollResult.Success("Задание сохранено.");
		}

		/// <summary>Мягкое удаление задания: сдачи остаются в базе.</summary>
		public async Task<PayrollResult> DeleteAsync(long homeworkId)
		{
			if (await CheckTeachingRoleAsync() is { } denied)
			{
				return PayrollResult.Fail(denied);
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var hw = await db.Homeworks.FirstOrDefaultAsync(h => h.homework_id == homeworkId);
			if (hw is null)
			{
				return PayrollResult.Fail("Задание не найдено.");
			}

			hw.is_deleted = true;
			await db.SaveChangesAsync();

			await audit.LogAsync(db, await currentUser.GetIdAsync(),
				"homework.delete", "Homeworks", hw.homework_id.ToString(),
				oldValue: hw.title);
			await db.SaveChangesAsync();

			return PayrollResult.Success("Задание удалено.");
		}

		/// <summary>Сдачи задания для страницы преподавателя или null, если задания нет.</summary>
		public async Task<List<HomeworkSubmissionRow>?> SubmissionsAsync(long homeworkId)
		{
			if (await CheckTeachingRoleAsync() is not null)
			{
				return null;
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			if (!await db.Homeworks.AnyAsync(h => h.homework_id == homeworkId))
			{
				return null;
			}

			var submissions = await db.HomeworkSubmissions.AsNoTracking()
				.Where(s => s.homework_id == homeworkId)
				.OrderBy(s => s.submitted_at)
				.ToListAsync();
			var studentIds = submissions.Select(s => s.student_id).ToList();
			var students = await db.Students.AsNoTracking()
				.Where(s => studentIds.Contains(s.stud_id))
				.ToDictionaryAsync(s => s.stud_id);
			var submissionIds = submissions.Select(s => s.submission_id).ToList();
			var allFiles = await db.HomeworkFiles.AsNoTracking()
				.Where(f => submissionIds.Contains(f.submission_id))
				.ToListAsync();

			return submissions.Select(s => new HomeworkSubmissionRow(
				s.submission_id,
				students.TryGetValue(s.student_id, out var st)
					? FullName(st)
					: $"Студент №{s.student_id}",
				s.submitted_at,
				s.github_url,
				s.comment,
				allFiles
					.Where(f => f.submission_id == s.submission_id)
					.Select(f => new HomeworkFileInfo(f.file_id, f.file_name, f.size_bytes))
					.ToList())).ToList();
		}

		/// <summary>
		/// Студент сдаёт работу: ссылка и/или файлы. Повторная сдача заменяет
		/// предыдущую (старая помечается удалённой — так работает фильтрованный
		/// уникальный индекс).
		/// </summary>
		public async Task<PayrollResult> SubmitAsync(
			long homeworkId,
			string? githubUrl,
			string? comment,
			IReadOnlyList<HomeworkFileInput> files)
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is null)
			{
				return PayrollResult.Fail("Пользователь не найден.");
			}
			if (await GetRoleIdAsync(userId.Value) != StudentRoleId)
			{
				return PayrollResult.Fail("Сдавать задание может только студент.");
			}

			var scope = await studyScope.GetAsync();
			if (scope is null)
			{
				return PayrollResult.Fail("К вашему аккаунту не привязана карточка студента.");
			}
			if (scope.GroupId is null)
			{
				return PayrollResult.Fail("У вашей карточки не назначена группа — сдача невозможна.");
			}

			githubUrl = Clean(githubUrl);
			comment = Clean(comment);
			if (githubUrl is { Length: > 300 })
			{
				return PayrollResult.Fail("Ссылка не длиннее 300 символов.");
			}
			if (githubUrl is not null)
			{
				if (!Uri.TryCreate(githubUrl, UriKind.Absolute, out var uri)
					|| (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
				{
					return PayrollResult.Fail("Ссылка должна начинаться с http:// или https://.");
				}
			}
			if (comment is { Length: > 1000 })
			{
				return PayrollResult.Fail("Комментарий не длиннее 1000 символов.");
			}
			if (githubUrl is null && files.Count == 0)
			{
				return PayrollResult.Fail("Приложите ссылку на GitHub или хотя бы один файл.");
			}
			if (files.Count > MaxFilesPerSubmission)
			{
				return PayrollResult.Fail($"Максимум файлов в сдаче: {MaxFilesPerSubmission}.");
			}
			foreach (var file in files)
			{
				if (ValidateFile(file) is { } error)
				{
					return PayrollResult.Fail(error);
				}
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var hw = await db.Homeworks.AsNoTracking()
				.FirstOrDefaultAsync(h => h.homework_id == homeworkId);
			if (hw is null)
			{
				return PayrollResult.Fail("Задание не найдено.");
			}
			var lessonGroup = await db.Schedule.AsNoTracking()
				.Where(s => s.lesson_id == hw.lesson_id)
				.Select(s => (int?)s.group)
				.FirstOrDefaultAsync();
			if (lessonGroup != scope.GroupId)
			{
				return PayrollResult.Fail("Это задание назначено другой группе.");
			}

			var existing = await db.HomeworkSubmissions
				.FirstOrDefaultAsync(s => s.homework_id == homeworkId && s.student_id == scope.StudentId);
			if (existing is not null)
			{
				var oldFiles = await db.HomeworkFiles
					.Where(f => f.submission_id == existing.submission_id)
					.ToListAsync();
				foreach (var file in oldFiles)
				{
					file.is_deleted = true;
				}
				existing.is_deleted = true;
				await db.SaveChangesAsync();
			}

			var submission = new HomeworkSubmission
			{
				homework_id = homeworkId,
				student_id = scope.StudentId,
				github_url = githubUrl,
				comment = comment,
				submitted_at = DateTime.Now,
				is_deleted = false
			};
			db.HomeworkSubmissions.Add(submission);
			await db.SaveChangesAsync();

			foreach (var file in files)
			{
				db.HomeworkFiles.Add(new HomeworkFile
				{
					submission_id = submission.submission_id,
					file_name = file.FileName,
					content = file.Content,
					size_bytes = file.Content.Length,
					is_deleted = false
				});
			}
			await db.SaveChangesAsync();

			await audit.LogAsync(db, userId,
				"homework.submit", "HomeworkSubmissions", submission.submission_id.ToString(),
				newValue: files.Count > 0
					? $"{hw.title}: файлов {files.Count}"
					: $"{hw.title}: {githubUrl}");
			await db.SaveChangesAsync();

			return PayrollResult.Success("Работа сдана.");
		}

		/// <summary>
		/// Файл сдачи для скачивания: преподавателю — любой, студенту — только
		/// из собственной сдачи. null — нет доступа или файла нет.
		/// </summary>
		public async Task<HomeworkFile?> GetFileAsync(long fileId)
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is null)
			{
				return null;
			}
			var roleId = await GetRoleIdAsync(userId.Value);

			await using var db = await dbFactory.CreateDbContextAsync();
			var file = await db.HomeworkFiles.AsNoTracking()
				.FirstOrDefaultAsync(f => f.file_id == fileId);
			if (file is null)
			{
				return null;
			}

			if (roleId == StudentRoleId)
			{
				var scope = await studyScope.GetAsync();
				if (scope is null)
				{
					return null;
				}
				var ownerStudentId = await db.HomeworkSubmissions.AsNoTracking()
					.Where(s => s.submission_id == file.submission_id)
					.Select(s => (int?)s.student_id)
					.FirstOrDefaultAsync();
				return ownerStudentId == scope.StudentId ? file : null;
			}

			return roleId is not null && Array.Exists(TeachingRoleIds, r => r == roleId.Value)
				? file
				: null;
		}

		private static string? Validate(HomeworkDraft draft)
		{
			if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Trim().Length > 200)
			{
				return "Название обязательно и не длиннее 200 символов.";
			}
			if (draft.Description is { Length: > 2000 })
			{
				return "Описание не длиннее 2000 символов.";
			}
			if (draft.LessonId == 0)
			{
				return "Выберите занятие.";
			}
			return null;
		}

		/// <summary>Проверка одного файла: расширение и размер.</summary>
		private static string? ValidateFile(HomeworkFileInput file)
		{
			if (string.IsNullOrWhiteSpace(file.FileName) || file.FileName.Length > 260)
			{
				return "Имя файла обязательно и не длиннее 260 символов.";
			}
			var extension = Path.GetExtension(file.FileName);
			if (!Array.Exists(AllowedExtensions, e =>
					string.Equals(e, extension, StringComparison.OrdinalIgnoreCase)))
			{
				return $"Файл «{file.FileName}»: недопустимое расширение «{extension}». " +
					$"Разрешены: {string.Join(", ", AllowedExtensions)}.";
			}
			if (file.Content.LongLength > MaxFileSizeBytes)
			{
				return $"Файл «{file.FileName}»: больше 20 МБ.";
			}
			return null;
		}

		/// <summary>Текст отказа для не-преподавателя или null, если роль подходит.</summary>
		private async Task<string?> CheckTeachingRoleAsync()
		{
			var userId = await currentUser.GetIdAsync();
			if (userId is null)
			{
				return "Пользователь не найден.";
			}
			var roleId = await GetRoleIdAsync(userId.Value);
			return roleId is not null && Array.Exists(TeachingRoleIds, r => r == roleId.Value)
				? null
				: "Действие доступно только преподавателю.";
		}

		private async Task<int?> GetRoleIdAsync(int userId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.Users.AsNoTracking()
				.Where(u => u.user_id == userId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
		}

		private static string? Clean(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();

		private static string FullName(Student s)
			=> string.Join(" ", new[] { s.last_name, s.first_name, s.middle_name }
				.Where(x => !string.IsNullOrWhiteSpace(x)));

		private static string LessonLabel(Schedule? lesson, Dictionary<int, Discipline> disciplines)
		{
			if (lesson is null)
			{
				return "Занятие не найдено";
			}
			var parts = new List<string>();
			if (disciplines.TryGetValue(lesson.discipline, out var d)
				&& !string.IsNullOrWhiteSpace(d.discipline_name))
			{
				parts.Add(d.discipline_name);
			}
			if (lesson.date is DateTime date)
			{
				parts.Add(date.ToString("dd.MM.yyyy"));
			}
			return parts.Count > 0 ? string.Join(", ", parts) : $"Занятие №{lesson.lesson_id}";
		}

		private static string GroupLabel(Group g)
			=> string.IsNullOrWhiteSpace(g.group_name) ? $"Группа №{g.group_id}" : g.group_name;
	}
}
