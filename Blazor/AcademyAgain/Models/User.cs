using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	public class User
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int user_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(50)")]
		public string username { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "NVARCHAR(200)")]
		public string password_hash { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "TINYINT")]
		public int role_id { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(50)")]
		public string last_name { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "NVARCHAR(50)")]
		public string first_name { get; set; } = string.Empty;

		[Column(TypeName = "NVARCHAR(50)")]
		public string? middle_name { get; set; }

		[Column(TypeName = "NVARCHAR(100)")]
		public string? email { get; set; }

		[Column(TypeName = "NVARCHAR(100)")]
		public string? contact { get; set; }

		[Column(TypeName = "INT")]
		public int? linked_id { get; set; }

		[DataType(DataType.Date)]
		[Column(TypeName = "DATE")]
		public DateTime? hire_date { get; set; }

		[DataType(DataType.Date)]
		[Column(TypeName = "DATE")]
		public DateTime? fire_date { get; set; }

		[Column(TypeName = "NVARCHAR(500)")]
		public string? fire_reason { get; set; }

		[Column(TypeName = "IMAGE")]
		public byte[]? photo { get; set; }

		[Column(TypeName = "IMAGE")]
		public byte[]? banner { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? bio { get; set; }

		[Column(TypeName = "NVARCHAR(80)")]
		public string? tagline { get; set; }

		// Мягкие ограничения модерации: вход работает, но редактирование
		// профиля или отправка сообщений закрыты. muted — заглушка под
		// будущий чат ученик-учитель, сейчас действует в support-чате.
		[Required]
		[Column(TypeName = "BIT")]
		public bool profile_locked { get; set; }

		[Column(TypeName = "NVARCHAR(500)")]
		public string? profile_lock_reason { get; set; }

		public int? profile_locked_by { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool muted { get; set; }

		[Column(TypeName = "NVARCHAR(500)")]
		public string? mute_reason { get; set; }

		public int? muted_by { get; set; }
	}
}