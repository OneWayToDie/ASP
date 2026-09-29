using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AcademyAgain
{
	/// <summary>
	/// Контекст только для времени разработки: <c>dotnet ef migrations add</c>
	/// иначе поднимает Program.cs целиком, а тот на старте накатывает миграции
	/// и сидит справочники — то есть каждая команда EF била бы по рабочей базе.
	/// Здесь EF берёт только модель, подключение не открывается.
	/// </summary>
	public sealed class AcademyAgainContextFactory : IDesignTimeDbContextFactory<AcademyAgainContext>
	{
		public AcademyAgainContext CreateDbContext(string[] args)
		{
			var options = new DbContextOptionsBuilder<AcademyAgainContext>()
				.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=AcademyAgain_DesignTime;"
					+ "Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False")
				.Options;
			return new AcademyAgainContext(options);
		}
	}
}
