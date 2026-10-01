using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Долг плательщика перед академией: по банку заплатили больше, чем по
	/// расчёту. Возникает, когда бухгалтер уменьшил начисление после выплаты.
	/// Уменьшать чужую выплату молча нельзя, поэтому разница попадает сюда и
	/// удерживается из следующих начислений.
	/// </summary>
	public class PayrollDebt
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public long debt_id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int party_id { get; set; }

		/// <summary>Месяц, в котором возник долг.</summary>
		[Required]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal amount { get; set; }

		/// <summary>Сколько уже удержано из последующих выплат.</summary>
		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal settled_amount { get; set; }

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime created_at { get; set; }

		[Column(TypeName = "INT")]
		public int? created_by { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? note { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }

		/// <summary>Остаток долга: сколько ещё нужно удержать.</summary>
		public decimal Remaining() => amount - settled_amount;
	}
}
