using System.Data;
using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.EntityFrameworkCore;

namespace AcademyAgain.Services
{
	/// <summary>Счёт в списке: с привязанными именами и посчитанным долгом.</summary>
	public sealed record StudentInvoiceRow(
		int InvoiceId,
		int UserId,
		string StudentName,
		int CourseId,
		string CourseName,
		string DirectionName,
		DateTime Period,
		decimal Amount,
		decimal Paid,
		decimal Debt,
		int Status,
		string StateLabel,
		string StateBadge,
		DateTime CreatedAt,
		IReadOnlyList<StudentPaymentRow> Payments);

	/// <summary>Платёж по счёту.</summary>
	public sealed record StudentPaymentRow(
		int PaymentId,
		DateTime PaidAt,
		decimal Amount,
		int Method,
		string MethodLabel,
		string? ReceiptNo);

	/// <summary>Курс с составом и суммой часов — для раздела «Курсы и цены».</summary>
	public sealed record CourseRow(
		int CourseId,
		string Name,
		int DirectionId,
		string DirectionName,
		decimal Price,
		int Hours,
		int InvoicesCount,
		IReadOnlyList<CourseDisciplineRow> Disciplines);

	public sealed record CourseDisciplineRow(int DisciplineId, string Name, int Lessons);

	/// <summary>Сводка по счетам за год: плитки вверху страницы.</summary>
	public sealed record StudentInvoiceSummary(
		int Year,
		int InvoicesCount,
		decimal TotalAmount,
		decimal TotalPaid,
		decimal TotalDebt,
		int PartiallyPaidCount);

	/// <summary>Курс для выпадающих списков.</summary>
	public sealed record CourseOption(int CourseId, string Name, decimal Price);

	/// <summary>Студент для выпадающего списка плательщиков (роль 3).</summary>
	public sealed record StudentOption(int UserId, string Name);

	/// <summary>Реквизиты организации.</summary>
	public sealed record OrgSettingsModel(
		string? Inn,
		string? Kpp,
		string? Ogrn,
		string? BankName,
		string? Account,
		string? Bik,
		string? Address,
		string? Email,
		string? Phone);

	/// <summary>
	/// Оплата обучения: годовой счёт за курс, платежи и долг.
	///
	/// Частичной оплаты в статусе нет — она считается по сумме платежей.
	/// Хранить её в status пришлось бы переключать вручную при каждом
	/// платеже, и статус рано или поздно разошёлся бы с деньгами.
	///
	/// Правка справочников (курсы, цены, состав, реквизиты) — только для
	/// admin и работодателя. Проверка в сервисе, а не в разметке: иначе
	/// бухгалтер вызовет метод напрямую и испортит справочник.
	/// </summary>
	public class StudentPaymentService(
		IDbContextFactory<AcademyAgainContext> dbFactory,
		AuditLogger audit,
		CurrentUser currentUser)
	{
		/// <summary>Роли, которым положено править цены, состав и реквизиты.</summary>
		public static readonly int[] MasterDataRoles = [1, 12];

		/// <summary>
		/// Кто имеет право двигать деньги: выставить счёт, принять оплату,
		/// отменить счёт. Ровно те же люди, что и в PayrollService.
		///
		/// Проверка живёт здесь, а не только в политике страницы. Политика
		/// Payroll отпускает модератора и работодателя - им ведомость по
		/// зарплате нужна целиком, - но выставлять счёт и принимать чужие
		/// деньги они не должны. Обойти проверку страницы можно прямым
		/// вызовом сервиса, а страница не единственная точка входа.
		///
		/// Роли числами, а не именами: так уже сделано в MasterDataRoles, и
		/// заводить в проекте третий способ проверки прав не нужно.
		/// </summary>
		public static readonly int[] MoneyRoles = [1, 8];

		/// <summary>Роль плательщика — студент.</summary>
		public const int StudentRoleId = 3;

		#region Курсы и цены

		public async Task<List<CourseRow>> GetCoursesAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();

			var courses = await db.Courses.AsNoTracking()
				.OrderBy(c => c.name)
				.ToListAsync();

			var directions = await db.Directions.AsNoTracking()
				.ToDictionaryAsync(d => d.direction_id, d => d.direction_name ?? string.Empty);

			var links = await db.CourseDisciplines.AsNoTracking()
				.ToListAsync();

			var disciplines = await db.Disciplines.AsNoTracking()
				.ToDictionaryAsync(d => d.discipline_id, d => d);

			var invoicesByCourse = await db.StudentInvoices.AsNoTracking()
				.GroupBy(i => i.course_id)
				.Select(g => new { CourseId = g.Key, Count = g.Count() })
				.ToDictionaryAsync(x => x.CourseId, x => x.Count);

			var rows = new List<CourseRow>(courses.Count);
			foreach (var course in courses)
			{
				var ids = links
					.Where(l => l.course_id == course.course_id)
					.Select(l => l.discipline_id)
					.ToArray();

				var items = new List<CourseDisciplineRow>(ids.Length);
				var hours = 0;
				foreach (var id in ids)
				{
					if (disciplines.TryGetValue(id, out var discipline))
					{
						hours += discipline.number_of_lessons;
						items.Add(new CourseDisciplineRow(
							id, discipline.discipline_name ?? string.Empty, discipline.number_of_lessons));
					}
				}

				rows.Add(new CourseRow(
					course.course_id,
					course.name,
					course.direction_id,
					directions.TryGetValue(course.direction_id, out var dirName) ? dirName : string.Empty,
					course.price,
					hours,
					invoicesByCourse.GetValueOrDefault(course.course_id),
					items.OrderBy(i => i.Name).ToList()));
			}

			return rows;
		}

