using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Плательщик выплат: преподаватель (teacher_id) ИЛИ сотрудник с аккаунтом (user_id).
	/// Ровно одна из ссылок обязательна. Нужна потому, что 9 из 11 преподавателей
	/// в базе не имеют аккаунта, поэтому субъектом начисления не может быть user_id.
	/// </summary>
	public class PayrollParty
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int party_id { get; set; }

		[Column(TypeName = "SMALLINT")]
		public int? teacher_id { get; set; }

		[Column(TypeName = "INT")]
		public int? user_id { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int role_id { get; set; }

		/// <summary>
		/// Модель оплаты: 1 = оклад, 2 = почасовая, 3 = оклад + часы.
		/// Значение 1 по умолчанию, чтобы плательщик, созданный до появления
		/// модели (приём на работу, миграция), не ломал начисление.
		/// Подробности и правила применения — Helpers/PayrollPayModels.cs.
		/// </summary>
		[Required]
		[Column(TypeName = "TINYINT")]
		public int pay_model { get; set; } = Helpers.PayrollPayModels.Salary;

		[Column(TypeName = "DATE")]
		public DateTime? hire_date { get; set; }

		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal? rate { get; set; }

		[Column(TypeName = "DECIMAL(18,2)")]
		public decimal? hourly_rate { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }
	}
}
