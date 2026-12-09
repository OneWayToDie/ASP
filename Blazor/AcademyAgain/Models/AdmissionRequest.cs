using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	public class AdmissionRequest
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(150)")]
		public string full_name { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "NVARCHAR(100)")]
		public string contact { get; set; } = string.Empty;

		[Column(TypeName = "INT")]
		public int? direction_id { get; set; }

		/// <summary>Пользователь-абитуриент, который отправил заявку (если был авторизован).</summary>
		[Column(TypeName = "INT")]
		public int? applicant_user_id { get; set; }

		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		/// <summary>Ответственный сотрудник (admin/employer), который ведёт заявку.</summary>
		[Column(TypeName = "INT")]
		public int? owner_user_id { get; set; }

		/// <summary>Заметка по связи с абитуриентом (что обсудили, итог).</summary>
		[Column(TypeName = "NVARCHAR(1000)")]
		public string? work_note { get; set; }

		/// <summary>Когда планируется следующий контакт.</summary>
		[Column(TypeName = "DATETIME")]
		public DateTime? next_contact_at { get; set; }

		/// <summary>Когда заявка обработана/закрыта.</summary>
		[Column(TypeName = "DATETIME")]
		public DateTime? processed_at { get; set; }

		/// <summary>Откуда узнал: сайт или соцсеть, необязательно.</summary>
		[Column(TypeName = "NVARCHAR(100)")]
		public string? source { get; set; }

		/// <summary>Кампания, по UTM-метке которой пришла заявка.</summary>
		[Column(TypeName = "INT")]
		public int? campaign_id { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? created_at { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}