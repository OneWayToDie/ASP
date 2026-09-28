using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AcademyAgain.Models
{
	/// <summary>
	/// Отклик соискателя на вакансию. Кроме служебных полей хранит снимок
	/// условий, которые соискатель указал при подаче: форму оплаты, удобный
	/// график, опыт и паспортные данные.
	///
	/// Снимок, а не ссылка: приём на работу может состояться сильно позже
	/// отклика, и за это время человек мог поменять почту или график.
	///
	/// ФИО здесь не хранится намеренно — оно берётся из Users, в форме
	/// отображается только для чтения. Дублировать имя в заявке незачем:
	/// у пользователя оно единственное и меняется только им самим.
	/// </summary>
	public class VacancyApplication
	{
		[Key]
		[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
		public int id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int candidate_user_id { get; set; }

		[Required]
		[Column(TypeName = "INT")]
		public int vacancy_id { get; set; }

		[Required]
		[Column(TypeName = "TINYINT")]
		public int status { get; set; }

		[Column(TypeName = "DATETIME")]
		public DateTime? created_at { get; set; }

		[Required]
		[Column(TypeName = "BIT")]
		public bool is_deleted { get; set; }

		/// <summary>
		/// Пожелание по оплате: 1 оклад, 2 почасовая, 3 оклад + часы.
		/// Переносится в PayrollParty.pay_model при приёме на работу
		/// как стартовое значение, которое бухгалтер может переопределить.
		/// Те же значения, что и в Helpers/PayrollPayModels.
		/// </summary>
		[Required]
		[Column(TypeName = "TINYINT")]
		public int pay_model { get; set; } = Helpers.PayrollPayModels.Salary;

		/// <summary>
		/// Почта для связи по этой заявке. Намеренно НЕ обязана совпадать с
		/// Users.email: человек может зарегистрироваться на одной почте, а
		/// указать другую для связи по вакансии. Профиль при этом не меняется,
		/// здесь живёт только снимок из формы.
		/// </summary>
		[Column(TypeName = "NVARCHAR(100)")]
		public string? email { get; set; }

		/// <summary>0 не указан, 1 «2 на 2», 2 «5 на 2», 3 смешанный.</summary>
		[Required]
		[Column(TypeName = "TINYINT")]
		public int schedule_kind { get; set; }

		/// <summary>Пояснение к смешанному графику. Заполняется только при schedule_kind = 3.</summary>
		[Column(TypeName = "NVARCHAR(200)")]
		public string? schedule_note { get; set; }

		[Column(TypeName = "NVARCHAR(1000)")]
		public string? about { get; set; }

		/// <summary>Опыт преподавания. Пустое значение допустимо.</summary>
		[Column(TypeName = "NVARCHAR(1000)")]
		public string? teaching_experience { get; set; }

		/// <summary>Ссылка на портфолио. Пустое значение допустимо.</summary>
		[Column(TypeName = "NVARCHAR(300)")]
		public string? portfolio_url { get; set; }

		[Column(TypeName = "NVARCHAR(10)")]
		public string? passport_series { get; set; }

		[Column(TypeName = "NVARCHAR(20)")]
		public string? passport_number { get; set; }

		[Column(TypeName = "NVARCHAR(200)")]
		public string? passport_issued_by { get; set; }

		[Column(TypeName = "DATE")]
		public DateTime? passport_date { get; set; }

		/// <summary>
		/// Согласие на обработку персональных данных. Обязательное при подаче
		/// заявки: паспортные данные выше собираются именно под него.
		/// </summary>
		[Required]
		[Column(TypeName = "BIT")]
		public bool personal_data_consent { get; set; }
	}
}
