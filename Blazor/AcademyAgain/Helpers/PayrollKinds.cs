namespace AcademyAgain.Helpers
{
	public static class PayrollKinds
	{
		/// <summary>Запись, перенесённая из старой таблицы Salary: без месяца и вида.</summary>
		public const int Legacy = 0;
		public const int Base = 1;
		public const int Hours = 2;
		public const int Bonus = 3;
		public const int Allowance = 4;
		public const int Penalty = 5;
		public const int VacationPay = 6;
		public const int SickPay = 7;

		/// <summary>
		/// Правка бухгалтера, задающая итог вручную. Живёт одной строкой на
		/// плательщика в месяц и хранит разницу между желаемым итогом и тем,
		/// что посчитали автоматические строки. Поэтому повторная правка
		/// перезаписывает её, а не копит, и пересчёт оклада поверх неё не
		/// уничтожает корректировку.
		/// </summary>
		public const int Correction = 8;

		public static readonly int[] All = { Legacy, Base, Hours, Bonus, Allowance, Penalty, VacationPay, SickPay, Correction };

		/// <summary>Виды, которые считает сам сервис, а не вводит бухгалтер.</summary>
		public static readonly int[] Automatic = { Base, Hours };

		public static string LabelFor(int kind) => kind switch
		{
			Legacy => "Перенос из старой учётной записи",
			Base => "Оклад",
			Hours => "Часы",
			Bonus => "Премия",
			Allowance => "Надбавка",
			Penalty => "Штраф",
			VacationPay => "Отпускные",
			SickPay => "Больничный",
			Correction => "Правка бухгалтера",
			_ => "Прочее"
		};

		public static string LabelFor(DateTime period, int kind)
			=> LabelFor(kind) + " за " + Models.PayPeriod.Label(period);

		public static bool IsAutomatic(int kind)
			=> Array.IndexOf(Automatic, kind) >= 0;
	}
}
