using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Расчётный месяц. Создаётся при первом начислении, утверждается бухгалтером.
	/// Хранится отдельной записью, потому что историю утверждений нельзя
	/// реконструировать постфактум.
	/// </summary>
	public class PayPeriod
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.None)]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? approved_at { get; set; }

		[Column(TypeName = "INT")]
		public int? approved_by { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }

		public const int StatusDraft = 0;
		public const int StatusApproved = 1;

		/// <summary>Первое число месяца, к которому относится период.</summary>
		public static DateTime MonthStart(DateTime date)
			=> new(date.Year, date.Month, 1);

		public static string Label(DateTime period)
			=> period.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
	}
}
