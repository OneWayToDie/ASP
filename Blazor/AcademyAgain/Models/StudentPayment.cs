using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Платёж по счёту. Ошибочный платёж не удаляется физически, а
	/// помечается is_deleted — иначе исправление пришлось бы делать
	/// прямым UPDATE в обход аудита.
	/// </summary>
	public class StudentPayment
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int payment_id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int invoice_id { get; set; }

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime paid_at { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal amount { get; set; }

		/// <summary>Способ оплаты: 1 карта, 2 СБП, 3 наличные, 4 перевод.</summary>
		[Required]
		[Column(TypeName = "TINYINT")]
		public int method { get; set; }

		[Column(TypeName = "NVARCHAR(50)")]
		public string? receipt_no { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