		public async Task<List<CourseOption>> GetCourseOptionsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			return await db.Courses.AsNoTracking()
				.OrderBy(c => c.name)
				.Select(c => new CourseOption(c.course_id, c.name, c.price))
				.ToListAsync();
		}

		/// <summary>
		/// Правка цены и названия курса. Только admin и работодатель.
		/// Уже выставленные счёты не меняются: в них лежит снимок цены.
		/// </summary>
		public async Task<PayrollResult> UpdateCourseAsync(
			int actorId, int courseId, string name, decimal price)
		{
			name = (name ?? string.Empty).Trim();
			if (name.Length == 0)
			{
				return PayrollResult.Fail("Название курса не может быть пустым.");
			}
			if (price < 0m)
			{
				return PayrollResult.Fail("Цена не может быть отрицательной.");
			}

			if (!await CanEditMasterDataAsync(actorId))
			{
				return PayrollResult.Fail("Менять цены и состав курсов может только администратор или работодатель.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			var course = await db.Courses.FirstOrDefaultAsync(c => c.course_id == courseId);
			if (course is null)
			{
				return PayrollResult.Fail("Курс не найден.");
			}

			var oldName = course.name;
			var oldPrice = course.price;
			if (oldName == name && oldPrice == price)
			{
				return PayrollResult.Success("Изменений нет.");
			}

			course.name = name;
			course.price = price;
			await db.SaveChangesAsync();
			await audit.LogAsync(db, actorId, "course.update", "Courses", courseId.ToString(),
				oldValue: $"«{oldName}» {oldPrice:N2}",
				newValue: $"«{name}» {price:N2}");
			await db.SaveChangesAsync();

			return PayrollResult.Success($"Курс «{name}» сохранён. Ранее выставленные счёты сохранили прежнюю сумму.");
		}

		/// <summary>
		/// Правка состава курса. Только admin и работодатель. Старые связи
		/// не удаляются, а помечаются is_deleted: иначе потеряется история
		/// того, что входило в курс на момент выставления счёта.
		/// </summary>
		public async Task<PayrollResult> UpdateCourseDisciplinesAsync(
			int actorId, int courseId, IReadOnlyList<int> disciplineIds)
		{
			if (!await CanEditMasterDataAsync(actorId))
			{
				return PayrollResult.Fail("Менять цены и состав курсов может только администратор или работодатель.");
			}

			var wanted = disciplineIds.Distinct().OrderBy(id => id).ToArray();

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			if (!await db.Courses.AnyAsync(c => c.course_id == courseId))
			{
				return PayrollResult.Fail("Курс не найден.");
			}

			var known = await db.Disciplines.AsNoTracking()
				.Where(d => wanted.Contains(d.discipline_id))
				.Select(d => d.discipline_id)
				.ToArrayAsync();
			if (known.Length != wanted.Length)
			{
				return PayrollResult.Fail("В составе есть дисциплина, которой нет в базе.");
			}

			// Без IgnoreQueryFilters мягко удалённые связи не видны, и возврат
			// дисциплины в состав падал бы на дубликате составного ключа.
			var current = await db.CourseDisciplines.IgnoreQueryFilters()
				.Where(l => l.course_id == courseId)
				.ToListAsync();

			var currentActive = current.Where(l => !l.is_deleted).Select(l => l.discipline_id).ToArray();

			foreach (var link in current.Where(l => !l.is_deleted && !wanted.Contains(l.discipline_id)))
			{
				link.is_deleted = true;
			}
			foreach (var id in wanted.Where(id => !currentActive.Contains(id)))
			{
				var revived = current.FirstOrDefault(l => l.discipline_id == id);
				if (revived is not null)
				{
					revived.is_deleted = false;
				}
				else
				{
					db.CourseDisciplines.Add(new CourseDiscipline
					{
						course_id = courseId,
						discipline_id = id,
						is_deleted = false
					});
				}
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, actorId, "course.disciplines.update", "CourseDisciplines", courseId.ToString(),
				oldValue: string.Join(", ", currentActive),
				newValue: string.Join(", ", wanted));
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success("Состав курса сохранён.");
		}

		#endregion

		#region Реквизиты

		public async Task<OrgSettingsModel> GetOrgSettingsAsync()
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var row = await db.OrgSettings.AsNoTracking()
				.FirstOrDefaultAsync(s => s.setting_id == OrgSettings.SingletonId);
			return new OrgSettingsModel(
				row?.inn, row?.kpp, row?.ogrn, row?.bank_name, row?.account,
				row?.bik, row?.address, row?.email, row?.phone);
		}

		/// <summary>Правка реквизитов. Только admin и работодатель.</summary>
		public async Task<PayrollResult> UpdateOrgSettingsAsync(int actorId, OrgSettingsModel draft)
		{
			if (!await CanEditMasterDataAsync(actorId))
			{
				return PayrollResult.Fail("Менять реквизиты может только администратор или работодатель.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var row = await db.OrgSettings.FirstOrDefaultAsync(s => s.setting_id == OrgSettings.SingletonId);
			var before = row is null
				? string.Empty
				: Describe(row);

			if (row is null)
			{
				row = new OrgSettings { setting_id = OrgSettings.SingletonId };
				db.OrgSettings.Add(row);
			}

			row.inn = Clean(draft.Inn);
			row.kpp = Clean(draft.Kpp);
			row.ogrn = Clean(draft.Ogrn);
			row.bank_name = Clean(draft.BankName);
			row.account = Clean(draft.Account);
			row.bik = Clean(draft.Bik);
			row.address = Clean(draft.Address);
			row.email = Clean(draft.Email);
			row.phone = Clean(draft.Phone);

			var after = Describe(row);
			if (before == after)
			{
				return PayrollResult.Success("Изменений нет.");
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, actorId, "orgsettings.update", "OrgSettings",
				OrgSettings.SingletonId.ToString(), oldValue: before, newValue: after);
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success("Реквизиты сохранены.");
		}

		private static string? Clean(string? value)
			=> string.IsNullOrWhiteSpace(value) ? null : value.Trim();

		private static string Describe(OrgSettings row)
			=> $"ИНН {row.inn ?? "—"}, КПП {row.kpp ?? "—"}, ОГРН {row.ogrn ?? "—"}, банк {row.bank_name ?? "—"}, счёт {row.account ?? "—"}, БИК {row.bik ?? "—"}, адрес {row.address ?? "—"}, почта {row.email ?? "—"}, телефон {row.phone ?? "—"}";

		#endregion

		#region Счета

		public async Task<List<StudentInvoiceRow>> GetInvoicesAsync(
			int? year, string? search = null, int? stateFilter = null)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			return await BuildInvoicesAsync(db, year, search, stateFilter);
		}

		public async Task<StudentInvoiceSummary> GetSummaryAsync(int? year)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var rows = await BuildInvoicesAsync(db, year, null, null);

			// Аннулированный счёт не выставлялся и не создаёт долга, поэтому
			// в суммы он не входит — хотя в списке остаётся видимым.
			var live = rows.Where(r => r.Status != StudentInvoice.StatusCancelled).ToList();

			return new StudentInvoiceSummary(
				year ?? rows.Select(r => r.Period.Year).DefaultIfEmpty(DateTime.Today.Year).Max(),
				live.Count,
				live.Sum(r => r.Amount),
				live.Sum(r => r.Paid),
				live.Sum(r => r.Debt),
				live.Count(r => r.Paid > 0m && r.Paid < r.Amount));
		}

		private static async Task<List<StudentInvoiceRow>> BuildInvoicesAsync(
			AcademyAgainContext db, int? year, string? search, int? stateFilter)
		{
			var query = db.StudentInvoices.AsNoTracking().AsQueryable();

			if (year is int y)
			{
				var from = StudentInvoice.YearStart(y);
			 query = query.Where(i => i.period == from);
			}
			if (!string.IsNullOrWhiteSpace(search))
			{
				var term = search.Trim();
				var matchedStudents = db.Users.AsNoTracking()
					.Where(u => u.last_name.Contains(term) || u.first_name.Contains(term)
                        || (u.middle_name != null && u.middle_name.Contains(term)))
					.Select(u => u.user_id);
				var matchedCourses = db.Courses.AsNoTracking()
					.Where(c => c.name.Contains(term))
					.Select(c => c.course_id);
				query = query.Where(i => matchedStudents.Contains(i.user_id) || matchedCourses.Contains(i.course_id));
			}

			var invoices = await query.OrderByDescending(i => i.period).ThenByDescending(i => i.invoice_id)
				.ToListAsync();
			if (invoices.Count == 0)
			{
				return [];
			}

			var invoiceIds = invoices.Select(i => i.invoice_id).ToArray();

			var payments = await db.StudentPayments.AsNoTracking()
				.Where(p => invoiceIds.Contains(p.invoice_id))
				.OrderBy(p => p.paid_at)
				.ToListAsync();
			var paidByInvoice = payments
				.GroupBy(p => p.invoice_id)
				.ToDictionary(g => g.Key, g => g.Sum(p => p.amount));
			var paymentsByInvoice = payments
				.GroupBy(p => p.invoice_id)
				.ToDictionary(g => g.Key, g => g.ToList());

			var userIds = invoices.Select(i => i.user_id).Distinct().ToArray();
			var courseIds = invoices.Select(i => i.course_id).Distinct().ToArray();

			var users = await db.Users.AsNoTracking()
				.Where(u => userIds.Contains(u.user_id))
				.ToDictionaryAsync(u => u.user_id, u => u);
			var courses = await db.Courses.AsNoTracking()
				.Where(c => courseIds.Contains(c.course_id))
				.ToDictionaryAsync(c => c.course_id, c => c);
			var directionIds = courses.Values.Select(c => c.direction_id).Distinct().ToArray();
			var directions = await db.Directions.AsNoTracking()
				.Where(d => directionIds.Contains(d.direction_id))
				.ToDictionaryAsync(d => d.direction_id, d => d.direction_name ?? string.Empty);

			var rows = new List<StudentInvoiceRow>(invoices.Count);
			foreach (var invoice in invoices)
			{
				var paid = paidByInvoice.GetValueOrDefault(invoice.invoice_id, 0m);
				var items = paymentsByInvoice.TryGetValue(invoice.invoice_id, out var list)
					? list.Select(p => new StudentPaymentRow(
						p.payment_id, p.paid_at, p.amount, p.method, PaymentMethods.LabelFor(p.method), p.receipt_no)).ToList()
					: new List<StudentPaymentRow>();

				rows.Add(new StudentInvoiceRow(
					invoice.invoice_id,
					invoice.user_id,
					users.TryGetValue(invoice.user_id, out var user) ? UserName(user) : $"Пользователь {invoice.user_id}",
					invoice.course_id,
					courses.TryGetValue(invoice.course_id, out var course) ? course.name : $"Курс {invoice.course_id}",
					courses.TryGetValue(invoice.course_id, out var c2) && directions.TryGetValue(c2.direction_id, out var dirName)
						? dirName
						: string.Empty,
					invoice.period,
					invoice.amount,
					paid,
					Math.Max(0m, invoice.amount - paid),
					invoice.status,
					StateLabel(invoice.status, paid, invoice.amount),
					StateBadge(invoice.status, paid, invoice.amount),
					invoice.created_at,
					items));
			}

			if (stateFilter is int sf)
			{
				rows = rows.Where(r => MatchesState(r, sf)).ToList();
			}

			return rows;
		}

		/// <summary>
		/// Состояние счёта. В БД только new/paid/cancelled, «частично
		/// оплачен» вычисляется: оплачено больше нуля, но меньше суммы.
		/// </summary>
		public static string StateLabel(int status, decimal paid, decimal amount) => status switch
		{
			StudentInvoice.StatusCancelled => "аннулирован",
			_ => paid <= 0m ? "не оплачен"
				: paid < amount ? "частично оплачен"
				: "оплачен"
		};

		public static string StateBadge(int status, decimal paid, decimal amount) => status switch
		{
			StudentInvoice.StatusCancelled => "text-bg-secondary",
			_ => paid <= 0m ? "text-bg-danger"
				: paid < amount ? "text-bg-warning"
				: "text-bg-success"
		};

		/// <summary>Фильтр состояния из UI: 0 не оплачен, 1 частично, 2 оплачен, 3 аннулирован.</summary>
		private static bool MatchesState(StudentInvoiceRow row, int filter) => filter switch
		{
			0 => row.Status != StudentInvoice.StatusCancelled && row.Paid <= 0m,
			1 => row.Status != StudentInvoice.StatusCancelled && row.Paid > 0m && row.Paid < row.Amount,
			2 => row.Status == StudentInvoice.StatusPaid,
			3 => row.Status == StudentInvoice.StatusCancelled,
			_ => true
		};

		public async Task<decimal> GetPaidAsync(int invoiceId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			return await PaidInDbAsync(db, invoiceId);
		}

		public async Task<decimal> GetDebtAsync(int invoiceId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var invoice = await db.StudentInvoices.AsNoTracking()
				.FirstOrDefaultAsync(i => i.invoice_id == invoiceId);
			if (invoice is null)
			{
				return 0m;
			}
			return Math.Max(0m, invoice.amount - await PaidInDbAsync(db, invoiceId));
		}

		private static Task<decimal> PaidInDbAsync(AcademyAgainContext db, int invoiceId)
			=> db.StudentPayments.AsNoTracking()
				.Where(p => p.invoice_id == invoiceId)
				.SumAsync(p => p.amount);

		/// <summary>
		/// Создание счёта. amount — снимок Course.price на момент вызова,
		/// поэтому позже изменённая цена курса этот счёт не тронет.
		/// Повтор за тот же курс и год отклоняется уникальным индексом.
		/// </summary>
		public async Task<PayrollResult> CreateInvoiceAsync(int actorId, int userId, int courseId, int year)
		{
			if (await CheckMoneyRoleAsync(actorId) is { } denied)
			{
				return PayrollResult.Fail(denied);
			}

			if (year < 2000 || year > 2100)
			{
				return PayrollResult.Fail("Год выбран неверно.");
			}

			var period = StudentInvoice.YearStart(year);

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var payer = await db.Users.AsNoTracking()
				.Where(u => u.user_id == userId)
				.Select(u => new { u.user_id, u.role_id, u.last_name, u.first_name })
				.FirstOrDefaultAsync();
			if (payer is null)
			{
				return PayrollResult.Fail("Плательщик не найден.");
			}
			if (payer.role_id != StudentRoleId)
			{
				return PayrollResult.Fail("Счёт выставляется только студенту.");
			}

			var course = await db.Courses.AsNoTracking()
				.Where(c => c.course_id == courseId)
				.Select(c => new { c.course_id, c.name, c.price })
				.FirstOrDefaultAsync();
			if (course is null)
			{
				return PayrollResult.Fail("Курс не найден.");
			}

			if (await db.StudentInvoices.AnyAsync(i =>
					i.user_id == userId && i.course_id == courseId && i.period == period))
			{
				return PayrollResult.Fail($"Счёт за {year} год по курсу «{course.name}» уже выставлен.");
			}

			var invoice = new StudentInvoice
			{
				user_id = userId,
				course_id = courseId,
				amount = course.price,
				period = period,
				status = StudentInvoice.StatusNew,
				created_at = DateTime.Now,
				is_deleted = false
			};
			db.StudentInvoices.Add(invoice);
			await db.SaveChangesAsync();

			await audit.LogAsync(db, actorId, "student.invoice.create", "StudentInvoices", invoice.invoice_id.ToString(),
				newValue: $"студент {userId}, курс «{course.name}», {year}, {course.price:N2}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success($"Счёт на {course.price:N2} ₽ за {year} год выставлен.");
		}

		/// <summary>
		/// Приём оплаты. Переплата запрещена: возврат оформляется
		/// отдельной операцией позже, а отрицательный платёж в этой
		/// таблице означал бы, что «оплачено» считается двумя способами.
		/// </summary>
		public async Task<PayrollResult> AddPaymentAsync(
			int actorId, int invoiceId, decimal amount, int method, string? receiptNo, DateTime? paidAt)
		{
			if (await CheckMoneyRoleAsync(actorId) is { } denied)
			{
				return PayrollResult.Fail(denied);
			}

			if (amount <= 0m)
			{
				return PayrollResult.Fail("Сумма должна быть больше нуля.");
			}
			if (!PaymentMethods.IsKnown(method))
			{
				return PayrollResult.Fail("Неизвестный способ оплаты.");
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var invoice = await db.StudentInvoices.FirstOrDefaultAsync(i => i.invoice_id == invoiceId);
			if (invoice is null)
			{
				return PayrollResult.Fail("Счёт не найден.");
			}
			if (invoice.status == StudentInvoice.StatusCancelled)
			{
				return PayrollResult.Fail("Счёт аннулирован, оплату принять нельзя.");
			}

			var paid = await db.StudentPayments
				.Where(p => p.invoice_id == invoiceId)
				.SumAsync(p => p.amount);
			var debt = invoice.amount - paid;

			if (debt <= 0m)
			{
				return PayrollResult.Fail("По счёту долга нет: он уже оплачен полностью.");
			}
			if (amount > debt)
			{
				return PayrollResult.Fail(
					$"Сумма больше долга. Осталось оплатить {debt:N2} ₽, переплата не принимается.");
			}

			var when = paidAt ?? DateTime.Now;

			var payment = new StudentPayment
			{
				invoice_id = invoiceId,
				paid_at = when,
				amount = amount,
				method = method,
				receipt_no = string.IsNullOrWhiteSpace(receiptNo) ? null : receiptNo.Trim(),
				is_deleted = false
			};
			db.StudentPayments.Add(payment);

			var total = paid + amount;
			if (total >= invoice.amount)
			{
				invoice.status = StudentInvoice.StatusPaid;
			}

			await db.SaveChangesAsync();
			await audit.LogAsync(db, actorId, "student.payment.create", "StudentPayments", payment.payment_id.ToString(),
				newValue: $"счёт {invoiceId}, {amount:N2}, {PaymentMethods.LabelFor(method)}, квитанция {payment.receipt_no ?? "—"}, {when:dd.MM.yyyy HH:mm}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			var left = Math.Max(0m, invoice.amount - total);
			return left <= 0m
				? PayrollResult.Success($"Оплата {amount:N2} ₽ принята. Счёт оплачен полностью.")
				: PayrollResult.Success($"Оплата {amount:N2} ₽ принята. Осталось {left:N2} ₽.");
		}

		/// <summary>
		/// Отмена счёта. По счёту с платежами отмена запрещена: деньги
		/// уже пришли, и «аннулировать» такой счёт — значит стереть
		/// историю оплаты.
		/// </summary>
		public async Task<PayrollResult> CancelInvoiceAsync(int actorId, int invoiceId)
		{
			if (await CheckMoneyRoleAsync(actorId) is { } denied)
			{
				return PayrollResult.Fail(denied);
			}

			await using var db = await dbFactory.CreateDbContextAsync();
			await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

			var invoice = await db.StudentInvoices.FirstOrDefaultAsync(i => i.invoice_id == invoiceId);
			if (invoice is null)
			{
				return PayrollResult.Fail("Счёт не найден.");
			}
			if (invoice.status == StudentInvoice.StatusCancelled)
			{
				return PayrollResult.Fail("Счёт уже аннулирован.");
			}

			if (await db.StudentPayments.AnyAsync(p => p.invoice_id == invoiceId))
			{
				return PayrollResult.Fail("По счёту есть оплаты. Такой счёт отменить нельзя.");
			}

			invoice.status = StudentInvoice.StatusCancelled;
			await db.SaveChangesAsync();
			await audit.LogAsync(db, actorId, "student.invoice.cancel", "StudentInvoices", invoiceId.ToString(),
				oldValue: $"status {StudentInvoice.StatusNew}",
				newValue: $"status {StudentInvoice.StatusCancelled}, сумма {invoice.amount:N2}");
			await db.SaveChangesAsync();
			await tx.CommitAsync();

			return PayrollResult.Success("Счёт аннулирован.");
		}

		/// <summary>Общий долг за год — для сводки в кабинете бухгалтера.</summary>
		public async Task<decimal> GetTotalDebtAsync(int? year)
		{
			var rows = await GetInvoicesAsync(year);
			return rows.Where(r => r.Status != StudentInvoice.StatusCancelled).Sum(r => r.Debt);
		}

		/// <summary>Топ должников по счетам за год.</summary>
		public async Task<List<(string StudentName, decimal Debt, int InvoicesCount)>> GetTopDebtorsAsync(
			int? year, int take = 10)
		{
			var rows = await GetInvoicesAsync(year);
			return rows
				.Where(r => r.Status != StudentInvoice.StatusCancelled && r.Debt > 0m)
				.GroupBy(r => r.StudentName)
				.Select(g => (g.Key, Debt: g.Sum(r => r.Debt), InvoicesCount: g.Count()))
				.OrderByDescending(x => x.Debt)
				.Take(take)
				.ToList();
		}

		#endregion

		#region Студенты и права

		/// <summary>Студенты с аккаунтом (роль 3) для выпадающего списка плательщиков.</summary>
		public async Task<List<StudentOption>> GetStudentsAsync(string? search = null)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var query = db.Users.AsNoTracking()
				.Where(u => u.role_id == StudentRoleId);

			if (!string.IsNullOrWhiteSpace(search))
			{
				var term = search.Trim();
				query = query.Where(u => u.last_name.Contains(term) || u.first_name.Contains(term)
                    || (u.middle_name != null && u.middle_name.Contains(term)));
			}

			return await query.OrderBy(u => u.last_name).ThenBy(u => u.first_name)
				.Select(u => new StudentOption(u.user_id,
					u.last_name + " " + u.first_name + (u.middle_name == null ? "" : " " + u.middle_name)))
				.ToListAsync();
		}

		/// <summary>
		/// Право править справочники. Проверяется по роли пользователя в БД,
		/// а не по разметке страницы.
		/// </summary>
		public async Task<bool> CanEditMasterDataAsync(int actorId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var roleId = await db.Users.AsNoTracking()
				.Where(u => u.user_id == actorId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			return roleId is int role && MasterDataRoles.Contains(role);
		}

		public async Task<bool> CanEditMasterDataAsync()
		{
			var actorId = await currentUser.GetIdAsync();
			return actorId is int id && await CanEditMasterDataAsync(id);
		}

		/// <summary>
		/// Текст отказа для операции с деньгами или null, если роль подходит.
		///
		/// Вызывается до открытия транзакции, а не внутри: иначе право
		/// проверяется под Serializable, которая держит блокировки таблицы.
		/// </summary>
		private async Task<string?> CheckMoneyRoleAsync(int actorId)
		{
			if (!await CanAcceptPaymentsAsync(actorId))
			{
				return "Принимать оплату и выставлять счета может только администратор или бухгалтер.";
			}

			return null;
		}

		/// <summary>
		/// Право принимать оплату и выставлять счета. Роль читается из БД,
		/// а не из разметки страницы: кнопки можно скрыть, обойти можно.
		/// </summary>
		public async Task<bool> CanAcceptPaymentsAsync(int actorId)
		{
			await using var db = await dbFactory.CreateDbContextAsync();
			var roleId = await db.Users.AsNoTracking()
				.Where(u => u.user_id == actorId)
				.Select(u => (int?)u.role_id)
				.FirstOrDefaultAsync();
			return roleId is int role && MoneyRoles.Contains(role);
		}

		/// <summary>То же без параметра - для экранов, которые знают себя до нажатия.</summary>
		public async Task<bool> CanAcceptPaymentsAsync()
		{
			var actorId = await currentUser.GetIdAsync();
			return actorId is int id && await CanAcceptPaymentsAsync(id);
		}

		private static string UserName(AcademyAgain.Models.User user)
			=> (user.last_name + " " + user.first_name).Trim();

		#endregion
	}
}
