using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Курс — годовая программа обучения. Студент покупает курс, а не
	/// отдельные дисциплины, поэтому счёт выставляется за курс (4Д.1).
	/// Цена одна на курс, истории цен нет: при действующем счёте её
	/// менять нельзя, потому что в счёте лежит снимок.
	/// </summary>
	public class Course
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int course_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(200)")]
		public string name { get; set; } = string.Empty;

		/// <summary>Направление. TINYINT, как у Directions.direction_id.</summary>
		[Required]
		[Column(TypeName = "TINYINT")]
		public int direction_id { get; set; }

		/// <summary>Цена за год обучения. Правят admin и работодатель.</summary>
		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal price { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
