using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Рекламная кампания академии. Бюджет и факт расходов хранятся одним
	/// объектом: «план» — budget, «факт» — spent. Заявки на поступление
	/// ссылаются на кампанию через campaign_id, поэтому по кампании видно
	/// число заявок и цену заявки (CPL). Ромеи в деньгах нет: платежи
	/// студентов не связаны с кампаниями.
	/// </summary>
	public class AdCampaign
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int campaign_id { get; set; }

		[Required]
		[Column(TypeName = "NVARCHAR(150)")]
		public string name { get; set; } = string.Empty;

		/// <summary>Канал: поиск, соцсети, контекст, наружка и т. п.</summary>
		[Column(TypeName = "NVARCHAR(50)")]
		public string? channel { get; set; }

		/// <summary>План расходов.</summary>
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal budget { get; set; }

		/// <summary>Факт расходов.</summary>
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal spent { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? starts_at { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? ends_at { get; set; }

		/// <summary>0 черновик, 1 активна, 2 завершена, 3 отменена.</summary>
		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		/// <summary>
		/// UTM-код кампании (?utm_campaign= или ?c=). По нему заявка
		/// привязывается к кампании. Хранится в нижнем регистре.
		/// </summary>
		[Column(TypeName = "NVARCHAR(50)")]
		public string? code { get; set; }

		[Column(TypeName = "NVARCHAR(500)")]
		public string? note { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }

		[Column(TypeName = "INT")]
		public int? created_by { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? created_at { get; set; }
	}
}
