using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Счёт за обучение: один курс за один год. amount — снимок
	/// Course.price на момент выставления, поэтому позже изменённая
	/// цена курса уже выставленные счёты не трогает.
	/// Частичной оплаты в статусе нет: она считается по сумме платежей.
	/// </summary>
	public class StudentInvoice
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int invoice_id { get; set; }

		/// <summary>Плательщик: Users.user_id, роль 3 (студент).</summary>
		[Required]
		[Column(TypeName = "INT")]
		public int user_id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int course_id { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal amount { get; set; }

		/// <summary>Годовой период: всегда 01.01 нужного года.</summary>
		[Required]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime created_at { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }

		public const int StatusNew = 0;
		public const int StatusPaid = 1;
		public const int StatusCancelled = 2;

		/// <summary>Начало годового периода счёта.</summary>
		public static DateTime YearStart(int year) => new(year, 1, 1);

		public static string Label(DateTime period) => period.Year.ToString();
	}
}
