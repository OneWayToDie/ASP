using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Реквизиты организации: одна строка, setting_id = 1. Нужны для
	/// справок, квитанций и счетов. Заполняет и правит admin или
	/// работодатель, бухгалтер только читает.
	/// </summary>
	public class OrgSettings
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.None)]
		[Column(TypeName = "TINYINT")]
		public int setting_id { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? inn { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? kpp { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? ogrn { get; set; }

		[Column(TypeName = "NVARCHAR(150)")]
		public string? bank_name { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? account { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? bik { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? address { get; set; }

		[Column(TypeName = "NVARCHAR(150)")]
		public string? email { get; set; }

		[Column(TypeName = "NVARCHAR(50)")]
		public string? phone { get; set; }

		/// <summary>Синглтон: единственная допустимая строка.</summary>
		public const int SingletonId = 1;
	}
}
