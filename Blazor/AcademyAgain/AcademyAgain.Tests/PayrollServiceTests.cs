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

		/// <summary>Плательщик-преподаватель: у него есть teacher_id и часы.</summary>
		private async Task<int> TeacherPartyAsync(
			int payModel = PayrollPayModels.Salary,
			decimal? rate = 60_000m,
			decimal? hourlyRate = null,
			DateTime? hireDate = null)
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
				hire_date = hireDate,
				rate = rate,
				hourly_rate = hourlyRate,
				is_deleted = false
			};
			context.PayrollParties.Add(party);
			await context.SaveChangesAsync();
			return party.party_id;
		}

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

		[Fact]
		public async Task Пересчёт_сбрасывает_отметку_о_выплате()
		{
			await db.ResetAsync();
			var partyId = await StaffPartyAsync();
			var payroll = db.Payroll("admin");
			Assert.True((await payroll.AccrueAsync(Period)).Ok);
			Assert.True((await payroll.ApproveAsync(Period, db.Accountant)).Ok);
			Assert.True((await payroll.MarkPaidAsync(Period, partyId)).Ok);
			Assert.True((await payroll.ReopenAsync(Period)).Ok);

			// Сумма изменилась — прежняя выплата больше не подтверждает новую.
			Assert.True((await payroll.UpdatePartyAsync(
				partyId, PayrollPayModels.Salary, 70_000m, null, null)).Ok);
			Assert.True((await payroll.AccrueAsync(Period)).Ok);

			using var context = db.NewContext();
			var row = await context.Salary.AsNoTracking().SingleAsync(s => s.party_id == partyId);
			Assert.False(row.received);
			Assert.Null(row.paid_at);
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
			Assert.True((await payroll.MarkPaidAsync(Period, first)).Ok);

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
	}
}
