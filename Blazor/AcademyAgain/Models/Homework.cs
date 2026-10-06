using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Домашнее задание: создаётся преподавателем к конкретному занятию
	/// в расписании. Удаляется мягким флагом is_deleted.
	/// </summary>
	public class Homework
	{
		[Key]
		[Required]
		[Column(TypeName = "BIGINT")]
		public long homework_id { get; set; }

		[Required]
		[Column(TypeName = "BIGINT")]
		public long lesson_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(200)")]
		public string title { get; set; } = string.Empty;

		[Column(TypeName = "NVARCHAR(2000)")]
		public string? description { get; set; }

		[Column(TypeName = "DATE")]
		public DateTime? due_date { get; set; }

		public int? created_by { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
