using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Text.Json;

public class AcademyAgainContext(DbContextOptions<AcademyAgainContext> options) : DbContext(options)
{
    public DbSet<AcademyAgain.Models.Discipline> Disciplines
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Teacher> Teachers
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Student> Students
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Direction> Directions
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Group> Groups
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Holiday> Holidays
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Salary> Salary
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Schedule> Schedule
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Exam> Exams
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Grade> Grades
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Attendance> Attendance
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.CompleteDiscipline> CompleteDisciplines
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.DependentDiscipline> DependentDisciplines
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.RequiredDiscipline> RequiredDisciplines
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.DisciplinesDirectionsRelation> DisciplinesDirectionsRelation
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.TeachersDisciplinesRelation> TeachersDisciplinesRelation
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.TeachersGroupsRelation> TeachersGroupsRelation
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.DaysOFF> DaysOFF
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.User> Users
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Role> Roles
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Project> Projects
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.CandidateRequest> CandidateRequests
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.News> News
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Semester> Semesters
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SessionRule> SessionRules
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.AdmissionRequest> AdmissionRequests
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.AdCampaign> AdCampaigns
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SeoMeta> SeoMetas
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SiteVisit> SiteVisits
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.MetricSetting> MetricSettings
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Vacancy> Vacancies
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.VacancyApplication> VacancyApplications
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.EmailVerificationCode> EmailVerificationCodes
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SupportChat> SupportChats
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SupportMessage> SupportMessages
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.SupportBan> SupportBans
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.AuditLog> AuditLogs
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.TeacherReview> Reviews
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.PraiseTemplate> PraiseTemplates
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.LessonFeedback> LessonFeedbacks
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.LessonFeedbackTag> LessonFeedbackTags
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.PayrollParty> PayrollParties
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.PayPeriod> PayPeriods
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Course> Courses
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.CourseDiscipline> CourseDisciplines
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.OrgSettings> OrgSettings
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.StudentInvoice> StudentInvoices
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.StudentPayment> StudentPayments
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.BankPayment> BankPayments
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.PayrollCorrection> PayrollCorrections
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.PayrollDebt> PayrollDebts
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.Homework> Homeworks
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.HomeworkSubmission> HomeworkSubmissions
    { get; set; } = default!;
    public DbSet<AcademyAgain.Models.HomeworkFile> HomeworkFiles
    { get; set; } = default!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AcademyAgain.Models.User>()
            .HasIndex(u => u.email)
            .IsUnique()
            .HasFilter("[email] IS NOT NULL");

        modelBuilder.Entity<AcademyAgain.Models.EmailVerificationCode>()
            .HasIndex(c => new { c.email, c.purpose, c.consumed });

        modelBuilder.Entity<AcademyAgain.Models.Attendance>()
            .HasKey(a => new { a.student, a.lesson });
        modelBuilder.Entity<AcademyAgain.Models.CompleteDiscipline>()
            .HasKey(c => new { c.group, c.discipline });
        modelBuilder.Entity<AcademyAgain.Models.DependentDiscipline>()
            .HasKey(d => new { d.discipline, d.dependent_discipline });
        modelBuilder.Entity<AcademyAgain.Models.DisciplinesDirectionsRelation>()
            .HasKey(d => new { d.direction, d.discipline });
        modelBuilder.Entity<AcademyAgain.Models.Exam>()
            .HasKey(e => new { e.student, e.discipline });
        modelBuilder.Entity<AcademyAgain.Models.Grade>()
            .HasKey(g => new { g.student, g.lesson });
        modelBuilder.Entity<AcademyAgain.Models.RequiredDiscipline>()
            .HasKey(r => new { r.discipline, r.required_discipline });
        modelBuilder.Entity<AcademyAgain.Models.TeachersDisciplinesRelation>()
            .HasKey(t => new { t.teacher, t.discipline });
        modelBuilder.Entity<AcademyAgain.Models.TeachersGroupsRelation>()
            .HasKey(t => new { t.teacher, t.group });

