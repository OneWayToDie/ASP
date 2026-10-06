using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Студентская сдача домашнего задания: ссылка на GitHub и/или файлы.
	/// У каждого студента не больше одной активной сдачи на задание —
	/// повторная сдача заменяет предыдущую (фильтрованный уникальный индекс).
	/// </summary>
	public class HomeworkSubmission
	{
		[Key]
		[Required]
		[Column(TypeName = "BIGINT")]
		public long submission_id { get; set; }

		[Required]
		[Column(TypeName = "BIGINT")]
		public long homework_id { get; set; }

		[Required]
		public int student_id { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? github_url { get; set; }

		[Column(TypeName = "NVARCHAR(1000)")]
		public string? comment { get; set; }

		[Required]
		[Column(TypeName = "DATETIME2")]
		public DateTime submitted_at { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
