using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Агрегат посещаемости публичного сайта: сколько раз за день
	/// открыли страницу path. Строка одна на день+путь (upsert),
	/// поэтому данные не растут по просмотрам, а только по
	/// фактически посещаемым адресам.
	/// </summary>
	public class SiteVisit
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public long id { get; set; }

		[Required]
		[Column(TypeName = "DATE")]
		public DateTime visit_date { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(200)")]
		public string path { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "INT")]
		public int hits { get; set; }
	}
}