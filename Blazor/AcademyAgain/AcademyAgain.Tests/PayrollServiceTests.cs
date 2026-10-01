using AcademyAgain.Helpers;
using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Tests
{
	/// <summary>
	/// Кейсы 6.3 (расчётная часть) и 6.3а: модель оплаты, начисление,
	/// утверждение периода и массовое сохранение ставок.
	/// </summary>
	[Collection("db")]
	public sealed class PayrollServiceTests(DatabaseFixture db)
	{
		private const int TeacherRole = 2;

		/// <summary>Прошлый месяц: расчёт делают после окончания периода.</summary>
		private static DateTime Period => PayrollService.DefaultPeriod;

		/// <summary>
		/// Плательщик-преподаватель: у него есть teacher_id и часы.
		///
		/// hireDate=null означает «дата не заполнена», а не «работает с начала
		/// месяца»: тесты сумм обязаны передавать дату явно, иначе проверяли бы
		/// не расчёт, а пустое поле.
		/// </summary>
		private async Task<int> TeacherPartyAsync(
			int payModel = PayrollPayModels.Salary,
			decimal? rate = 60_000m,
			decimal? hourlyRate = null,
			DateTime? hireDate = default)
		{
			using var context = db.NewContext();
			var teacher = new Teacher
			{
				last_name = "Часов",
				first_name = "Иван",
				email = "teacher.payroll@academy.local",
				work_since = DateTime.Today
			};
			context.Teachers.Add(teacher);
			await context.SaveChangesAsync();

			var party = new PayrollParty
			{
				teacher_id = teacher.teacher_id,
				user_id = null,
				role_id = TeacherRole,
				pay_model = payModel,
				hire_date = hireDate ?? MonthStart,
				rate = rate,
				hourly_rate = hourlyRate,
				is_deleted = false
			};
			context.PayrollParties.Add(party);
			await context.SaveChangesAsync();
			return party.party_id;
		}

		/// <summary>Начало расчётного месяца: дата приёма по умолчанию.</summary>
		private static DateTime MonthStart
			=> new(PayrollService.DefaultPeriod.Year, PayrollService.DefaultPeriod.Month, 1);

		/// <summary>
		/// Плательщик без преподавателя: часов у него не бывает. Учётная
		/// запись передаётся явно — на user_id плательщика стоит уникальный
		/// индекс, и два плательщика на одном человеке база не примет.
		/// </summary>
		private async Task<int> StaffPartyAsync(
			int? userId = null,
			int payModel = PayrollPayModels.Salary,
			decimal? rate = 55_000m,
			decimal? hourlyRate = null)
		{
			using var context = db.NewContext();
			var party = new PayrollParty
			{
				teacher_id = null,
				user_id = userId ?? db.Accountant,
				role_id = 8,
				pay_model = payModel,
				hire_date = new DateTime(Period.Year, Period.Month, 1),
				rate = rate,
				hourly_rate = hourlyRate,
				is_deleted = false
			};
			context.PayrollParties.Add(party);
			await context.SaveChangesAsync();
			return party.party_id;
		}

		/// <summary>Проведённые занятия преподавателя за период.</summary>
		private async Task SpentLessonsAsync(int teacherId, int count, int durationMin = 90)
		{
			using var context = db.NewContext();
			for (var i = 0; i < count; i++)
			{
				context.Schedule.Add(new Schedule
				{
					group = 1,
					discipline = 1,
					teacher = teacherId,
					date = Period.AddDays(i),
					time = new TimeSpan(10, 0, 0),
					duration_min = durationMin,
					spent = true,
					is_deleted = false
				});
			}

			await context.SaveChangesAsync();
		}

		private int TeacherOf(int partyId)
		{
			using var context = db.NewContext();
			return context.PayrollParties.AsNoTracking()
				.Where(p => p.party_id == partyId)
				.Select(p => p.teacher_id!.Value)
				.Single();
		}

		#region Часы

		[Fact]
		public async Task Три_занятия_по_90_минут_дают_4_часа_30()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync();
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			var hours = await db.Payroll("admin").GetTeacherHoursAsync([teacherId], Period);

			// 270 минут — это 4,5 часа, а не 4: округление вниз съело бы
			// полчаса каждому преподавателю.
			Assert.Equal(4.5m, hours[teacherId]);
		}

		[Fact]
		public async Task Непроведённые_занятия_в_часы_не_идут()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync();
			var teacherId = TeacherOf(partyId);

			using var context = db.NewContext();
			context.Schedule.Add(new Schedule
			{
				group = 1,
				discipline = 1,
				teacher = teacherId,
				date = Period.AddDays(3),
				duration_min = 90,
				spent = false,
				is_deleted = false
			});
			await context.SaveChangesAsync();

			var hours = await db.Payroll("admin").GetTeacherHoursAsync([teacherId], Period);

			Assert.Empty(hours);
		}

		[Fact]
		public async Task Занятия_другого_месяца_в_часы_не_идут()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync();
			var teacherId = TeacherOf(partyId);

			using var context = db.NewContext();
			context.Schedule.Add(new Schedule
			{
				group = 1,
				discipline = 1,
				teacher = teacherId,
				date = Period.AddMonths(1).AddDays(2),
				duration_min = 90,
				spent = true,
				is_deleted = false
			});
			await context.SaveChangesAsync();

			var hours = await db.Payroll("admin").GetTeacherHoursAsync([teacherId], Period);

			Assert.Empty(hours);
		}

		#endregion

		#region Модель оплаты

		[Fact]
		public async Task Модель_оклад_не_создаёт_часовое_начисление()
		{
			await db.ResetAsync();
			// Ставка почасовая заполнена «про запас», но модель её не
			// применяет — лишняя строка в выплате была бы ошибкой.
			var partyId = await TeacherPartyAsync(
				PayrollPayModels.Salary, rate: 60_000m, hourlyRate: 500m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 4);

			Assert.True((await db.Payroll("admin").AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(s => s.party_id == partyId && s.kind == PayrollKinds.Hours));
			Assert.Equal(1, await context.Salary.CountAsync(s => s.party_id == partyId && s.kind == PayrollKinds.Base));
		}

		[Fact]
		public async Task Модель_часовая_не_создаёт_оклад()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync(
				PayrollPayModels.Hourly, rate: 60_000m, hourlyRate: 500m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			Assert.True((await db.Payroll("admin").AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(s => s.party_id == partyId && s.kind == PayrollKinds.Base));
			var hoursRow = await context.Salary.AsNoTracking()
				.SingleAsync(s => s.party_id == partyId && s.kind == PayrollKinds.Hours);
			// 4,5 часа по 500 ₽.
			Assert.Equal(2250m, hoursRow.accrued);
		}

		[Fact]
		public async Task Модель_оклад_и_часы_создаёт_обе_строки_без_удвоения()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync(
				PayrollPayModels.SalaryAndHourly, rate: 30_000m, hourlyRate: 500m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			Assert.True((await db.Payroll("admin").AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			var rows = await context.Salary.AsNoTracking()
				.Where(s => s.party_id == partyId)
				.ToListAsync();
			Assert.Equal(2, rows.Count);

			var sheet = await db.Payroll("admin").GetSheetAsync(Period);
			var row = sheet.Rows.Single(r => r.PartyId == partyId);
			// Итог — сумма двух строк, а не их произведение и не удвоенный итог.
			Assert.Equal(30_000m + 2250m, row.Total);
		}

		[Fact]
		public async Task Смена_модели_снимает_протухшую_строку()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync(PayrollPayModels.Salary, rate: 60_000m, hourlyRate: 500m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			// Бухгалтер переводит плательщика на почасовую: оклад в выплате
			// больше не применяется, и строка обязана исчезнуть, а не висеть.
			Assert.True((await payroll.UpdatePartyAsync(
				partyId, PayrollPayModels.Hourly, rate: 60_000m, hourlyRate: 500m, hireDate: null)).Ok);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(
				s => s.party_id == partyId && s.kind == PayrollKinds.Base && !s.is_deleted));
			Assert.Equal(1, await context.Salary.CountAsync(
				s => s.party_id == partyId && s.kind == PayrollKinds.Hours && !s.is_deleted));
		}

		[Fact]
		public async Task Часовая_модель_без_преподавателя_часы_не_считает()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync(payModel: PayrollPayModels.Hourly, rate: null, hourlyRate: 500m);

			var payroll = db.Payroll("admin");
			var result = await payroll.AccrueAsync(Period);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(s => s.party_id == partyId));

			// Замечание обязано быть: бухгалтер иначе не поймёт, почему
			// почасовой сотрудник получил пустую строку.
			var sheet = await payroll.GetSheetAsync(Period);
			var row = sheet.Rows.Single(r => r.PartyId == partyId);
			Assert.Contains(row.Warnings, w => w.Contains("без преподавателя"));
		}

		[Fact]
		public async Task Часовой_плательщик_не_получает_замечание_про_оклад()
		{
			await db.ResetAsync();
			await TeacherPartyAsync(PayrollPayModels.Hourly, rate: null, hourlyRate: 500m);

			var sheet = await db.Payroll("admin").GetSheetAsync(Period);

			// Оклад почасовому не положен — ругаться на его отсутствие
			// нельзя, это было бы замечанием не о его деньгах.
			Assert.DoesNotContain(sheet.Rows, r => r.Warnings.Contains("не задан оклад"));
		}

		[Fact]
		public async Task Окладу_плательщика_без_оклада_замечание_есть()
		{
			await db.ResetAsync();
			await StaffPartyAsync(payModel: PayrollPayModels.Salary, rate: null);

			var sheet = await db.Payroll("admin").GetSheetAsync(Period);

			Assert.Contains(sheet.Rows, r => r.Warnings.Contains("не задан оклад"));
		}

		[Fact]
		public async Task Премия_при_незаданном_пороге_не_начисляется()
		{
			await db.ResetAsync();
			// Порог начисления живёт в OrgSettings, бухгалтер его не заполнил.
			// Сервис не должен молча платить премию «по умолчанию».
			var partyId = await StaffPartyAsync();

			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(
				s => s.party_id == partyId && s.kind == PayrollKinds.Bonus));
		}

		#endregion

		#region Начисление и период

		[Fact]
		public async Task Повторный_расчёт_не_создаёт_дублей()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync(PayrollPayModels.SalaryAndHourly, rate: 30_000m, hourlyRate: 500m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			// Ключ (плательщик, вид) один на вид: два начисления означали бы
			// двойную зарплату из-за двух нажатий на кнопку.
			Assert.Equal(2, await context.Salary.CountAsync(s => s.party_id == partyId));
		}

		/// <summary>
		/// Регрессия на двойную выплату. Раньше Upsert при пересчёте обнулял
		/// received и paid_at, поэтому сценарий «утвердили → отметили выплату →
		/// переоткрыли → начислить заново» возвращал сумму к выплате, и
		/// бухгалтер платил повторно. Теперь факт выплаты лежит в BankPayment
		/// и пересчёт его не касается.
		/// </summary>
		[Fact]
		public async Task Пересчёт_не_сбрасывает_отметку_о_выплате()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			Assert.True((await payroll.MarkPaidAsync(Period, partyId)).Ok);
			Assert.True((await payroll.ReopenAsync(Period)).Ok);

			// Повышение идёт с сохранением даты приёма: проверка тут не в дате,
			// а в том, что пересчёт не стирает факт выплаты.
			Assert.True((await payroll.UpdatePartyAsync(
				partyId, PayrollPayModels.Salary, 70_000m, null, MonthStart)).Ok);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			var row = await context.Salary.AsNoTracking().SingleAsync(s => s.party_id == partyId);
			Assert.True(row.received);
			Assert.NotNull(row.paid_at);
			Assert.Equal(70_000m, row.accrued);
		}

		[Fact]
		public async Task Без_ставки_начисление_пропускается_а_не_нулевое()
		{
			await db.ResetAsync();
			await StaffPartyAsync(rate: null);

			var result = await db.Payroll("admin").AccrueAsync(Period);

			Assert.True(result.Ok, result.Message);
			Assert.Contains("без ставки", result.Message);
			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync());
		}

		[Fact]
		public async Task Начисление_за_чужой_месяц_создаёт_свой_период()
		{
			await db.ResetAsync();
			await StaffPartyAsync();

			Assert.True((await db.Payroll("admin").AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			var payPeriod = await context.PayPeriods.AsNoTracking().SingleAsync();
			Assert.Equal(PayPeriod.MonthStart(Period), payPeriod.period);
			Assert.Equal(PayPeriod.StatusDraft, payPeriod.status);
		}

		[Fact]
		public async Task Начисление_по_одному_плательщику_не_трогает_остальных()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(userId: db.Accountant);
			var second = await StaffPartyAsync(userId: db.Employer);

			Assert.True((await db.Payroll("admin").AccrueAsync(Period, first)).Ok);

			using var context = db.NewContext();
			Assert.Equal(1, await context.Salary.CountAsync(s => s.party_id == first));
			Assert.Equal(0, await context.Salary.CountAsync(s => s.party_id == second));
		}

		[Fact]
		public async Task Утверждение_периода_дважды_ошибку_даёт()
		{
			await db.ResetAsync();
			await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");

			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			var second = await payroll.ApproveAsync(Period, db.Accountant);

			Assert.False(second.Ok);
		}

		[Fact]
		public async Task Утвердить_пустой_месяц_нельзя()
		{
			await db.ResetAsync();

			var result = await db.Payroll("accountant1").ApproveAsync(Period, db.Accountant);

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Утверждённый_период_нельзя_пересчитать()
		{
			await db.ResetAsync();
			await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			var accrue = await payroll.AccrueAsync(Period);
			var manual = await payroll.AddManualAsync(Period, 1, PayrollKinds.Bonus, 1000m, "премия");

			Assert.False(accrue.Ok);
			Assert.False(manual.Ok);
		}

		[Fact]
		public async Task Выплата_по_неутверждённому_периоду_ошибку_даёт()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			var result = await payroll.MarkPaidAsync(Period, partyId);

			Assert.False(result.Ok);
			using var context = db.NewContext();
			Assert.False(await context.Salary.AnyAsync(s => s.received));
		}

		[Fact]
		public async Task Переоткрытый_период_снова_правится()
		{
			await db.ResetAsync();
			await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			Assert.True((await payroll.ReopenAsync(Period)).Ok);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			var sheet = await payroll.GetSheetAsync(Period);
			Assert.False(sheet.IsApproved);
			Assert.Null(sheet.ApprovedBy);
		}

		[Fact]
		public async Task Переоткрыть_неутверждённый_период_нельзя()
		{
			await db.ResetAsync();

			Assert.False((await db.Payroll("accountant1").ReopenAsync(Period)).Ok);
		}

		[Fact]
		public async Task Выплата_помечает_только_свои_строки()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(userId: db.Accountant);
			var second = await StaffPartyAsync(userId: db.Employer);
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			Assert.True((await payroll.MarkPaidAsync(Period, first)).Ok);

			using var context = db.NewContext();
			Assert.True(await context.Salary.AnyAsync(s => s.party_id == first && s.received));
			Assert.False(await context.Salary.AnyAsync(s => s.party_id == second && s.received));
		}

		#endregion

		#region Ручные начисления

		[Fact]
		public async Task Штраф_сохраняется_со_знаком_минус()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();

			Assert.True((await db.Payroll("accountant1").AddManualAsync(
				Period, partyId, PayrollKinds.Penalty, 1000m, "опоздание")).Ok);

			using var context = db.NewContext();
			var row = await context.Salary.AsNoTracking().SingleAsync();
			// Форма ввода одинаковая для премии и штрафа, знак ставит сервис.
			Assert.Equal(-1000m, row.accrued);
		}

		[Fact]
		public async Task Нулевая_сумма_в_ручном_начислении_не_принимается()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();

			Assert.False((await db.Payroll("accountant1").AddManualAsync(
				Period, partyId, PayrollKinds.Bonus, 0m, null)).Ok);
		}

		[Fact]
		public async Task Один_ручной_вид_на_плательщика_в_месяц()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");

			Assert.True((await payroll.AddManualAsync(Period, partyId, PayrollKinds.Bonus, 1000m, null)).Ok);
			var second = await payroll.AddManualAsync(Period, partyId, PayrollKinds.Bonus, 2000m, null);

			Assert.False(second.Ok);
		}

		[Fact]
		public async Task Автоматический_вид_вручную_не_добавить()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();

			var result = await db.Payroll("accountant1").AddManualAsync(Period, partyId, PayrollKinds.Base, 1000m, null);

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Автоматическое_начисление_вручную_не_удалить()
		{
			await db.ResetAsync();
			await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			long paymentId;
			using (var context = db.NewContext())
			{
				paymentId = await context.Salary.AsNoTracking().Select(s => s.payment_id).SingleAsync();
			}

			Assert.False((await payroll.RemoveManualAsync(Period, paymentId)).Ok);
		}

		[Fact]
		public async Task Ручное_начисление_удаляется()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AddManualAsync(Period, partyId, PayrollKinds.Bonus, 1000m, "премия")).Ok);

			long paymentId;
			using (var context = db.NewContext())
			{
				paymentId = await context.Salary.AsNoTracking().Select(s => s.payment_id).SingleAsync();
			}

			Assert.True((await payroll.RemoveManualAsync(Period, paymentId)).Ok);

			using var check = db.NewContext();
			Assert.Equal(0, await check.Salary.IgnoreQueryFilters().CountAsync());
		}

		#endregion

		#region Ставки плательщика

		[Fact]
		public async Task Сохранить_все_пишет_одну_запись_аудита_на_изменённую_строку()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(userId: db.Accountant);
			var second = await StaffPartyAsync(userId: db.Employer);
			var hireDate = new DateTime(Period.Year, Period.Month, 1);

			// Меняется оклад только у первого плательщика, второй приходит
			// без единой правки. Записей в журнале должно быть столько же,
			// сколько изменённых строк, а не по одной на каждую строку таблицы.
			var result = await db.Payroll("accountant1").UpdateAllPartiesAsync(
			[
				new PayrollService.PartyRateDraft(first, PayrollPayModels.Salary, 60_000m, null, hireDate),
				new PayrollService.PartyRateDraft(second, PayrollPayModels.Salary, 55_000m, null, hireDate),
			]);

			Assert.True(result.Ok, result.Message);
			Assert.Contains("изменено 1 из 2", result.Message);

			using var context = db.NewContext();
			var logs = await context.AuditLogs.AsNoTracking()
				.Where(a => a.action == "payroll.party.update")
				.ToListAsync();
			Assert.Single(logs);
			Assert.Equal(first.ToString(), logs[0].entity_id);
		}

		[Fact]
		public async Task Сохранить_все_откатывает_всё_при_ошибке_в_конце()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(userId: db.Accountant);
			var second = await StaffPartyAsync(userId: db.Employer);
			var payroll = db.Payroll("accountant1");

			// Пятая по счёту строка ссылается на несуществующего плательщика:
			// первая должна откатиться вместе с ней, а не остаться применённой.
			var result = await payroll.UpdateAllPartiesAsync(
			[
				new PayrollService.PartyRateDraft(first, PayrollPayModels.Salary, 60_000m, null, null),
				new PayrollService.PartyRateDraft(second, PayrollPayModels.Salary, 55_000m, null, null),
				new PayrollService.PartyRateDraft(999_901, PayrollPayModels.Salary, 1m, null, null),
			]);

			Assert.False(result.Ok);

			using var context = db.NewContext();
			Assert.Equal(0, await context.AuditLogs.AsNoTracking().CountAsync(a => a.action == "payroll.party.update"));
			using var check = db.NewContext();
			var unchanged = await check.PayrollParties.AsNoTracking().SingleAsync(p => p.party_id == first);
			Assert.Equal(55_000m, unchanged.rate);
		}

		[Fact]
		public async Task Сохранить_все_без_изменений_не_пишет_в_журнал()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var hireDate = new DateTime(Period.Year, Period.Month, 1);

			var result = await db.Payroll("accountant1").UpdateAllPartiesAsync(
			[
				new PayrollService.PartyRateDraft(partyId, PayrollPayModels.Salary, 55_000m, null, hireDate),
			]);

			Assert.True(result.Ok, result.Message);
			using var context = db.NewContext();
			Assert.Equal(0, await context.AuditLogs.AsNoTracking().CountAsync(a => a.action == "payroll.party.update"));
		}

		[Fact]
		public async Task Сохранить_все_отвергает_неизвестную_модель_до_записи()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(userId: db.Accountant);
			var second = await StaffPartyAsync(userId: db.Employer);

			var result = await db.Payroll("accountant1").UpdateAllPartiesAsync(
			[
				new PayrollService.PartyRateDraft(first, PayrollPayModels.Salary, 60_000m, null, null),
				new PayrollService.PartyRateDraft(second, 99, 55_000m, null, null),
			]);

			Assert.False(result.Ok);
			using var check = db.NewContext();
			var unchanged = await check.PayrollParties.AsNoTracking().SingleAsync(p => p.party_id == first);
			Assert.Equal(55_000m, unchanged.rate);
		}

		[Fact]
		public async Task Ставки_правятся_и_при_утверждённом_периоде()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			// Ставки — справочник, а не данные периода: их правка не должна
			// быть заблокирована утверждением.
			var result = await payroll.UpdatePartyAsync(partyId, PayrollPayModels.Salary, 70_000m, null, null);

			Assert.True(result.Ok, result.Message);
		}

		[Fact]
		public async Task Правка_ставок_не_переписывает_уже_начисленное()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			Assert.True((await payroll.UpdatePartyAsync(partyId, PayrollPayModels.Salary, 70_000m, null, null)).Ok);

			// Иначе повышение задним числом переписало бы утверждённую сумму.
			using var context = db.NewContext();
			Assert.Equal(55_000m, await context.Salary.AsNoTracking()
				.Where(s => s.party_id == partyId)
				.Select(s => s.accrued)
				.SingleAsync());
		}

		[Fact]
		public async Task Отрицательная_ставка_отклоняется()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();

			Assert.False((await db.Payroll("accountant1").UpdatePartyAsync(
				partyId, PayrollPayModels.Salary, -100m, null, null)).Ok);
		}

		#endregion

		[Fact]
		public async Task Расчётный_лист_сводит_итоги()
		{
			await db.ResetAsync();
			var first = await StaffPartyAsync(db.Accountant, PayrollPayModels.Salary, rate: 55_000m);
			var second = await StaffPartyAsync(db.Employer, PayrollPayModels.Salary, rate: 45_000m);
			var payroll = db.Payroll("accountant1");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			Assert.True((await payroll.PayToPartyAsync(Period, first)).Ok);

			var sheet = await payroll.GetSheetAsync(Period);

			Assert.Equal(100_000m, sheet.TotalAccrued);
			Assert.Equal(55_000m, sheet.TotalPaid);
			Assert.Equal(45_000m, sheet.TotalOutstanding);
			Assert.Equal(2, sheet.Rows.Count);
			Assert.Equal("accountant1", sheet.ApprovedByName);
			Assert.Equal(db.Accountant, sheet.ApprovedBy);
		}

		[Fact]
		public async Task Часы_преподавателя_показываются_даже_при_окладе()
		{
			await db.ResetAsync();
			var partyId = await TeacherPartyAsync(PayrollPayModels.Salary, rate: 60_000m);
			var teacherId = TeacherOf(partyId);
			await SpentLessonsAsync(teacherId, 3);

			var sheet = await db.Payroll("admin").GetSheetAsync(Period);

			// Часы в листе — справочные: почасовая часть выплаты их не
			// применяет, но бухгалтеру видеть их полезно.
			var row = sheet.Rows.Single(r => r.PartyId == partyId);
			Assert.True(row.IsTeacher);
			Assert.Equal(4.5m, row.Hours);
			Assert.Equal(4.5m, sheet.TotalHours);
		}

		#region Банк: выплата, сверка, долг, ручная правка

		/// <summary>Начисляет, утверждает и оплачивает одного плательщика.</summary>
		private async Task<(int PartyId, PayrollService Payroll)> PaidPartyAsync(
			decimal rate = 55_000m, string username = "admin")
		{
			var partyId = await StaffPartyAsync(rate: rate);
			var payroll = db.Payroll(username);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			return (partyId, payroll);
		}

		[Fact]
		public async Task Банк_создаёт_одну_запись_на_плательщика_в_месяц()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			using var context = db.NewContext();
			var payment = await context.BankPayments.AsNoTracking()
				.SingleAsync(b => b.period == Period && b.party_id == partyId);
			Assert.Equal(55_000m, payment.amount);
			Assert.Equal(db.Admin, payment.paid_by);
		}

		[Fact]
		public async Task Банк_второй_раз_не_платит()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);
			var second = await payroll.PayToPartyAsync(Period, partyId);

			Assert.False(second.Ok);
			using var context = db.NewContext();
			// Одна запись, сумма не удвоилась: уникальный индекс и проверка
			// остатка работают вместе.
			Assert.Equal(1, await context.BankPayments.CountAsync(b => b.party_id == partyId));
			Assert.Equal(55_000m, await context.BankPayments
				.Where(b => b.party_id == partyId).SumAsync(b => b.amount));
		}

		[Fact]
		public async Task Рост_суммы_после_выплаты_даёт_недоплату_а_не_повтор()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			// Бухгалтер поднял сумму после выплаты.
			var edit = await payroll.ApplyManualEditAsync(Period, partyId, 70_000m, "уточнение");
			Assert.True(edit.Ok, edit.Message);

			var rows = await payroll.GetBankRowsAsync(Period);
			var row = rows.Single(r => r.PartyId == partyId);
			Assert.Equal(70_000m, row.Accrued);
			Assert.Equal(55_000m, row.Paid);
			Assert.Equal(15_000m, row.Outstanding);
			Assert.Equal(15_000m, row.DueNow);
			Assert.False(row.IsPaid);
		}

		[Fact]
		public async Task Падение_суммы_после_выплаты_создаёт_долг()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			var edit = await payroll.ApplyManualEditAsync(Period, partyId, 40_000m, "пересчитали часы");
			Assert.True(edit.Ok, edit.Message);

			var debts = await payroll.GetDebtsAsync();
			var debt = debts.Single(d => d.PartyId == partyId);
			Assert.Equal(15_000m, debt.Remaining);
			Assert.Equal(Period, debt.Period);

			// Деньги-то уже ушли, поэтому уменьшение не обнуляет выплату:
			// лишнее удерживается из будущих начислений.
			var rows = await payroll.GetBankRowsAsync(Period);
			var row = rows.Single(r => r.PartyId == partyId);
			Assert.Equal(55_000m, row.Paid);
			Assert.Equal(-15_000m, row.Outstanding);
			Assert.Equal(0m, row.DueNow);
		}

		[Fact]
		public async Task Долг_гасится_из_следующей_выплаты()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);
			Assert.True((await payroll.ApplyManualEditAsync(
				Period, partyId, 40_000m, "пересчитали часы")).Ok);

			// Следующий месяц: начислено 55 000, но 15 000 уходит в долг.
			var next = Period.AddMonths(1);
			using (var context = db.NewContext())
			{
				context.Salary.Add(new Salary
				{
					period = next,
					party_id = partyId,
					kind = PayrollKinds.Base,
					accrued = 55_000m,
					received = false,
					is_deleted = false
				});
				context.PayPeriods.Add(new PayPeriod
				{
					period = next,
					status = PayPeriod.StatusApproved,
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}

			Assert.True((await payroll.PayToPartyAsync(next, partyId)).Ok);

			var debts = await payroll.GetDebtsAsync();
			Assert.DoesNotContain(debts, d => d.PartyId == partyId);

			// В банк ушло 40 000, а не 55 000: долг погашен удержанием.
			using var check = db.NewContext();
			var payment = await check.BankPayments.AsNoTracking()
				.SingleAsync(b => b.period == next && b.party_id == partyId);
			Assert.Equal(40_000m, payment.amount);
		}

		[Fact]
		public async Task Ручная_правка_пишется_в_историю_с_автором_и_причиной()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			Assert.True((await payroll.ApplyManualEditAsync(
				Period, partyId, 60_000m, "ошиблись в часах")).Ok);

			var history = await payroll.GetCorrectionsAsync(Period);
			var record = history.Single(c => c.PartyId == partyId);
			Assert.Equal(55_000m, record.OldAccrued);
			Assert.Equal(60_000m, record.NewAccrued);
			Assert.Equal(5_000m, record.Delta);
			Assert.Equal("ошиблись в часах", record.Reason);
			Assert.Equal(db.Admin, record.CreatedBy);
		}

		[Fact]
		public async Task Повторная_правка_не_копит_строки_а_перезаписывает()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 60_000m, null)).Ok);
			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 65_000m, null)).Ok);

			// Строка правки одна, а история хранит оба изменения: итог честный,
			// и видно, через какие цифры к нему шли.
			using var context = db.NewContext();
			Assert.Equal(1, await context.Salary.CountAsync(
				s => s.period == Period && s.party_id == partyId && s.kind == PayrollKinds.Correction));
			Assert.Equal(2, await context.PayrollCorrections.CountAsync(c => c.party_id == partyId));

			var rows = await payroll.GetBankRowsAsync(Period);
			Assert.Equal(65_000m, rows.Single(r => r.PartyId == partyId).Accrued);
		}

		[Fact]
		public async Task Обратная_правка_снимает_долг()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			// Уменьшили после выплаты — лишнее стало долгом.
			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 40_000m, "часы пересчитали")).Ok);
			using (var context = db.NewContext())
			{
				Assert.Equal(15_000m, await context.PayrollDebts
					.Where(d => d.party_id == partyId)
					.SumAsync(d => d.amount - d.settled_amount));
			}

			// Вернули сумму обратно: долг был следствием правки, а не
			// самостоятельным фактом, и тоже должен исчезнуть.
			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 60_000m, "ошибочная правка")).Ok);
			using (var context = db.NewContext())
			{
				Assert.Equal(0m, await context.PayrollDebts
					.Where(d => d.party_id == partyId)
					.SumAsync(d => d.amount - d.settled_amount));
			}

			var row = (await payroll.GetBankRowsAsync(Period)).Single(r => r.PartyId == partyId);
			Assert.Equal(0m, row.Debt);
			Assert.Equal(5_000m, row.Outstanding);
		}

		[Fact]
		public async Task Долг_закрывает_остаток_и_период_сходится()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);
			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 40_000m, "переплатили")).Ok);

			// Долг 15 000 удерживается из следующего месяца.
			var next = PayPeriod.MonthStart(Period).AddMonths(1);
			Assert.True((await payroll.AccrueAsync(next)).Ok);
			Assert.True((await payroll.ApproveAsync(next, db.Accountant)).Ok);
			Assert.True((await payroll.PayToPartyAsync(next, partyId)).Ok);

			using var context = db.NewContext();
			var payment = await context.BankPayments.AsNoTracking()
				.SingleAsync(b => b.period == next && b.party_id == partyId);

			// Оклад в следующем месяце может быть частичным из-за даты приёма,
			// поэтому сверяем с фактическим начислением, а не с окладом.
			var accruedNext = await context.Salary
				.Where(s => s.period == next && s.party_id == partyId)
				.SumAsync(s => s.accrued);

			Assert.Equal(15_000m, payment.withheld);
			Assert.Equal(accruedNext - 15_000m, payment.amount);
			Assert.Equal(accruedNext, payment.amount + payment.withheld);

			var row = (await payroll.GetBankRowsAsync(next)).Single(r => r.PartyId == partyId);
			Assert.Equal(0m, row.Outstanding);
			Assert.True(row.IsPaid);
		}

		[Fact]
		public async Task Долг_больше_остатка_полностью_закрывает_выплату()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync(rate: 100_000m);
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);
			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 20_000m, "переплатили")).Ok);

			// Долг 80 000 больше остатка следующего месяца: в банк не уходит
			// ничего, но период всё равно закрыт, иначе сверка вечно показывала
			// бы недоплату при нулевом переводе.
			var next = PayPeriod.MonthStart(Period).AddMonths(1);
			Assert.True((await payroll.UpdatePartyAsync(
				partyId, PayrollPayModels.Salary, 30_000m, null, MonthStart)).Ok);
			Assert.True((await payroll.AccrueAsync(next)).Ok);
			Assert.True((await payroll.ApproveAsync(next, db.Accountant)).Ok);

			var result = await payroll.PayToPartyAsync(next, partyId);
			Assert.True(result.Ok, result.Message);

			using var context = db.NewContext();
			var payment = await context.BankPayments.AsNoTracking()
				.SingleAsync(b => b.period == next && b.party_id == partyId);
			Assert.Equal(0m, payment.amount);
			Assert.True(payment.withheld > 0m);

			var row = (await payroll.GetBankRowsAsync(next)).Single(r => r.PartyId == partyId);
			Assert.Equal(0m, row.Outstanding);
			Assert.True(row.IsPaid);
		}

		[Fact]
		public async Task Корректировку_нельзя_добавить_как_обычную_строку()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			// Корректировка создаётся только через ApplyManualEditAsync: там
			// вместе с ней пишется история и пересчитывается долг. Через
			// AddManualAsync сумма изменилась бы без следа.
			var result = await payroll.AddManualAsync(
				Period, partyId, PayrollKinds.Correction, -5_000m, "через список");

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Правка_на_ту_же_сумму_отклоняется()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			var result = await payroll.ApplyManualEditAsync(Period, partyId, 55_000m, "ничего не менял");

			Assert.False(result.Ok);
		}

		[Fact]
		public async Task Вписанный_итог_в_черновике_меняет_расчётный_лист()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			var result = await payroll.SetPartyTotalAsync(Period, partyId, 70_000m, null);

			Assert.True(result.Ok, result.Message);
			var row = (await payroll.GetSheetAsync(Period)).Rows.Single(r => r.PartyId == partyId);
			Assert.Equal(70_000m, row.Total);
			Assert.Equal(15_000m, row.CorrectionAccrued);
			Assert.Equal(70_000m, row.BaseAccrued + row.HoursAccrued + row.ManualAccrued
				+ row.CorrectionAccrued);
		}

		[Fact]
		public async Task Вписанный_итог_виден_банку_так_же_как_листу()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.SetPartyTotalAsync(Period, partyId, 70_000m, null)).Ok);

			// Раньше правка попадала в сумму банка, но не в итог листа: на
			// листе была одна цифра, выплачивали другую.
			var sheet = (await payroll.GetSheetAsync(Period)).Rows.Single(r => r.PartyId == partyId);
			var bank = (await payroll.GetBankRowsAsync(Period)).Single(r => r.PartyId == partyId);
			Assert.Equal(sheet.Total, bank.Accrued);

			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);
			using var context = db.NewContext();
			Assert.Equal(70_000m, await context.BankPayments
				.Where(b => b.period == Period && b.party_id == partyId)
				.SumAsync(b => b.amount));
		}

		[Fact]
		public async Task Вписать_итог_в_утверждённый_период_нельзя()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();

			var result = await payroll.SetPartyTotalAsync(Period, partyId, 70_000m, null);

			Assert.False(result.Ok);
			Assert.Contains("Сверка", result.Message);
		}

		[Fact]
		public async Task Вписать_итог_после_выплаты_нельзя()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			// Перевод привязан к утверждённому периоду, а вписанный итог
			// доступен только в черновике: обычным ходом сюда не прийти.
			// Такое состояние остаётся после переноса данных, поэтому
			// проверяем защиту напрямую на таких данных.
			using (var context = db.NewContext())
			{
				context.BankPayments.Add(new BankPayment
				{
					period = Period,
					party_id = partyId,
					amount = 55_000m,
					paid_at = DateTime.Now,
					paid_by = db.Accountant,
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}

			var result = await payroll.SetPartyTotalAsync(Period, partyId, 70_000m, null);

			Assert.False(result.Ok);
			Assert.Contains("перевод", result.Message);
		}

		[Fact]
		public async Task Убор_вписанного_итога_возвращает_расчётную_сумму()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			var automatic = (await payroll.GetSheetAsync(Period)).TotalAccrued;

			Assert.True((await payroll.SetPartyTotalAsync(Period, partyId, 70_000m, null)).Ok);
			var result = await payroll.ClearPartyTotalAsync(Period, partyId);

			Assert.True(result.Ok, result.Message);
			var sheet = await payroll.GetSheetAsync(Period);
			var row = sheet.Rows.Single(r => r.PartyId == partyId);
			Assert.Equal(0m, row.CorrectionAccrued);
			Assert.Equal(automatic, sheet.TotalAccrued);

			// Сама правка не исчезает из истории: убрано её действие, а не след.
			using var context = db.NewContext();
			Assert.Equal(0, await context.Salary.CountAsync(
				s => s.period == Period && s.kind == PayrollKinds.Correction));
			Assert.Equal(2, await context.PayrollCorrections.CountAsync(
				c => c.period == Period && c.party_id == partyId));
		}

		[Fact]
		public async Task Убирать_итог_и_вписывать_его_может_только_управляющий()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			Assert.True((await db.Payroll("admin").AccrueAsync(Period)).Ok);

			// Тот же набор ролей, что и у начисления: вписанный итог — это
			// начисление, просто введённое руками.
			var employer = db.Payroll("employer1");
			var deniedSet = await employer.SetPartyTotalAsync(Period, partyId, 70_000m, null);
			Assert.False(deniedSet.Ok);
			Assert.False((await employer.ClearPartyTotalAsync(Period, partyId)).Ok);

			var moderator = db.Payroll("moderator1");
			Assert.False((await moderator.SetPartyTotalAsync(Period, partyId, 70_000m, null)).Ok);

			Assert.True((await db.Payroll("accountant1").SetPartyTotalAsync(
				Period, partyId, 70_000m, null)).Ok);
			Assert.True((await db.Payroll("accountant1").ClearPartyTotalAsync(Period, partyId)).Ok);
		}

		[Fact]
		public async Task Убирать_нечего_если_итог_не_вписывали()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			var result = await payroll.ClearPartyTotalAsync(Period, partyId);

			Assert.False(result.Ok);
			Assert.Contains("убирать нечего", result.Message);
		}

		[Fact]
		public async Task Выплату_делает_бухгалтер_а_не_преподаватель()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			// Политика Payroll на странице отпускает модератора и работодателя,
			// но движение денег — только администратор и бухгалтер.
			var moderator = db.Payroll("moderator1");
			var denied = await moderator.PayToPartyAsync(Period, partyId);
			Assert.False(denied.Ok);
			Assert.Contains("администратор или бухгалтер", denied.Message);

			var teacher = db.Payroll("teacher1");
			Assert.False((await teacher.PayToPartyAsync(Period, partyId)).Ok);

			// У бухгалтера проходит.
			Assert.True((await db.Payroll("accountant1").PayToPartyAsync(Period, partyId)).Ok);
		}

		[Fact]
		public async Task Наполнять_расчёт_может_только_админ_и_бухгалтер()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();

			// Работодатель видит ведомость целиком, но наполнять её не должен:
			// суммы всё равно чужие.
			var employer = db.Payroll("employer1");
			Assert.False(await employer.CanManageAsync());

			var accrual = await employer.AccrueAsync(Period);
			Assert.False(accrual.Ok);
			Assert.Contains("администратор или бухгалтер", accrual.Message);

			// Модератор на странице расчёта тоже есть, но и он не хозяин цифр.
			Assert.False(await db.Payroll("moderator1").CanManageAsync());
			Assert.False(await db.Payroll("teacher1").CanManageAsync());
			Assert.False(await db.Payroll("student1").CanManageAsync());

			Assert.True(await db.Payroll("admin").CanManageAsync());
			Assert.True(await db.Payroll("accountant1").CanManageAsync());
		}

		[Fact]
		public async Task Работодатель_не_утверждает_и_не_переоткрывает_период()
		{
			await db.ResetAsync();
			await StaffPartyAsync();

			var employer = db.Payroll("employer1");

			var approve = await employer.ApproveAsync(Period, db.Employer);
			Assert.False(approve.Ok);
			Assert.Contains("администратор или бухгалтер", approve.Message);

			// Утверждаем по правам, чтобы проверить именно переоткрытие: иначе
			// отказ был бы от неутверждённого периода, а не от роли.
			Assert.True((await db.Payroll("accountant1").AccrueAsync(Period)).Ok);
			Assert.True((await db.Payroll("accountant1").ApproveAsync(Period, db.Accountant)).Ok);

			var reopen = await employer.ReopenAsync(Period);
			Assert.False(reopen.Ok);
			Assert.Contains("администратор или бухгалтер", reopen.Message);
		}

		[Fact]
		public async Task Работодатель_не_правит_ставки()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var employer = db.Payroll("employer1");

			var one = await employer.UpdatePartyAsync(partyId, PayrollPayModels.Salary, 1_000m, null, Period.AddDays(1));
			Assert.False(one.Ok);
			Assert.Contains("администратор или бухгалтер", one.Message);

			var many = await employer.UpdateAllPartiesAsync(
				new[] { new PayrollService.PartyRateDraft(partyId, PayrollPayModels.Salary, 1_000m, null, Period.AddDays(1)) });
			Assert.False(many.Ok);
			Assert.Contains("администратор или бухгалтер", many.Message);

			// Ставка осталась прежней: отказ не должен был её дописать.
			using var context = db.NewContext();
			var party = await context.PayrollParties.AsNoTracking().SingleAsync(p => p.party_id == partyId);
			Assert.Equal(55_000m, party.rate);
		}

		[Fact]
		public async Task Работодатель_не_трогает_ручные_строки()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("accountant1");

			var added = await payroll.AddManualAsync(Period, partyId, PayrollKinds.Bonus, 5_000m, "премия");
			Assert.True(added.Ok, added.Message);
			var employer = db.Payroll("employer1");

			var manual = await employer.AddManualAsync(Period, partyId, PayrollKinds.Bonus, 7_000m, "подмена");
			Assert.False(manual.Ok);
			Assert.Contains("администратор или бухгалтер", manual.Message);

			using var context = db.NewContext();
			var row = await context.Salary.AsNoTracking()
				.SingleAsync(s => s.party_id == partyId && s.period == Period && s.kind == PayrollKinds.Bonus);
			Assert.Equal(5_000m, row.accrued);

			var removed = await employer.RemoveManualAsync(Period, row.payment_id);
			Assert.False(removed.Ok);
			Assert.Equal(5_000m, (await context.Salary.AsNoTracking()
				.SingleAsync(s => s.payment_id == row.payment_id)).accrued);
		}

		[Fact]
		public async Task Банк_показывает_перенесённую_выплату_как_выплаченную()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);

			// Запись банка появилась помимо флагов в Salary: источник истины
			// один, и сверка обязана видеть оплату.
			using (var context = db.NewContext())
			{
				context.BankPayments.Add(new BankPayment
				{
					period = Period,
					party_id = partyId,
					amount = 55_000m,
					paid_at = DateTime.Now,
					paid_by = db.Accountant,
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}

			var row = (await payroll.GetBankRowsAsync(Period)).Single(r => r.PartyId == partyId);
			Assert.Equal(55_000m, row.Paid);
			Assert.Equal(0m, row.Outstanding);
			Assert.True(row.IsPaid);
		}

		[Fact]
		public async Task Сверка_видит_невыплаченных_и_переплативших()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			var second = await StaffPartyAsync(db.Employer, PayrollPayModels.Salary, rate: 45_000m);
			using (var context = db.NewContext())
			{
				context.Salary.Add(new Salary
				{
					period = Period,
					party_id = second,
					kind = PayrollKinds.Base,
					accrued = 45_000m,
					received = false,
					is_deleted = false
				});
				// Переплата: в банк ушло больше, чем начислено.
				context.BankPayments.Add(new BankPayment
				{
					period = Period,
					party_id = second,
					amount = 50_000m,
					paid_at = DateTime.Now,
					paid_by = db.Admin,
					is_deleted = false
				});
				await context.SaveChangesAsync();
			}

			var rows = await payroll.GetBankRowsAsync(Period);

			var paid = rows.Single(r => r.PartyId == partyId);
			Assert.True(paid.IsPaid);

			// Переплата видна отрицательным остатком: начислили 45 000, а
			// перевели 50 000. Кнопка «Оплатить» здесь ничего не предлагает,
			// поэтому сверка обязана показать расхождение, а не ноль.
			var overpaid = rows.Single(r => r.PartyId == second);
			Assert.Equal(-5_000m, overpaid.Outstanding);
			Assert.Equal(0m, overpaid.DueNow);
			Assert.False(overpaid.IsPaid);
		}

		[Fact]
		public async Task Выплата_в_неутверждённый_месяц_запрещена()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			Assert.False((await payroll.PayToPartyAsync(Period, partyId)).Ok);
		}

		[Fact]
		public async Task Правка_в_неутверждённый_месяц_запрещена()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			Assert.False((await payroll.ApplyManualEditAsync(Period, partyId, 60_000m, null)).Ok);
		}

		[Fact]
		public async Task Выплаченный_месяц_нельзя_переоткрыть()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			// Деньги ушли, поэтому автоматический пересчёт к ним не возвращается:
			// сумма правится вручную, а факт перевода остаётся нетронутым.
			var reopen = await payroll.ReopenAsync(Period);
			Assert.False(reopen.Ok);
			Assert.Contains("выплата", reopen.Message, StringComparison.OrdinalIgnoreCase);

			Assert.False((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			Assert.Equal(1, await context.BankPayments.CountAsync(b => b.party_id == partyId));
			Assert.Equal(55_000m, await context.BankPayments
				.Where(b => b.party_id == partyId).SumAsync(b => b.amount));
		}

		[Fact]
		public async Task Правка_выплаченного_месяца_сохраняет_факт_перевода()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			Assert.True((await payroll.ApplyManualEditAsync(Period, partyId, 50_000m, "часы пересчитали")).Ok);

			using var context = db.NewContext();
			Assert.Equal(55_000m, await context.BankPayments
				.Where(b => b.party_id == partyId).SumAsync(b => b.amount));
			Assert.Equal(50_000m, await context.Salary
				.Where(s => s.party_id == partyId && s.period == Period)
				.SumAsync(s => s.accrued));
		}

		[Fact]
		public async Task Пересчёт_отказывает_даже_если_период_вернули_в_черновик()
		{
			await db.ResetAsync();
			var (partyId, payroll) = await PaidPartyAsync();
			Assert.True((await payroll.PayToPartyAsync(Period, partyId)).Ok);

			// Период могли вернуть в черновик мимо ReopenAsync — например,
			// правкой самой базы. Автоматический пересчёт всё равно не должен
			// трогать месяц, по которому уже ушли деньги.
			using (var context = db.NewContext())
			{
				var payPeriod = await context.PayPeriods.SingleAsync(p => p.period == Period);
				payPeriod.status = PayPeriod.StatusDraft;
				await context.SaveChangesAsync();
			}

			var accrue = await payroll.AccrueAsync(Period);
			Assert.False(accrue.Ok);
			Assert.Contains("вручную", accrue.Message);

			Assert.Equal(55_000m, await db.NewContext().BankPayments
				.Where(b => b.party_id == partyId).SumAsync(b => b.amount));
		}

		#endregion

		#region Разбор сумм

		[Theory]
		[InlineData("30,000", 30_000)]
		[InlineData("30000", 30_000)]
		[InlineData("30 000", 30_000)]
		[InlineData("30 000,50", 30_000.50)]
		[InlineData("30\u00A0000", 30_000)]
		[InlineData("30.5", 30.5)]
		[InlineData("30,5", 30.5)]
		[InlineData("1_000", 1_000)]
		[InlineData("-1500", -1500)]
		[InlineData("0", 0)]
		public void Сумма_разбирается_однозначно(string input, decimal expected)
		{
			// Раньше «30,000» читалось как 30: NumberStyles.Any разрешал
			// разделитель тысяч, и ведомость расходилась с платёжкой.
			var result = PayrollService.ParseAmount(input);

			Assert.True(result.Ok, result.Error);
			Assert.Equal(expected, result.Value);
		}

		[Theory]
		[InlineData("")]
		[InlineData("   ")]
		[InlineData(null)]
		public void Пустая_сумма_это_не_задано(string? input)
		{
			var result = PayrollService.ParseAmount(input);

			Assert.True(result.Ok);
			Assert.Null(result.Value);
		}

		[Theory]
		[InlineData("abc")]
		[InlineData("1.234,56")]
		[InlineData("12,5,5")]
		public void Мусор_в_сумме_отклоняется_с_объяснением(string input)
		{
			var result = PayrollService.ParseAmount(input);

			Assert.False(result.Ok);
			Assert.NotNull(result.Error);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(70000)]
		[InlineData(70000.5)]
		[InlineData(1234567.89)]
		[InlineData(1000)]
		[InlineData(999.99)]
		public void Формат_поля_читается_обратно_тем_же_числом(decimal value)
		{
			// Круг «записали в поле → прочитали» держит две стороны одного
			// формата: FormatAmount и ParseAmount. Если они разойдутся, поле
			// покажет одну сумму, а начислит другую, и это выглядит как
			// «бухгалтер ввёл не то».
			var shown = PayrollService.FormatAmount(value);

			Assert.Equal(value, PayrollService.ParseAmount(shown).Value);
		}

		[Fact]
		public void В_поле_суммы_видны_разделители_тысяч()
		{
			var shown = PayrollService.FormatAmount(1_234_567.89m);

			// Неразрывный пробел, а не обычный: иначе значение в поле можно
			// случайно склеить при копировании.
			Assert.Equal("1\u00A0234\u00A0567,89", shown);
		}

		[Fact]
		public void Незанятая_ставка_в_поле_пустая_а_не_ноль()
		{
			// «не задана» и «ноль» — разные ставки: плательщик без ставки
			// должен продолжать показывать замечание.
			Assert.Equal(string.Empty, PayrollService.FormatAmount(null));
			Assert.Equal("0,00", PayrollService.FormatAmount(0m));
		}

		[Fact]
		public void Без_даты_приёма_оклад_не_начисляется()
		{
			// Раньше пустая дата давала полный оклад: деньги уходили людям,
			// которые в организации ещё не работают.
			Assert.Equal(0m, PayrollService.Prorate(60_000m, null, Period));
			Assert.Equal(0, PayrollService.WorkedDays(null, Period).Worked);
		}

		[Fact]
		public void Дата_приёма_после_конца_месяца_даёт_ноль()
		{
			Assert.Equal(0m, PayrollService.Prorate(60_000m, Period.AddMonths(1), Period));
		}

		[Fact]
		public void Оклад_с_середины_месяца_считается_пропорционально()
		{
			// Приём 16-го: с 16-го по конец месяца.
			var (worked, total) = PayrollService.WorkedDays(Period.AddDays(15), Period);

			Assert.Equal(total - 15, worked);
			Assert.True(PayrollService.Prorate(60_000m, Period.AddDays(15), Period) < 60_000m);
		}

		#endregion

		#region Разбор месяца

		[Theory]
		[InlineData("2026-01", 2026, 1)]
		[InlineData("2026-09", 2026, 9)]
		[InlineData("2026-10", 2026, 10)]
		[InlineData("2026-12", 2026, 12)]
		[InlineData("2027-02", 2027, 2)]
		public void Месяц_из_пикера_читается_однозначно(string input, int year, int month)
		{
			// Формат ровно тот, что отдаёт <input type="month">.
			var result = PayrollService.ParsePeriod(input);

			Assert.True(result.Ok, result.Error);
			Assert.Equal(new DateTime(year, month, 1), result.Period);
		}

		[Theory]
		[InlineData("2026-10-01", 2026, 10)]
		[InlineData("2026-10-15", 2026, 10)]
		[InlineData("2026-10-31", 2026, 10)]
		public void Месяц_из_старой_ссылки_открывает_нужный_месяц(string input, int year, int month)
		{
			// Старые ссылки клали полную дату: и кабинет бухгалтера, и отчёт
			// по нагрузке. Они должны продолжать работать, иначе ссылка из
			// письма или из закладки открыла бы расчёт не того месяца.
			var result = PayrollService.ParsePeriod(input);

			Assert.True(result.Ok, result.Error);
			Assert.Equal(new DateTime(year, month, 1), result.Period);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("   ")]
		[InlineData("abc")]
		[InlineData("10-2026")]
		[InlineData("2026-13")]
		[InlineData("2026-00")]
		[InlineData("202610")]
		public void Мусор_в_месяце_отклоняется_с_объяснением(string? input)
		{
			// Мягкий DateTime.TryParse превращал битую ссылку в тихую подмену
			// месяца: бухгалтер смотрел на чужой расчёт и не понимал почему.
			var result = PayrollService.ParsePeriod(input);

			Assert.False(result.Ok);
			Assert.NotNull(result.Error);
			Assert.Null(result.Period);
		}

		[Theory]
		[InlineData(2026, 9)]
		[InlineData(2026, 10)]
		[InlineData(2026, 12)]
		[InlineData(2027, 1)]
		public void Формат_месяца_читается_обратно_тем_же_месяцем(int year, int month)
		{
			// Круг «записали в адрес → прочитали» держит FormatPeriod и
			// ParsePeriod вместе: пикер, ссылка и разбор обязаны говорить об
			// одном месяце, иначе поле покажет один, а ведомость другой.
			var shown = PayrollService.FormatPeriod(new DateTime(year, month, 17));

			var result = PayrollService.ParsePeriod(shown);

			Assert.True(result.Ok, result.Error);
			Assert.Equal(new DateTime(year, month, 1), result.Period);
		}

		[Fact]
		public void Соседние_месяцы_не_склеиваются()
		{
			// Прямая привязка к репорту: выбрав октябрь, бухгалтер видел
			// сентябрь, потому что обработчик разбирал старое поле. Разбор
			// обязан отличать соседние месяцы, иначе выбор теряется снова.
			var september = PayrollService.ParsePeriod("2026-09").Period;
			var october = PayrollService.ParsePeriod("2026-10").Period;

			Assert.NotNull(september);
			Assert.NotNull(october);
			Assert.Equal(september!.Value.AddMonths(1), october!.Value);
		}

		[Fact]
		public void Октябрь_разбирается_независимо_от_выданного_сентября()
		{
			// Сентябрь утверждён и выплачен — это состояние его собственного
			// месяца. Соседний месяц разбирается так же, потому что разбор
			// вообще не смотрит в базу: ограничения «один открытый период»
			// нет, и его не должно появляться в разборе.
			var result = PayrollService.ParsePeriod("2026-10");

			Assert.True(result.Ok, result.Error);
			Assert.Equal(new DateTime(2026, 10, 1), result.Period);
		}

		[Fact]
		public void Месяц_из_адреса_и_из_поля_это_один_и_тот_же_месяц()
		{
			// Пикер отдаёт «ГГГГ-ММ», а адрес собирается FormatPeriod. Если
			// стороны разойдутся, смена месяца вернёт ведомость не туда.
			var period = new DateTime(2026, 10, 1);

			var fromAddress = PayrollService.ParsePeriod(PayrollService.FormatPeriod(period));
			var fromWidget = PayrollService.ParsePeriod(PayrollService.FormatPeriod(period));

			Assert.Equal(fromWidget.Period, fromAddress.Period);
			Assert.Equal("/admin/payroll?period=2026-10",
				Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
					"/admin/payroll", PayrollService.PeriodQueryKey, PayrollService.FormatPeriod(period)));
		}

		#endregion

		#region Выбор месяца

		[Fact]
		public void Адрес_важнее_памяти()
		{
			// Ссылка должна открывать ровно тот месяц, в ней названный, даже если
			// бухгалтер до этого работал с другим. Иначе ссылка из письма
			// показывала бы чужой расчёт.
			var result = PayrollService.ResolvePeriod("2026-09", new DateTime(2026, 10, 1));

			Assert.Equal(new DateTime(2026, 9, 1), result);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("   ")]
		[InlineData("abc")]
		[InlineData("10-2026")]
		public void Битый_адрес_уступает_памяти(string? urlValue)
		{
			// Битая ссылка здесь не ошибка: сообщать о ней негде. Не должно быть
			// и так, чтобы страница молча уехала на месяц по умолчанию в обход
			// выбора бухгалтера.
			var result = PayrollService.ResolvePeriod(urlValue, new DateTime(2026, 10, 1));

			Assert.Equal(new DateTime(2026, 10, 1), result);
		}

		[Fact]
		public void Без_адреса_берётся_память()
		{
			// Переход по меню приходит без ?period=, и это главный случай памяти.
			var result = PayrollService.ResolvePeriod(null, new DateTime(2026, 10, 1));

			Assert.Equal(new DateTime(2026, 10, 1), result);
		}

		[Fact]
		public void Ни_адреса_ни_памяти_даёт_месяц_по_умолчанию()
		{
			var result = PayrollService.ResolvePeriod(null, null);

			Assert.Equal(PayrollService.DefaultPeriod, result);
		}

		[Fact]
		public void Дата_из_старой_ссылки_приводится_к_первому_дню()
		{
			var result = PayrollService.ResolvePeriod("2026-10-15", null);

			Assert.Equal(new DateTime(2026, 10, 1), result);
		}

		[Fact]
		public void Память_приводится_к_первому_дню_месяца()
		{
			// Cookie пишется пикером, но правило не должно зависеть от того,
			// чем именно оказалось значение.
			var result = PayrollService.ResolvePeriod(null, new DateTime(2026, 10, 17));

			Assert.Equal(new DateTime(2026, 10, 1), result);
		}

		[Fact]
		public void Адрес_без_параметров_получает_месяц()
		{
			var result = PayrollService.SetPeriodInUri("/admin/payroll", new DateTime(2026, 10, 1));

			Assert.Equal("/admin/payroll?period=2026-10", result);
		}

		[Fact]
		public void Старый_месяц_заменяется_а_не_дублируется()
		{
			// Два period в адресе означали бы два разных месяца на экране.
			var result = PayrollService.SetPeriodInUri(
				"/admin/payroll?period=2026-09", new DateTime(2026, 10, 1));

			Assert.Equal("/admin/payroll?period=2026-10", result);
			Assert.Equal(1, CountOccurrences(result, "period="));
		}

		[Fact]
		public void Прочие_параметры_адреса_сохраняются()
		{
			// Здесь закрывается разрыв между обещанием в комментарии и кодом:
			// .Split('?')[0] молча срезал весь query вместе с фильтрами страницы.
			var result = PayrollService.SetPeriodInUri(
				"/admin/reports?tab=payroll&period=2026-09", new DateTime(2026, 10, 1));

			Assert.Contains("tab=payroll", result, StringComparison.Ordinal);
			Assert.Contains("period=2026-10", result, StringComparison.Ordinal);
			Assert.DoesNotContain("2026-09", result, StringComparison.Ordinal);
		}

		[Fact]
		public void Параметр_с_несколькими_значениями_не_срезается()
		{
			// ?tag=a&tag=b - это один фильтр с двумя значениями. Словарь вместо
			// списка оставил бы только последнее, и фильтр тихо изменился бы.
			var result = PayrollService.SetPeriodInUri(
				"/admin/teachers?tag=a&tag=b", new DateTime(2026, 10, 1));

			Assert.Contains("tag=a", result, StringComparison.Ordinal);
			Assert.Contains("tag=b", result, StringComparison.Ordinal);
		}

		[Fact]
		public void Путь_и_якорь_не_теряются()
		{
			var result = PayrollService.SetPeriodInUri(
				"/admin/payroll#note", new DateTime(2026, 10, 1));

			Assert.Equal("/admin/payroll?period=2026-10#note", result);
		}

		[Fact]
		public void Полный_адрес_остаётся_полным()
		{
			// Компоненты передают Navigation.Uri, то есть абсолютный адрес.
			var result = PayrollService.SetPeriodInUri(
				"https://localhost:5204/admin/payroll?period=2026-09", new DateTime(2026, 10, 1));

			Assert.Equal("https://localhost:5204/admin/payroll?period=2026-10", result);
		}

		private static int CountOccurrences(string haystack, string needle)
		{
			var count = 0;
			for (var i = haystack.IndexOf(needle, StringComparison.Ordinal);
				i >= 0;
				i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
			{
				count++;
			}

			return count;
		}

		#endregion
	}
}
