using AcademyAgain.Models;
using AcademyAgain.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.JSInterop;

namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Помнит последний расчётный месяц, выбранный пикером, и переносит его
	/// между страницами и вкладками.
	///
	/// Месяц лежит в cookie. Читать её надо на сервере, а не из компонента:
	/// страницы с пререндером, и cookie на пререндере доступна, JS - нет.
	/// Прямо из компонента читать нельзя и по другой причине:
	/// IHttpContextAccessor.HttpContext внутри интерактивного circuit после
	/// завершения запроса недоступен, а именно circuit и есть случай «перешёл
	/// по меню, не перезагружая страницу».
	///
	/// Отсюда значение кэшируется на circuit: первый читатель (пререндер)
	/// наполняет поле, дальше все берут его из памяти скоупа. Новая вкладка
	/// - это новый circuit, то есть новый пререндер и новое чтение cookie.
	/// </summary>
	public class PayrollPeriodMemory(IHttpContextAccessor http, IJSRuntime js)
	{
		private DateTime? _remembered;
		private bool _seeded;

		/// <summary>
		/// Месяц из cookie либо null, если его нет или он не разбирается.
		/// Читается один раз за circuit.
		/// </summary>
		public DateTime? Remembered
		{
			get
			{
				Seed();
				return _remembered;
			}
		}

		private void Seed()
		{
			if (_seeded)
			{
				return;
			}

			_seeded = true;

			// HttpContext может быть уже недоступен (интерактивный circuit) или
			// отсутствовать вовсе. Тогда поле остаётся пустым, и месяц выберет
			// PayrollService.DefaultPeriod - это тот же результат, что был до
			// появления памяти, то есть отказ не хуже прежнего поведения.
			var cookies = http.HttpContext?.Request.Cookies;
			if (cookies is null)
			{
				return;
			}

			if (cookies.TryGetValue(PayrollService.PeriodCookieName, out var raw)
				&& PayrollService.ParsePeriod(raw) is { Ok: true, Period: { } period })
			{
				_remembered = PayPeriod.MonthStart(period);
			}
		}

		/// <summary>
		/// Запомнить месяц в пределах текущей сессии, без записи в cookie.
		/// Нужно там, где cookie уже записана или где JS недоступен.
		/// </summary>
		public void Remember(DateTime period)
		{
			_seeded = true;
			_remembered = PayPeriod.MonthStart(period);
		}

		/// <summary>
		/// Запомнить месяц и записать его в cookie, чтобы он дожил до следующих
		/// вкладок и до следующего дня.
		///
		/// Значение пишется без percent-encoding: формат yyyy-MM состоит из
		/// цифр и дефиса, кодировать нечего, а разбирается оно всё равно
		/// строгим ParsePeriod, который отсечёт и битое, и чужое.
		/// </summary>
		public async Task RememberAsync(DateTime period)
		{
			Remember(period);

			try
			{
				await js.InvokeVoidAsync(
					"AcademyPeriod.remember",
					PayrollService.FormatPeriod(period));
			}
			catch (InvalidOperationException)
			{
				// Пререндер: JS interop вызывать рано. Память живёт в этом
				// circuit, cookie запишется при следующем выборе месяца.
			}
			catch (JSException)
			{
				// Приватный режим или запрет cookie - тем более не повод
				// ронять выбор месяца, который уже отработал.
			}
		}
	}
}