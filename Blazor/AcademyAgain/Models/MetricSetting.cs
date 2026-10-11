using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Цвет линии графика аналитики. Одна строка на ключ метрики;
	/// если строки нет — используется дефолтный цвет из кода.
	/// Правит маркетолог или админ.
	/// </summary>
	public class MetricSetting
	{
		[Key]
		[Column(TypeName = "NVARCHAR(50)")]
		public string key { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "NVARCHAR(9)")]
		public string color { get; set; } = string.Empty;

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime updated_at { get; set; }

		[Column(TypeName = "INT")]
		public int? updated_by { get; set; }

		public const string KeyVisits = "visits";
		public const string KeyRegistrations = "registrations";
		public const string KeyBuyers = "buyers";
		public const string KeyRevenue = "revenue";

		/// <summary>Все ключи метрик аналитики, в порядке легенды.</summary>
		public static readonly string[] Keys = { KeyVisits, KeyRegistrations, KeyBuyers, KeyRevenue };
	}
}