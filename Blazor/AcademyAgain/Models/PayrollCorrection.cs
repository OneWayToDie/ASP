using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Ручная правка начисления: бухгалтер изменил цифру после того, как
	/// деньги ушли в банк. Записывается всегда, когда сумма реально отличается
	/// от прежней, — иначе нельзя понять, откуда взялась цифра в ведомости.
	/// История изменений, ничего не переписывает: старые значения хранятся
	/// рядом с новыми.
	/// </summary>
	public class PayrollCorrection
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public long correction_id { get; set; }

		[Required]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int party_id { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int kind { get; set; }

		/// <summary>Начисление, к которому относится правка. 0, если начисления ещё не было.</summary>
		[Column(TypeName = "BIGINT")]
		public long? payment_id { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal old_accrued { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal new_accrued { get; set; }

		/// <summary>new_accrued − old_accrued. Положительное — недоплата, отрицательное — переплата.</summary>
		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal delta { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? reason { get; set; }

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime created_at { get; set; }

		[Column(TypeName = "INT")]
		public int? created_by { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
