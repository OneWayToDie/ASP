using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Состав курса. Связь многие-ко-многим: 25 дисциплин из 37 входят
	/// сразу в несколько направлений, поэтому курс — это набор, а не
	/// одна дисциплина.
	/// </summary>
	public class CourseDiscipline
	{
		[Required]
		[Column(TypeName = "INT")]
		public int course_id { get; set; }

		[Required]
		[Column(TypeName = "SMALLINT")]
		public int discipline_id { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
