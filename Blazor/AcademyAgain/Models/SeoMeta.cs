using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Метаданные страницы для поисковиков. Ключ page_key один для страницы;
	/// заголовок и описание можно править из кабинета маркетолога. Если строки
	/// нет, страница использует значения по умолчанию из SeoSeeder.
	/// </summary>
	public class SeoMeta
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int seo_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(50)")]
		public string page_key { get; set; } = string.Empty;

		[Column(TypeName = "NVARCHAR(200)")]
		public string? title { get; set; }

		[Column(TypeName = "NVARCHAR(400)")]
		public string? description { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? updated_at { get; set; }

		[Column(TypeName = "INT")]
		public int? updated_by { get; set; }
	}
}
