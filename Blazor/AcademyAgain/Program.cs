using AcademyAgain.Components;
using AcademyAgain.Helpers;
using AcademyAgain.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("AcademyAgainContext") ?? throw new InvalidOperationException("Connection string 'AcademyAgainContext' not found.");

builder.Services.AddDbContextFactory<AcademyAgainContext>(options => options.UseSqlServer(connectionString));

builder.Services.AddQuickGridEntityFrameworkAdapter();
builder.Services.AddSignalR();
builder.Services.AddHttpContextAccessor();

builder.Services.Configure<AcademyAgain.Models.SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.AddScoped<AcademyAgain.Helpers.IEmailSender, AcademyAgain.Helpers.EmailSender>();
builder.Services.AddScoped<AcademyAgain.Helpers.EmailVerificationService>();
builder.Services.AddScoped<AcademyAgain.Services.SessionAdmissionService>();
builder.Services.AddScoped<AcademyAgain.Services.PayrollService>();
builder.Services.AddScoped<AcademyAgain.Services.StudentPaymentService>();
builder.Services.AddScoped<AcademyAgain.Services.VacancyService>();
builder.Services.AddScoped<AcademyAgain.Services.DismissalService>();
builder.Services.AddScoped<AcademyAgain.Services.StudentCardService>();
builder.Services.AddScoped<AcademyAgain.Services.StudyScopeService>();
builder.Services.AddScoped<AcademyAgain.Services.HomeworkService>();
builder.Services.AddScoped<AcademyAgain.Services.ModerationService>();
builder.Services.AddScoped<AcademyAgain.Services.MarketingService>();
builder.Services.AddScoped<AcademyAgain.Helpers.CurrentUser>();
builder.Services.AddScoped<AcademyAgain.Helpers.PayrollPeriodMemory>();
builder.Services.AddScoped<AcademyAgain.Helpers.AuditLogger>();
builder.Services.AddSingleton<AcademyAgain.Helpers.RateLimiter>();

builder.Services.AddDatabaseDeveloperPageExceptionFilter();

// Файлы сдач: до 20 МБ на файл, до 10 файлов в сдаче — лимит тела
// запроса с запасом на multipart-обвязку.
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = 25_000_000);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 25_000_000);

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/403";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            // Отзыв доступа без смены пароля. Cookie хранит роль на 12 часов,
            // поэтому блокировка и увольнение иначе вступали бы в силу только
            // со следующего входа. Один запрос в БД на авторизованный запрос —
            // плата за то, что «Заблокировать» значит «заблокировать сейчас».
            OnValidatePrincipal = async context =>
            {
                var dbFactory = context.HttpContext.RequestServices
                    .GetRequiredService<IDbContextFactory<AcademyAgainContext>>();
                var username = context.Principal?.Identity?.Name;

                if (await AuthStore.IsAccessClosedAsync(dbFactory, username))
                {
                    // RejectPrincipal убирает пользователя из текущего запроса:
                    // [Authorize] увидит анонима и отправит на /login.
                    context.RejectPrincipal();
                }
            }
        };
    });
builder.Services.AddAuthorization(options =>
{
    // ManageData — только админ. Модератор занимается порядком на сайте
    // и ходит через Moderation (контроль пользователей, новости, аудит,
    // корзина, дашборд), а не по справочникам и учебному процессу.
    options.AddPolicy("ManageData", policy => policy.RequireRole("admin"));
    options.AddPolicy("Moderation", policy => policy.RequireRole("admin", "moderator"));
    options.AddPolicy("Recruiting", policy => policy.RequireRole("admin", "employer"));
    options.AddPolicy("EmployerOps", policy => policy.RequireRole("admin", "employer"));
    options.AddPolicy("TeacherLoadAccess", policy => policy.RequireRole("admin", "teacher", "accountant", "employer"));
    options.AddPolicy("Teaching", policy => policy.RequireRole("admin", "teacher"));
    // Окна учебного процесса в режиме просмотра: студент видит свою группу,
    // страницы записи (create/edit/delete) остаются под Teaching.
    options.AddPolicy("StudyProcessView", policy => policy.RequireRole("admin", "teacher", "student"));
    options.AddPolicy("MarketingAccess", policy => policy.RequireRole("admin", "marketing"));
    // Новости — контент, а не порядок на сайте: маркетинг ведёт их вместе
    // с админом и модератором. Остальные Moderation-экраны (контроль
    // пользователей, корзина, аудит) маркетингу не открываются.
    options.AddPolicy("ContentManage", policy => policy.RequireRole("admin", "moderator", "marketing"));
    options.AddPolicy("TutorAccess", policy => policy.RequireRole("admin", "tutor"));
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("admin"));
    options.AddPolicy("SupportOnly", policy => policy.RequireRole("admin", "moderator", "support"));
    options.AddPolicy("PlatformOps", policy => policy.RequireRole("admin", "engineer"));
    options.AddPolicy("Payroll", policy => policy.RequireRole("admin", "accountant", "employer"));
    options.AddPolicy("PayrollMoney", policy => policy.RequireRole("admin", "accountant"));
    options.AddPolicy("AccountantPanel", policy => policy.RequireRole("admin", "accountant"));
    });
