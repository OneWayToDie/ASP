using Microsoft.EntityFrameworkCore;

public class ContosoUniversityContext(DbContextOptions<ContosoUniversityContext> options) : DbContext(options)
{
    public DbSet<ContosoUniversity.Models.Student> Students { get; set; } = default!;
    public DbSet<ContosoUniversity.Models.Course> Courses { get; set; } = default!;
    public DbSet<ContosoUniversity.Models.Enrollment> Enrollments { get; set; } = default!;


	//protected override void OnModelCreating(ModelBuilder modelBuilder)
	//{
	//	// Таблицы созданы миграцией в единственном числе. Без этого
	//	// EF ищет Students/Courses/Enrollments и падает с Invalid object name.
	//	modelBuilder.Entity<ContosoUniversity.Models.Student>().ToTable("Student");
	//	modelBuilder.Entity<ContosoUniversity.Models.Course>().ToTable("Course");
	//	modelBuilder.Entity<ContosoUniversity.Models.Enrollment>().ToTable("Enrollment");
	//}

}
