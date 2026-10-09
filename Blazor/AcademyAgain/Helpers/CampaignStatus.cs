namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Состояния рекламной кампании. Числа совпадают с CHECK-констрейнтом
	/// CK_AdCampaigns_Status в БД.
	/// </summary>
	public static class CampaignStatus
	{
		public const int Draft = 0;
		public const int Active = 1;
		public const int Finished = 2;
		public const int Cancelled = 3;

		public static readonly int[] All = { Draft, Active, Finished, Cancelled };

		public static bool IsKnown(int status) => All.Contains(status);

		public static string LabelFor(int status) => status switch
		{
			Draft => "Черновик",
			Active => "Активна",
			Finished => "Завершена",
			Cancelled => "Отменена",
			_ => "Неизвестно"
		};

		public static string CssFor(int status) => status switch
		{
			Active => "text-bg-success",
			Finished => "text-bg-secondary",
			Cancelled => "text-bg-danger",
			_ => "text-bg-secondary"
		};
	}
}
