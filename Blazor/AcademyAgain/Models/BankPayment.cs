using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Факт выплаты: деньги ушли в банк. Это независимый от расчёта след, и
	/// пересчёт начислений не имеет права его трогать — иначе повторное
	/// начисление по уже выплаченному месяцу съедало бы отметку и приводило
	/// к выплате дважды.
	/// Раньше отметка о выплате лежала прямо в Salary.received/paid_at, и
	/// Upsert обнулял её при каждом пересчёте. Теперь источник истины здесь.
	/// Одна запись на плательщика за месяц: платёжная позиция может иметь
	/// несколько строк начисления (оклад плюс часы), но в банк уходит одна
	/// сумма одной кнопкой.
	/// </summary>
	public class BankPayment
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public long payment_id { get; set; }

		[Required]
		[Column(TypeName = "DATE")]
		public DateTime period { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int party_id { get; set; }

		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal amount { get; set; }

		[Required]
		[Column(TypeName = "DATETIME")]
		public DateTime paid_at { get; set; }

		/// <summary>
		/// Сколько удержано из выплаты в счёт прошлого долга. Само
		/// <see cref="amount"/> в банк не уходит, поэтому без этого поля
		/// период после погашения долга выглядел бы недоплаченным: деньги-то
		/// ушли, просто в счёт другого периода.
		/// </summary>
		[Required]
		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal withheld { get; set; }

		/// <summary>Кто нажал «Оплатить» в банке. У перенесённых записей — автор выплаты по аудиту.</summary>
		[Column(TypeName = "INT")]
		public int? paid_by { get; set; }

		[Column(TypeName = "NVARCHAR(300)")]
		public string? note { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
