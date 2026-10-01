using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Начисление. Получатель — PayrollParty, а не преподаватель напрямую:
	/// платить нужно и бухгалтеру, и куратору.
	/// kind = 0 означает запись, перенесённую из старой таблицы Salary,
	/// у которой не было ни месяца, ни вида начисления.
	/// </summary>
	public class Salary
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public long payment_id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int party_id { get; set; }

		[Required]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int kind { get; set; }

		// DECIMAL(9,2), а не (5,2): при (5,2) предел 999,99 часов, и преподаватель
		// с 1000+ часов ронял ArithmeticOverflowException на сохранении, то есть
		// падал весь расчёт за месяц сразу для всех плательщиков.
		[Column(TypeName = "DECIMAL(9,2)")]
		public decimal? hours { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal accrued { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool received { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? paid_at { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? note { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