        modelBuilder.Entity<AcademyAgain.Models.TeacherReview>()
            .HasIndex(r => new { r.teacher_id, r.student_id })
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.TeacherReview>()
            .HasIndex(r => r.teacher_id);
        modelBuilder.Entity<AcademyAgain.Models.TeacherReview>()
            .HasQueryFilter(r => !r.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.Homework>()
            .HasIndex(h => h.lesson_id);
        modelBuilder.Entity<AcademyAgain.Models.Homework>()
            .HasQueryFilter(h => !h.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.HomeworkSubmission>()
            .HasIndex(s => new { s.homework_id, s.student_id })
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.HomeworkSubmission>()
            .HasIndex(s => s.student_id);
        modelBuilder.Entity<AcademyAgain.Models.HomeworkSubmission>()
            .HasQueryFilter(s => !s.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.HomeworkFile>()
            .HasIndex(f => f.submission_id);
        modelBuilder.Entity<AcademyAgain.Models.HomeworkFile>()
            .HasQueryFilter(f => !f.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.LessonFeedback>()
            .HasIndex(f => new { f.lesson_id, f.student_id })
            .IsUnique();
        modelBuilder.Entity<AcademyAgain.Models.LessonFeedback>()
            .HasIndex(f => f.student_id);

        modelBuilder.Entity<AcademyAgain.Models.LessonFeedbackTag>()
            .HasKey(t => new { t.feedback_id, t.template_id });
        modelBuilder.Entity<AcademyAgain.Models.LessonFeedbackTag>()
            .HasIndex(t => t.template_id);

        modelBuilder.Entity<AcademyAgain.Models.PraiseTemplate>()
            .HasIndex(t => t.category);

        modelBuilder.Entity<AcademyAgain.Models.SupportChat>()
            .HasIndex(c => c.user_id);
        modelBuilder.Entity<AcademyAgain.Models.SupportMessage>()
            .HasIndex(m => m.chat_id);

        modelBuilder.Entity<AcademyAgain.Models.AuditLog>()
            .HasIndex(a => new { a.entity, a.created_at });
        modelBuilder.Entity<AcademyAgain.Models.AuditLog>()
            .HasIndex(a => a.user_id);

        modelBuilder.Entity<AcademyAgain.Models.Student>()
            .HasQueryFilter(s => !s.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.Teacher>()
            .HasQueryFilter(t => !t.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.Schedule>()
            .HasQueryFilter(s => !s.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.Exam>()
            .HasQueryFilter(e => !e.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.Grade>()
            .HasQueryFilter(g => !g.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.CandidateRequest>()
            .HasQueryFilter(c => !c.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.AdmissionRequest>()
            .HasQueryFilter(a => !a.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.AdmissionRequest>()
            .HasIndex(a => a.campaign_id);

        // Рекламные кампании: код уникален среди живых — иначе две кампании
        // перетягивали бы одну и ту же заявку по utm_campaign.
        modelBuilder.Entity<AcademyAgain.Models.AdCampaign>()
            .HasIndex(c => c.code)
            .IsUnique()
            .HasFilter("[code] IS NOT NULL AND [is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.AdCampaign>()
            .HasQueryFilter(c => !c.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.AdCampaign>()
            .ToTable("AdCampaigns", t => t.HasCheckConstraint(
                "CK_AdCampaigns_Status",
                "[status] BETWEEN 0 AND 3"));
        modelBuilder.Entity<AcademyAgain.Models.AdCampaign>()
            .ToTable("AdCampaigns", t => t.HasCheckConstraint(
                "CK_AdCampaigns_Money",
                "[budget] >= 0 AND [spent] >= 0"));

        // Мета страниц: ключ один на страницу.
        modelBuilder.Entity<AcademyAgain.Models.SeoMeta>()
            .HasIndex(s => s.page_key)
            .IsUnique();

        // Посещаемость сайта: одна строка на день+путь — по ней опасные
        // (просмотры одного адреса за день) укладываются в одну запись.
        modelBuilder.Entity<AcademyAgain.Models.SiteVisit>()
            .HasIndex(v => new { v.visit_date, v.path })
            .IsUnique();
        modelBuilder.Entity<AcademyAgain.Models.VacancyApplication>()
            .HasQueryFilter(v => !v.is_deleted);
        modelBuilder.Entity<AcademyAgain.Models.VacancyApplication>()
            .HasIndex(v => new { v.candidate_user_id, v.vacancy_id })
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        // Пожелание по оплате: те же значения, что у PayrollParty.pay_model.
        // schedule_kind: 0 не указан, 1 «2 на 2», 2 «5 на 2», 3 смешанный.
        modelBuilder.Entity<AcademyAgain.Models.VacancyApplication>()
            .ToTable("VacancyApplications", t => t.HasCheckConstraint(
                "CK_VacancyApplications_PayModel",
                "[pay_model] BETWEEN 1 AND 3"));
        modelBuilder.Entity<AcademyAgain.Models.VacancyApplication>()
            .ToTable("VacancyApplications", t => t.HasCheckConstraint(
                "CK_VacancyApplications_ScheduleKind",
                "[schedule_kind] BETWEEN 0 AND 3"));
        modelBuilder.Entity<AcademyAgain.Models.Vacancy>()
            .HasQueryFilter(v => !v.is_deleted);

		// Плательщик выплат: ровно одна ссылка заполнена
		modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
			.ToTable("PayrollParty", t => t.HasCheckConstraint(
				"CK_PayrollParty_ExactlyOneSubject",
				"((CASE WHEN [teacher_id] IS NULL THEN 0 ELSE 1 END) + (CASE WHEN [user_id] IS NULL THEN 0 ELSE 1 END)) = 1"));
		// Модель оплаты задаёт, какие виды начисления допустимы: 1 оклад,
		// 2 почасовая, 3 обе. Без констрейнта в таблицу попадёт 0 или 9, и
		// AccrueAsync решит, что начислять нечего, молча потеряв зарплату.
		modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
			.ToTable("PayrollParty", t => t.HasCheckConstraint(
				"CK_PayrollParty_PayModel",
				"[pay_model] BETWEEN 1 AND 3"));

        modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
            .HasIndex(p => p.teacher_id)
            .IsUnique()
            .HasFilter("[teacher_id] IS NOT NULL AND [is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
            .HasIndex(p => p.user_id)
            .IsUnique()
            .HasFilter("[user_id] IS NOT NULL AND [is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
            .HasIndex(p => p.role_id);
        modelBuilder.Entity<AcademyAgain.Models.PayrollParty>()
            .HasQueryFilter(p => !p.is_deleted);

        // Начисление: не больше одного вида начисления на плательщика в месяц.
        // kind = 0 (перенос из старой учётной записи) из исключения: в старой
        // таблице на преподавателя приходилось по несколько записей без месяца.
        modelBuilder.Entity<AcademyAgain.Models.Salary>()
            .HasIndex(s => new { s.period, s.party_id, s.kind })
            .IsUnique()
            .HasFilter("[is_deleted] = 0 AND [kind] <> 0");
        modelBuilder.Entity<AcademyAgain.Models.Salary>()
            .HasIndex(s => s.party_id);
        modelBuilder.Entity<AcademyAgain.Models.Salary>()
            .HasQueryFilter(s => !s.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.PayPeriod>()
            .HasQueryFilter(p => !p.is_deleted);

        // Факт выплаты: одна запись на плательщика за месяц. Кнопка «Оплатить»
        // в банке гаснет после первого нажатия — и БД не даёт создать вторую
        // запись для того же месяца, даже если обойти интерфейс.
        modelBuilder.Entity<AcademyAgain.Models.BankPayment>()
            .HasIndex(b => new { b.period, b.party_id })
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.BankPayment>()
            .HasIndex(b => b.paid_at);
        modelBuilder.Entity<AcademyAgain.Models.BankPayment>()
            .HasQueryFilter(b => !b.is_deleted);

        // История ручных правок начисления: кто, что, на сколько и зачем.
        modelBuilder.Entity<AcademyAgain.Models.PayrollCorrection>()
            .HasIndex(c => new { c.period, c.party_id });
        modelBuilder.Entity<AcademyAgain.Models.PayrollCorrection>()
            .HasIndex(c => c.created_at);
        modelBuilder.Entity<AcademyAgain.Models.PayrollCorrection>()
            .HasQueryFilter(c => !c.is_deleted);

        // Долг плательщика: удержание из следующих выплат.
        modelBuilder.Entity<AcademyAgain.Models.PayrollDebt>()
            .HasIndex(d => d.party_id);
        modelBuilder.Entity<AcademyAgain.Models.PayrollDebt>()
            .HasQueryFilter(d => !d.is_deleted);

        // Оплата обучения: курс, годовой счёт, платежи.
        modelBuilder.Entity<AcademyAgain.Models.CourseDiscipline>()
            .HasKey(c => new { c.course_id, c.discipline_id });
        modelBuilder.Entity<AcademyAgain.Models.CourseDiscipline>()
            .HasIndex(c => c.discipline_id);
        modelBuilder.Entity<AcademyAgain.Models.CourseDiscipline>()
            .HasQueryFilter(c => !c.is_deleted);

        modelBuilder.Entity<AcademyAgain.Models.Course>()
            .HasIndex(c => c.name)
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.Course>()
            .HasIndex(c => c.direction_id);
        modelBuilder.Entity<AcademyAgain.Models.Course>()
            .HasQueryFilter(c => !c.is_deleted);

        // Реквизиты: одна строка, setting_id = 1.
        modelBuilder.Entity<AcademyAgain.Models.OrgSettings>()
            .ToTable(t => t.HasCheckConstraint(
                "CK_OrgSettings_Singleton",
                "[setting_id] = 1"));

        // Один счёт на курс за год. Без индекса бухгалтер в два клика
        // создаст два счёта и ученик увидит двойной долг.
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .HasIndex(i => new { i.user_id, i.course_id, i.period })
            .IsUnique()
            .HasFilter("[is_deleted] = 0");
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .HasIndex(i => i.user_id);
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .HasIndex(i => i.status);
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .HasQueryFilter(i => !i.is_deleted);
        // В БД только три состояния. «Частично оплачен» вычисляется
        // по сумме платежей и не хранится, иначе статус разойдётся с деньгами.
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .ToTable(t => t.HasCheckConstraint(
                "CK_StudentInvoice_Status",
                "[status] BETWEEN 0 AND 2"));
        modelBuilder.Entity<AcademyAgain.Models.StudentInvoice>()
            .ToTable(t => t.HasCheckConstraint(
                "CK_StudentInvoice_Period",
                "DATEPART(MONTH, [period]) = 1 AND DATEPART(DAY, [period]) = 1"));

        modelBuilder.Entity<AcademyAgain.Models.StudentPayment>()
            .HasIndex(p => p.invoice_id);
        modelBuilder.Entity<AcademyAgain.Models.StudentPayment>()
            .HasQueryFilter(p => !p.is_deleted);
        // Способ оплаты: 1 карта, 2 СБП, 3 наличные, 4 перевод.
        modelBuilder.Entity<AcademyAgain.Models.StudentPayment>()
            .ToTable(t => t.HasCheckConstraint(
                "CK_StudentPayment_Method",
                "[method] BETWEEN 1 AND 4"));
        modelBuilder.Entity<AcademyAgain.Models.StudentPayment>()
            .ToTable(t => t.HasCheckConstraint(
                "CK_StudentPayment_Amount",
                "[amount] > 0"));
    }

    #region Аудит (автоперехват SaveChanges)

    private static readonly HashSet<string> AuditExcludedEntities = new()
    {
        nameof(AcademyAgain.Models.AuditLog),
        nameof(AcademyAgain.Models.SupportChat),
        nameof(AcademyAgain.Models.SupportMessage),
        nameof(AcademyAgain.Models.SupportBan),
        nameof(AcademyAgain.Models.EmailVerificationCode)
    };

    private static readonly HashSet<string> UserSensitiveProperties = new()
    {
        nameof(AcademyAgain.Models.User.role_id),
        nameof(AcademyAgain.Models.User.status),
        nameof(AcademyAgain.Models.User.hire_date),
        nameof(AcademyAgain.Models.User.fire_date),
        nameof(AcademyAgain.Models.User.password_hash)
    };

    private sealed class AuditEntry
    {
        public required string Action;
        public required string Entity;
        public string? EntityId;
        public string? Old;
        public string? New;
        public required EntityEntry Entry;
    }

    private bool _auditSuppressed;

    public override int SaveChanges()
    {
        var entries = BuildAuditEntries();
        var result = base.SaveChanges();
        WriteAuditEntries(entries, ResolveUserIdSync());
        return result;
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var entries = BuildAuditEntries();
        var result = await base.SaveChangesAsync(cancellationToken);
        try
        {
            var userId = await this.GetService<AcademyAgain.Helpers.AuditLogger>().ResolveUserIdAsync();
            await WriteAuditEntriesAsync(entries, userId, cancellationToken);
        }
        catch
        {
            // аудит не должен ломать основную операцию
        }
        return result;
    }

    private List<AuditEntry> BuildAuditEntries()
    {
        if (_auditSuppressed)
        {
            return [];
        }

        var entries = new List<AuditEntry>();
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var entityType = entry.Entity.GetType().Name;
            if (AuditExcludedEntities.Contains(entityType))
            {
                continue;
            }

            if (entityType == nameof(AcademyAgain.Models.User) && entry.State == EntityState.Modified
                && !entry.Properties.Any(p => UserSensitiveProperties.Contains(p.Metadata.Name) && p.IsModified))
            {
                continue;
            }

            var audit = new AuditEntry
            {
                Action = entry.State switch
                {
                    EntityState.Added => "create",
                    EntityState.Modified => "update",
                    _ => "delete"
                },
                Entity = entityType,
                Entry = entry
            };

            if (entry.State == EntityState.Modified)
            {
                audit.Old = Serialize(entry, useCurrent: false);
                audit.New = Serialize(entry, useCurrent: true);
            }
            else if (entry.State == EntityState.Added)
            {
                audit.New = Serialize(entry, useCurrent: true);
            }
            else
            {
                audit.Old = Serialize(entry, useCurrent: false);
            }

            entries.Add(audit);
        }
        return entries;
    }

    private void ResolveEntityIds(List<AuditEntry> entries)
    {
        foreach (var audit in entries)
        {
            var keys = audit.Entry.Properties
                .Where(p => p.Metadata.IsPrimaryKey())
                .Select(p => Convert.ToString(p.CurrentValue, System.Globalization.CultureInfo.InvariantCulture));
            audit.EntityId = string.Join("|", keys);
        }
    }

    private void WriteAuditEntries(List<AuditEntry> entries, int? userId)
    {
        if (entries.Count == 0)
        {
            return;
        }
        ResolveEntityIds(entries);
        _auditSuppressed = true;
        try
        {
            foreach (var audit in entries)
            {
                AuditLogs.Add(new AcademyAgain.Models.AuditLog
                {
                    user_id = userId,
                    action = audit.Action,
                    entity = audit.Entity,
                    entity_id = audit.EntityId,
                    old_value = audit.Old,
                    new_value = audit.New,
                    created_at = DateTime.Now
                });
            }
            base.SaveChanges();
        }
        finally
        {
            _auditSuppressed = false;
        }
    }

    private async Task WriteAuditEntriesAsync(List<AuditEntry> entries, int? userId, CancellationToken ct)
    {
        if (entries.Count == 0)
        {
            return;
        }
        ResolveEntityIds(entries);
        _auditSuppressed = true;
        try
        {
            foreach (var audit in entries)
            {
                AuditLogs.Add(new AcademyAgain.Models.AuditLog
                {
                    user_id = userId,
                    action = audit.Action,
                    entity = audit.Entity,
                    entity_id = audit.EntityId,
                    old_value = audit.Old,
                    new_value = audit.New,
                    created_at = DateTime.Now
                });
            }
            await base.SaveChangesAsync(ct);
        }
        finally
        {
            _auditSuppressed = false;
        }
    }

    private int? ResolveUserIdSync()
    {
        try
        {
            return this.GetService<AcademyAgain.Helpers.AuditLogger>().ResolveUserIdAsync().GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    private static string? Serialize(EntityEntry entry, bool useCurrent)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var prop in entry.Properties)
        {
            if (prop.Metadata.IsPrimaryKey())
            {
                continue;
            }
            var value = useCurrent ? prop.CurrentValue : prop.OriginalValue;
            dict[prop.Metadata.Name] = NormalizeValue(value);
        }
        if (dict.Count == 0)
        {
            return null;
        }
        return JsonSerializer.Serialize(dict);
    }

    private static object? NormalizeValue(object? value) => value switch
    {
        byte[] bytes => $"[bytes:{bytes.Length}]",
        _ => value
    };

    #endregion
}