using System.Net;
using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Кейс «домашние работы»: преподаватель создаёт задание к занятию,
	/// студент сдаёт ссылку и/или файлы, преподаватель скачивает их без
	/// оценок. student1 из демо-сида карточки не имеет — сида привязывает её
	/// к своей группе, как в карточке.
	/// </summary>
	[Collection("db")]
	public sealed class HomeworkServiceTests(DatabaseFixture db) : IClassFixture<AcademyFactory>
	{
		[Fact]
		public async Task Преподаватель_создаёт_задание_к_занятию()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("teacher1");

			var result = await homeworks.CreateAsync(new HomeworkDraft
			{
				LessonId = seed.OwnLessonId,
				Title = "Лабораторная №1",
				Description = "Реализовать фабрику.",
				DueDate = new DateTime(2026, 10, 20)
			});

			Assert.True(result.Ok, result.Message);
			await using var context = db.NewContext();
			var hw = await context.Homeworks.AsNoTracking()
				.SingleAsync(h => h.title == "Лабораторная №1");
			Assert.Equal("Лабораторная №1", hw.title);
			Assert.Equal(seed.OwnLessonId, hw.lesson_id);
			Assert.Equal(new DateTime(2026, 10, 20), hw.due_date);
			Assert.False(hw.is_deleted);
		}

		/// <summary>Задание чужого занятия в списке студента не появляется.</summary>
		[Fact]
		public async Task Студент_видит_только_задания_своей_группы()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var rows = await homeworks.ListAsync();

			Assert.Contains(rows, r => r.HomeworkId == seed.OwnHomeworkId);
			Assert.DoesNotContain(rows, r => r.HomeworkId == seed.ForeignHomeworkId);
		}

		/// <summary>Преподаватель видит задания всех групп.</summary>
		[Fact]
		public async Task Преподаватель_видит_все_задания()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("teacher1");

			var rows = await homeworks.ListAsync();

			Assert.Contains(rows, r => r.HomeworkId == seed.OwnHomeworkId);
			Assert.Contains(rows, r => r.HomeworkId == seed.ForeignHomeworkId);
		}

		/// <summary>Студент без карточки и группы сдать не может.</summary>
		[Fact]
		public async Task Без_карточки_сдать_нельзя()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await UnlinkStudentAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/repo", null, []);

			Assert.False(result.Ok);
			await using var context = db.NewContext();
			Assert.Empty(await context.HomeworkSubmissions.AsNoTracking().ToListAsync());
		}

		/// <summary>Сдача: ссылка и файлы ложатся в базу, действие — в аудит.</summary>
		[Fact]
		public async Task Студент_сдаёт_ссылку_и_файлы()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/homework",
				"Готово",
				[new HomeworkFileInput("solution.cs", [1, 2, 3])]);

			Assert.True(result.Ok, result.Message);
			await using var context = db.NewContext();

			var submission = await context.HomeworkSubmissions.AsNoTracking().SingleAsync();
			Assert.Equal(seed.OwnStudentId, submission.student_id);
			Assert.Equal("https://github.com/user/homework", submission.github_url);
			Assert.Equal("Готово", submission.comment);
			Assert.False(submission.is_deleted);

			var file = await context.HomeworkFiles.AsNoTracking().SingleAsync();
			Assert.Equal("solution.cs", file.file_name);
			Assert.Equal(new byte[] { 1, 2, 3 }, file.content);

			var audit = await context.AuditLogs.AsNoTracking()
				.Where(a => a.action == "homework.submit")
				.OrderByDescending(a => a.audit_id)
				.FirstOrDefaultAsync();
			Assert.NotNull(audit);
			Assert.Equal("HomeworkSubmissions", audit!.entity);
		}

		/// <summary>Повторная сдача заменяет предыдущую, а не дублируется.</summary>
		[Fact]
		public async Task Повторная_сдача_заменяет_предыдущую()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");
			await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/first", null,
				[new HomeworkFileInput("first.cs", [1])]);

			var second = await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/second", null,
				[new HomeworkFileInput("second.cs", [2])]);

			Assert.True(second.Ok, second.Message);
			await using var context = db.NewContext();

			// Удалённая сдача скрыта query-фильтром — считаем обе напрямую.
			var submissions = await context.HomeworkSubmissions
				.IgnoreQueryFilters()
				.AsNoTracking()
				.OrderBy(s => s.submission_id)
				.ToListAsync();
			Assert.Equal(2, submissions.Count);
			Assert.True(submissions[0].is_deleted);
			Assert.False(submissions[1].is_deleted);
			Assert.Equal("https://github.com/user/second", submissions[1].github_url);

			var files = await context.HomeworkFiles
				.IgnoreQueryFilters()
				.AsNoTracking()
				.OrderBy(f => f.file_id)
				.ToListAsync();
			Assert.True(files.Single(f => f.file_name == "first.cs").is_deleted);
			Assert.False(files.Single(f => f.file_name == "second.cs").is_deleted);
		}

		/// <summary>Сдать можно только задание своей группы.</summary>
		[Fact]
		public async Task Чужое_задание_сдать_нельзя()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.ForeignHomeworkId,
				"https://github.com/user/repo", null, []);

			Assert.False(result.Ok);
			await using var context = db.NewContext();
			Assert.Empty(await context.HomeworkSubmissions.AsNoTracking().ToListAsync());
		}

		/// <summary>Ни ссылки, ни файлов — сдавать нечего.</summary>
		[Fact]
		public async Task Пустая_сдача_отклоняется()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId, null, null, []);

			Assert.False(result.Ok);
		}

		/// <summary>Ссылка должна быть http/https.</summary>
		[Fact]
		public async Task Невалидная_ссылка_отклоняется()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"ftp://github.com/user/repo", null, []);

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Недопустимое_расширение_файла_отклоняется()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId, null, null,
				[new HomeworkFileInput("virus.exe", [1])]);

			Assert.False(result.Ok);
			await using var context = db.NewContext();
			Assert.Empty(await context.HomeworkSubmissions.AsNoTracking().ToListAsync());
		}

		[Fact]
		public async Task Больше_десяти_файлов_отклоняется()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");
			var files = Enumerable.Range(1, 11)
				.Select(i => new HomeworkFileInput($"file{i}.cs", [1]))
				.ToList();

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId, null, null, files);

			Assert.False(result.Ok);
		}

		/// <summary>Студент — не преподаватель: задание он не создаёт.</summary>
		[Fact]
		public async Task Студент_задание_не_создаёт()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.CreateAsync(new HomeworkDraft
			{
				LessonId = seed.OwnLessonId,
				Title = "Самодеятельность"
			});

			Assert.False(result.Ok);
			await using var context = db.NewContext();
			// Оба задания из сида остались, нового не появилось.
			Assert.Equal(2, await context.Homeworks.AsNoTracking().CountAsync());
		}

		/// <summary>Дедлайн информационный: после него сдача проходит.</summary>
		[Fact]
		public async Task После_дедлайна_сдать_можно()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await using (var context = db.NewContext())
			{
				var hw = await context.Homeworks.SingleAsync(h => h.homework_id == seed.OwnHomeworkId);
				hw.due_date = DateTime.Today.AddDays(-5);
				await context.SaveChangesAsync();
			}
			var homeworks = db.Homeworks("student1");

			var result = await homeworks.SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/late", null, []);

			Assert.True(result.Ok, result.Message);
		}

		/// <summary>Преподаватель видит сдачу со студентом, ссылкой и файлами.</summary>
		[Fact]
		public async Task Преподаватель_видит_сдачи()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await db.Homeworks("student1").SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/repo", "Посмотрите",
				[new HomeworkFileInput("main.cpp", [9])]);

			var rows = await db.Homeworks("teacher1").SubmissionsAsync(seed.OwnHomeworkId);

			Assert.NotNull(rows);
			var row = Assert.Single(rows!);
			Assert.Equal("Своегруппников Студент Тестовый", row.StudentName);
			Assert.Equal("https://github.com/user/repo", row.GithubUrl);
			Assert.Equal("Посмотрите", row.Comment);
			Assert.Equal("main.cpp", Assert.Single(row.Files).FileName);
		}

		/// <summary>Файл сдачи: своему преподавателю и владельцу, остальным — нет.</summary>
		[Fact]
		public async Task Скачивание_файла_по_доступу()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await db.Homeworks("student1").SubmitAsync(seed.OwnHomeworkId, null, null,
				[new HomeworkFileInput("solution.py", [7, 7])]);
			long fileId;
			await using (var context = db.NewContext())
			{
				fileId = (await context.HomeworkFiles.AsNoTracking().SingleAsync()).file_id;
			}

			var teacherFile = await db.Homeworks("teacher1").GetFileAsync(fileId);
			Assert.NotNull(teacherFile);
			Assert.Equal(new byte[] { 7, 7 }, teacherFile!.content);

			var ownerFile = await db.Homeworks("student1").GetFileAsync(fileId);
			Assert.NotNull(ownerFile);

			// Работодатель не относится ни к Teaching, ни к студентам.
			var strangerFile = await db.Homeworks("employer1").GetFileAsync(fileId);
			Assert.Null(strangerFile);
		}

		/// <summary>Чужую сдачу студент другой группы по ссылке не скачает.</summary>
		[Fact]
		public async Task Чужой_файл_студенту_недоступен()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await using (var context = db.NewContext())
			{
				context.HomeworkSubmissions.Add(new HomeworkSubmission
				{
					homework_id = seed.ForeignHomeworkId,
					student_id = seed.ForeignStudentId,
					github_url = "https://github.com/foreign/repo",
					submitted_at = DateTime.Now,
					is_deleted = false
				});
				await context.SaveChangesAsync();
				context.HomeworkFiles.Add(new HomeworkFile
				{
					submission_id = (await context.HomeworkSubmissions.SingleAsync()).submission_id,
					file_name = "foreign.cs",
					content = [5],
					size_bytes = 1,
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}
			await using var check = db.NewContext();
			var foreignFileId = (await check.HomeworkFiles.AsNoTracking().SingleAsync()).file_id;

			var ownStudent = await db.Homeworks("student1").GetFileAsync(foreignFileId);

			Assert.Null(ownStudent);
		}

		[Fact]
		public async Task Удалённое_задание_исчезает_из_списка()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			var homeworks = db.Homeworks("teacher1");

			var result = await homeworks.DeleteAsync(seed.OwnHomeworkId);

			Assert.True(result.Ok, result.Message);
			var rows = await homeworks.ListAsync();
			Assert.DoesNotContain(rows, r => r.HomeworkId == seed.OwnHomeworkId);

			await using var context = db.NewContext();
			var hw = await context.Homeworks.IgnoreQueryFilters()
				.AsNoTracking()
				.SingleAsync(h => h.homework_id == seed.OwnHomeworkId);
			Assert.True(hw.is_deleted);
		}

		/// <summary>
		/// Страницы по ролям: студенту — своя, преподавателю — общая,
		/// аноним уводится на логин.
		/// </summary>
		[Theory]
		[InlineData("student1", "/student/homework", HttpStatusCode.OK)]
		[InlineData("teacher1", "/student/homework", HttpStatusCode.Forbidden)]
		[InlineData("teacher1", "/homework", HttpStatusCode.OK)]
		[InlineData("student1", "/homework", HttpStatusCode.Forbidden)]
		[InlineData(null, "/homework", HttpStatusCode.Found)]
		public async Task Страницы_по_ролям(string? username, string path, HttpStatusCode expected)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();
			using var client = factory.ClientFor(username);
			using var response = await client.GetAsync(path);

			Assert.Equal(expected, response.StatusCode);
			if (expected == HttpStatusCode.Found)
			{
				Assert.Equal("/login", response.Headers.Location?.ToString());
			}
		}

		/// <summary>Анониму файл недоступен — уводит на логин, не отдаёт 404.</summary>
		[Fact]
		public async Task Анониму_файл_недоступен()
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();
			using var client = factory.ClientFor(null);
			using var response = await client.GetAsync("/homework/file/1");

			Assert.Equal(HttpStatusCode.Found, response.StatusCode);
			Assert.Equal("/login", response.Headers.Location?.ToString());
		}

		/// <summary>Все формы задания отдаются преподавателю, а не ломаются 500.</summary>
		[Theory]
		[InlineData("/homework")]
		[InlineData("/homework/create")]
		[InlineData("/homework/edit")]
		[InlineData("/homework/delete")]
		[InlineData("/homework/submissions")]
		public async Task Страницы_задания_преподавателю(string path)
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			using var factory = new AcademyFactory();
			using var client = factory.ClientFor("teacher1");

			using var response = await client.GetAsync($"{path}?lesson_id={seed.OwnLessonId}&homework_id={seed.OwnHomeworkId}");

			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		}

		/// <summary>Свои сданные работы студент видит на странице.</summary>
		[Fact]
		public async Task Страница_студента_после_сдачи()
		{
			await db.ResetAsync();
			var seed = await SeedAsync();
			await db.Homeworks("student1").SubmitAsync(seed.OwnHomeworkId,
				"https://github.com/user/repo", null,
				[new HomeworkFileInput("solution.cs", [1])]);

			using var factory = new AcademyFactory();
			using var client = factory.ClientFor("student1");
			using var response = await client.GetAsync("/student/homework");

			Assert.Equal(HttpStatusCode.OK, response.StatusCode);
			var html = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
			Assert.Contains("ДЗ своей группы", html);
			Assert.DoesNotContain("ДЗ чужой группы", html);
			Assert.Contains("https://github.com/user/repo", html);
		}

		private async Task UnlinkStudentAsync()
		{
			await using var context = db.NewContext();
			var user = await context.Users.SingleAsync(u => u.username == "student1");
			user.linked_id = null;
			await context.SaveChangesAsync();
		}

		/// <summary>
		/// Две группы, два занятия, два задания: своё (группа student1) и
		/// чужое. student1 привязан к своей карточке, карточки создаются здесь.
		/// </summary>
		private async Task<HomeworkSeed> SeedAsync()
		{
			await using var context = db.NewContext();

			var groups = await context.Groups.AsNoTracking()
				.OrderBy(g => g.group_id)
				.ToListAsync();
			Assert.True(groups.Count >= 2, "В справочнике групп нет двух групп.");

			var ownGroup = groups[0];
			var foreignGroup = groups.First(g => g.group_id != ownGroup.group_id);
			var disciplineId = (await context.Disciplines.AsNoTracking()
				.OrderBy(d => d.discipline_id)
				.FirstOrDefaultAsync())?.discipline_id ?? 1;

			var ownStudent = new Student
			{
				last_name = "Своегруппников",
				first_name = "Студент",
				middle_name = "Тестовый",
				birth_date = new DateTime(2000, 1, 1),
				group = ownGroup.group_id,
				filled_by_self = true,
				is_deleted = false
			};
			var foreignStudent = new Student
			{
				last_name = "Чужоявленов",
				first_name = "Студент",
				middle_name = "Чужой",
				birth_date = new DateTime(2000, 2, 2),
				group = foreignGroup.group_id,
				filled_by_self = false,
				is_deleted = false
			};
			context.Students.AddRange(ownStudent, foreignStudent);
			await context.SaveChangesAsync();

			var user = await context.Users.SingleAsync(u => u.username == "student1");
			user.linked_id = ownStudent.stud_id;
			await context.SaveChangesAsync();

			var ownLesson = new Schedule
			{
				group = ownGroup.group_id,
				discipline = disciplineId,
				teacher = 0,
				date = new DateTime(2026, 10, 6),
				time = new TimeSpan(10, 0, 0),
				duration_min = 90,
				spent = true,
				is_deleted = false
			};
			var foreignLesson = new Schedule
			{
				group = foreignGroup.group_id,
				discipline = disciplineId,
				teacher = 0,
				date = new DateTime(2026, 10, 7),
				time = new TimeSpan(12, 0, 0),
				duration_min = 90,
				spent = true,
				is_deleted = false
			};
			context.Schedule.AddRange(ownLesson, foreignLesson);
			await context.SaveChangesAsync();

			var ownHomework = new Homework
			{
				lesson_id = ownLesson.lesson_id,
				title = "ДЗ своей группы",
				is_deleted = false
			};
			var foreignHomework = new Homework
			{
				lesson_id = foreignLesson.lesson_id,
				title = "ДЗ чужой группы",
				is_deleted = false
			};
			context.Homeworks.AddRange(ownHomework, foreignHomework);
			await context.SaveChangesAsync();

			return new HomeworkSeed(
				ownStudent.stud_id, foreignStudent.stud_id,
				ownGroup.group_id, foreignGroup.group_id,
				ownLesson.lesson_id, foreignLesson.lesson_id,
				ownHomework.homework_id, foreignHomework.homework_id);
		}

		private sealed record HomeworkSeed(
			int OwnStudentId, int ForeignStudentId,
			int OwnGroupId, int ForeignGroupId,
			long OwnLessonId, long ForeignLessonId,
			long OwnHomeworkId, long ForeignHomeworkId);
	}
}
