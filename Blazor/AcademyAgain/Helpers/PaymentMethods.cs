namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Способы оплаты обучения. Хранятся как TINYINT, подписи — здесь,
	/// чтобы форма и таблица не расходились из-за двух списков.
	/// </summary>
	public static class PaymentMethods
	{
		public const int Card = 1;
		public const int Sbp = 2;
		public const int Cash = 3;
		public const int Transfer = 4;

		public static readonly int[] All = { Card, Sbp, Cash, Transfer };

		public static string LabelFor(int method) => method switch
		{
			Card => "Карта",
			Sbp => "СБП",
			Cash => "Наличные",
			Transfer => "Перевод",
			_ => "Прочее"
		};

		public static bool IsKnown(int method) => Array.IndexOf(All, method) >= 0;
	}
}
