using System.Net;
using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Кейс «карточка студента»: студент заполняет её сам, без администратора.
	/// student1 из демо-сида карточки не имеет — ровно тот аккаунт, который
	/// раньше упирался в «Обратитесь к администратору».
	/// </summary>
	[Collection("db")]
	public sealed class StudentCardTests(DatabaseFixture db) : IClassFixture<AcademyFactory>
	{
		private static StudentCardDraft NewDraft() => new()
		{
			LastName = "Сидоров",
			FirstName = "Артём",
			MiddleName = "Игоревич",
			BirthDate = new DateTime(2000, 5, 12),
			Email = "student1@academy.local",
			Phone = "+79990001122"
		};

		[Fact]
		public async Task Черновик_без_карточки_предзаполнен_из_профиля()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");

			var draft = await cards.GetDraftAsync();

			Assert.NotNull(draft);
			Assert.Null(draft.StudentId);
			Assert.Equal("Сидоров", draft.LastName);
			Assert.Equal("Артём", draft.FirstName);
			Assert.Equal("Игоревич", draft.MiddleName);
			Assert.Equal("student1@academy.local", draft.Email);
			Assert.False(draft.FilledBySelf);
		}

		[Fact]
		public async Task Заполнение_карточки_привязывает_аккаунт()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");

			var result = await cards.FillCardAsync(NewDraft());

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();

			var user = await context.Users.AsNoTracking()
				.SingleAsync(u => u.username == "student1");
			Assert.NotNull(user.linked_id);

			var card = await context.Students.AsNoTracking()
				.SingleAsync(s => s.stud_id == user.linked_id);
			Assert.Equal("Сидоров", card.last_name);
			Assert.Equal("Артём", card.first_name);
			Assert.Equal(new DateTime(2000, 5, 12), card.birth_date);
			Assert.True(card.filled_by_self);
			Assert.False(card.is_deleted);
			Assert.Null(card.group);
		}

		[Fact]
		public async Task Повторное_заполнение_отклоняется()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			await cards.FillCardAsync(NewDraft());

			var second = await cards.FillCardAsync(NewDraft());

			Assert.False(second.Ok);
			using var context = db.NewContext();
			Assert.Equal(1, await context.Students.AsNoTracking().CountAsync());
		}

		[Fact]
		public async Task Нет_даты_рождения_отказ()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			var draft = NewDraft();
			draft.BirthDate = null;

			var result = await cards.FillCardAsync(draft);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Empty(await context.Students.AsNoTracking().ToListAsync());
		}

		[Fact]
		public async Task Незаполненные_ФИО_отклоняются()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			var draft = NewDraft();
			draft.LastName = "  ";

			var result = await cards.FillCardAsync(draft);

			Assert.False(result.Ok);
		}

		/// <summary>Группа из dto игнорируется: её назначает академия.</summary>
		[Fact]
		public async Task Группу_через_дто_задать_нельзя()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			var draft = NewDraft();
			draft.Group = 1;

			var result = await cards.FillCardAsync(draft);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var card = await context.Students.AsNoTracking().SingleAsync();
			Assert.Null(card.group);
		}

		[Fact]
		public async Task Не_студент_карточку_не_создаёт()
		{
			await db.ResetAsync();
			var cards = db.Cards("admin");

			var result = await cards.FillCardAsync(NewDraft());

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.Empty(await context.Students.AsNoTracking().ToListAsync());
		}

		[Fact]
		public async Task Черновик_после_создания_возвращает_карточку()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			await cards.FillCardAsync(NewDraft());

			var draft = await cards.GetDraftAsync();

			Assert.NotNull(draft);
			Assert.NotNull(draft.StudentId);
			Assert.True(draft.FilledBySelf);
			Assert.Equal("Сидоров", draft.LastName);
		}

		[Fact]
		public async Task Студент_правит_свою_карточку()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			await cards.FillCardAsync(NewDraft());

			var draft = await cards.GetDraftAsync();
			draft!.LastName = "Сидорова";
			draft.BirthDate = new DateTime(2001, 1, 1);
			var result = await cards.UpdateOwnCardAsync(draft);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			var card = await context.Students.AsNoTracking().SingleAsync();
			Assert.Equal("Сидорова", card.last_name);
			Assert.Equal(new DateTime(2001, 1, 1), card.birth_date);
			Assert.True(card.filled_by_self);
		}

		/// <summary>Чужую карточку по прямой подстановке StudentId править нельзя.</summary>
		[Fact]
		public async Task Чужую_карточку_править_нельзя()
		{
			await db.ResetAsync();
			int foreignId;
			await using (var context = db.NewContext())
			{
				var foreign = new Student
				{
					last_name = "Чужой",
					first_name = "Студент",
					birth_date = new DateTime(1999, 1, 1),
					filled_by_self = false,
					is_deleted = false
				};
				context.Students.Add(foreign);
				await context.SaveChangesAsync();
				foreignId = foreign.stud_id;
			}

			var cards = db.Cards("student1");
			var draft = NewDraft();
			draft.StudentId = foreignId;

			var result = await cards.UpdateOwnCardAsync(draft);

			Assert.False(result.Ok);
			await using var check = db.NewContext();
			var card = await check.Students.AsNoTracking().SingleAsync(s => s.stud_id == foreignId);
			Assert.Equal("Чужой", card.last_name);
		}

		[Fact]
		public async Task Действие_пишется_в_журнал_аудита()
		{
			await db.ResetAsync();
			var cards = db.Cards("student1");
			await cards.FillCardAsync(NewDraft());

			await using var context = db.NewContext();
			var entry = await context.AuditLogs.AsNoTracking()
				.Where(a => a.action == "student.card.fill")
				.OrderByDescending(a => a.audit_id)
				.FirstOrDefaultAsync();

			Assert.NotNull(entry);
			Assert.Equal("Students", entry!.entity);
		}

		/// <summary>Страница отдаётся студенту, а не анониму и не преподавателю.</summary>
		[Theory]
		[InlineData("student1", HttpStatusCode.OK)]
		[InlineData("teacher1", HttpStatusCode.Forbidden)]
		[InlineData(null, HttpStatusCode.Found)]
		public async Task Страница_карточки_по_ролям(string? username, HttpStatusCode expected)
		{
			await db.ResetAsync();
			using var factory = new AcademyFactory();
			using var client = factory.ClientFor(username);
			using var response = await client.GetAsync("/student/card");

			Assert.Equal(expected, response.StatusCode);
			if (expected == HttpStatusCode.Found)
			{
				Assert.Equal("/login", response.Headers.Location?.ToString());
			}
		}
	}
}
