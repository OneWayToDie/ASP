namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Модель оплаты плательщика. Одно и то же перечисление живёт в двух местах:
	/// в PayrollParty.pay_model (факт, по которым считает начисление) и в
	/// VacancyApplications.pay_model (пожелание соискателя, из которого модель
	/// берётся при приёме на работу). Значения совпадают намеренно: отдельная
	/// конвертация между ними была бы лишним местом для расхождений.
	///
	/// Модель отвечает на вопрос «из чего складывается выплата», а не «сколько
	/// платить». Размер берётся из rate (оклад) и hourly_rate (часовая), и
	/// обе величины остаются в PayrollParty независимо от модели.
	/// </summary>
	public static class PayrollPayModels
	{
		/// <summary>Только оклад. Начисляется kind=1, из rate.</summary>
		public const int Salary = 1;

		/// <summary>Только почасовая. Начисляется kind=2, из проведённых занятий.</summary>
		public const int Hourly = 2;

		/// <summary>Оклад плюс почасовая. Начисляются оба вида.</summary>
		public const int SalaryAndHourly = 3;

		public static readonly int[] All = { Salary, Hourly, SalaryAndHourly };

		/// <summary>Кто попадает в начисление по этой модели.</summary>
		public static bool HasSalary(int model) => model == Salary || model == SalaryAndHourly;

		/// <summary>Кто попадает в начисление по часам. Только у преподавателей с занятиями.</summary>
		public static bool HasHours(int model) => model == Hourly || model == SalaryAndHourly;

		public static bool IsValid(int model) => Array.IndexOf(All, model) >= 0;

		public static string LabelFor(int model) => model switch
		{
			Salary => "Оклад",
			Hourly => "Почасовая",
			SalaryAndHourly => "Оклад + часы",
			_ => "Не задана"
		};

		/// <summary>Короткое пояснение для бухгалтера: какие поля имеют значение при этой модели.</summary>
		public static string FieldsHint(int model) => model switch
		{
			Salary => "нужен только оклад",
			Hourly => "нужна только почасовая ставка",
			SalaryAndHourly => "нужны оклад и почасовая ставка",
			_ => "модель не задана"
		};

		/// <summary>
		/// Приводит значение из БД или из формы к допустимому. Мусор и NULL
		/// схлопываются в Salary: это самый безопасный вариант, потому что
		/// оклад не требует проведённых занятий, а часовая ставка требует.
		/// </summary>
		public static int Normalize(int? model)
			=> model is int m && IsValid(m) ? m : Salary;
	}
}
