using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Файл, приложенный к сдаче домашнего задания.
	/// Содержимое хранится в базе (VARBINARY), скачивается по
	/// endpoint /homework/file/{id}.
	/// </summary>
	public class HomeworkFile
	{
		[Key]
		[Required]
		[Column(TypeName = "BIGINT")]
		public long file_id { get; set; }

		[Required]
		[Column(TypeName = "BIGINT")]
		public long submission_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(260)")]
		public string file_name { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "VARBINARY(MAX)")]
		public byte[] content { get; set; } = Array.Empty<byte>();

		[Required]
		public int size_bytes { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