builder.Services.AddCascadingAuthenticationState();

// Add services to the container.
builder.Services.AddRazorComponents()
	.AddInteractiveServerComponents();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await using var db = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AcademyAgainContext>>().CreateDbContext();
    await db.Database.MigrateAsync();
    await AuthStore.SeedAsync(db);
    await SupportSeeder.SeedAsync(db);
await DemoAccountsSeeder.SeedAsync(db);
    await PraiseSeeder.SeedAsync(db);
    await CourseSeeder.SeedAsync(db);
    await SeoSeeder.SeedAsync(db);
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error", createScopeForErrors: true);
	// The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
	app.UseHsts();
    app.UseMigrationsEndPoint();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

app.UseVisitTracking();

app.MapStaticAssets();
app.MapGet("/photo/{userId:int}", async (int userId, IDbContextFactory<AcademyAgainContext> dbFactory, HttpContext http) =>
{
    await using var db = await dbFactory.CreateDbContextAsync();
    var user = await db.Users.AsNoTracking()
        .Where(u => u.user_id == userId)
        .Select(u => new { u.photo, u.role_id, u.linked_id })
        .FirstOrDefaultAsync();
    byte[]? bytes = user?.photo is { Length: > 0 } ? user.photo : null;
    if (bytes is null && user?.linked_id is int linkedId)
    {
        if (user.role_id == 3)
        {
            bytes = await db.Students.AsNoTracking()
                .Where(s => s.stud_id == linkedId)
                .Select(s => s.photo)
                .FirstOrDefaultAsync();
        }
        else if (user.role_id == 2)
        {
            bytes = await db.Teachers.AsNoTracking()
                .Where(t => t.teacher_id == linkedId)
                .Select(t => t.photo)
                .FirstOrDefaultAsync();
        }
    }
    var mime = bytes is { Length: > 0 } ? Photo.Mime(bytes) : null;
    if (mime is null)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "public, max-age=3600";
    return Results.Bytes(bytes!, mime, lastModified: null, entityTag: null, enableRangeProcessing: false);
});
app.MapHub<AcademyAgain.Components.Support.ChatHub>("/chatHub");
// Карта сайта для поисковиков: статические страницы плюс опубликованные
// новости и преподаватели. Вакансии — списком: адреса откликов в карте
// не нужны, это действия, а не страницы для индексации.
app.MapGet("/sitemap.xml", async (HttpContext http, IDbContextFactory<AcademyAgainContext> dbFactory) =>
{
    await using var db = await dbFactory.CreateDbContextAsync();
    var baseUrl = $"{http.Request.Scheme}://{http.Request.Host}";

    var urls = new List<string>
    {
        "/", "/about", "/admission", "/applicants", "/contacts",
        "/news", "/teachers/catalog", "/vacancies"
    };
    urls.AddRange((await db.News.AsNoTracking()
            .Where(n => n.is_published)
            .Select(n => n.news_id)
            .ToListAsync())
        .Select(id => $"/news/{id}"));
    urls.AddRange((await db.Teachers.AsNoTracking()
            .Select(t => t.teacher_id)
            .ToListAsync())
        .Select(id => $"/teachers/card/{id}"));

    var sb = new System.Text.StringBuilder();
    sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
    sb.Append("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
    foreach (var url in urls)
    {
        sb.Append("  <url><loc>")
            .Append(System.Security.SecurityElement.Escape($"{baseUrl}{url}"))
            .Append("</loc></url>\n");
    }
    sb.Append("</urlset>");
    return Results.Text(sb.ToString(), "application/xml", System.Text.Encoding.UTF8);
});
// Скачивание файлов сдачи домашнего задания. Доступ проверяет сервис:
// преподавателю — любой файл, студенту — только из собственной сдачи.
app.MapGet("/homework/file/{fileId:long}", async (long fileId, AcademyAgain.Services.HomeworkService homeworks, HttpContext http) =>
{
    var file = await homeworks.GetFileAsync(fileId);
    if (file is null)
    {
        return Results.NotFound();
    }
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(file.content, "application/octet-stream", file.file_name);
}).RequireAuthorization();
app.MapRazorComponents<App>()
	.AddInteractiveServerRenderMode();

app.Run();
