using Microsoft.EntityFrameworkCore;
using AcademyAgain.Models;

namespace AcademyAgain.Helpers
{
	/// <summary>
	/// Разрешает отображаемое имя плательщика выплат: у PayrollParty заполнен
	/// ровно одна из ссылок — либо teacher_id, либо user_id. Обе сразу быть не
	/// может: CHECK-ограничение CK_PayrollParty_ExactlyOneSubject это запрещает.
	/// </summary>
	public static class PayrollLookup
	{
		public static async Task<string> PartyNameAsync(AcademyAgainContext context, int partyId)
		{
			var names = await NamesAsync(context, new[] { partyId });
			return names.TryGetValue(partyId, out var name) ? name : $"№{partyId}";
		}

		public static async Task<Dictionary<int, string>> NamesAsync(
			AcademyAgainContext context, IEnumerable<int> partyIds)
		{
			var ids = partyIds.Distinct().ToList();
			var result = new Dictionary<int, string>();
			if (ids.Count == 0)
			{
				return result;
			}

			var parties = await context.PayrollParties
				.Where(p => ids.Contains(p.party_id))
				.Select(p => new { p.party_id, p.teacher_id, p.user_id })
				.ToListAsync();

			var teacherIds = parties.Where(p => p.teacher_id != null)
				.Select(p => p.teacher_id!.Value).ToList();
			var userIds = parties.Where(p => p.user_id != null)
				.Select(p => p.user_id!.Value).ToList();

			var teachers = await context.Teachers
				.Where(t => teacherIds.Contains(t.teacher_id))
				.ToDictionaryAsync(t => t.teacher_id);
			var users = await context.Users
				.Where(u => userIds.Contains(u.user_id))
				.ToDictionaryAsync(u => u.user_id);

			foreach (var p in parties)
			{
				string name;
				if (p.teacher_id is int tid && teachers.TryGetValue(tid, out var t))
				{
					name = Join(t.last_name, t.first_name, t.middle_name);
				}
				else if (p.user_id is int uid && users.TryGetValue(uid, out var u))
				{
					name = Join(u.last_name, u.first_name, u.middle_name);
				}
				else
				{
					name = $"№{p.party_id}";
				}
				result[p.party_id] = name;
			}

			return result;
		}

		private static string Join(string? last, string? first, string? middle)
			=> string.Join(" ", new[] { last, first, middle }.Where(s => !string.IsNullOrWhiteSpace(s)));
	}
}
