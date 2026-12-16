using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.Charges;

/// <summary>16.12.2026: who owes what, person by person, for the debt files (one Excel per person).</summary>
public sealed partial class ChargeOperations
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Every person with an open charge, due or not. One person is one entry even with several flats: the same account, or the same
    /// name with the same phone or flat. An owner and a tenant stay apart, and a person who moved out but still owes is listed.
    /// </summary>
    public async Task<IReadOnlyList<DebtorStatement>> GetDebtorStatementsAsync(Guid propertyId, CancellationToken ct)
    {
        var lines = await (from c in db.Charges.AsNoTracking()
                           join u in db.Units.AsNoTracking() on c.UnitId equals u.Id
                           join b in db.Blocks.AsNoTracking() on u.BlockId equals b.Id
                           join t in db.ChargeTypes.AsNoTracking() on c.ChargeTypeId equals t.Id
                           where c.PropertyId == propertyId && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid)
                               && c.AmountMinorUnits > c.PaidMinorUnits
                               && db.ChargeBatches.Any(x => x.Id == c.BatchId && x.Status == ChargeBatchStatus.Published)
                           // The first row of a person gives the name, so the order must not change between two calls.
                           orderby b.Name, u.UnitNumber, c.DueDate, c.EntryDate, c.Id
                           select new
                           {
                               c.UnitId, c.UnitOccupancyId, c.DebtorName, Block = b.Name, u.UnitNumber, Type = t.Name, c.Description,
                               c.EntryDate, c.DueDate, c.AmountMinorUnits, c.PaidMinorUnits
                           }).ToListAsync(ct);
        if (lines.Count == 0) return [];

        var occupancyIds = lines.Where(l => l.UnitOccupancyId != null).Select(l => l.UnitOccupancyId!.Value).Distinct().ToList();
        var people = await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && occupancyIds.Contains(o.Id))
            .Select(o => new { o.Id, o.FullName, o.PhoneNumber, o.IdentityUserId }).ToDictionaryAsync(o => o.Id, ct);

        // A charge without a person (a vacant flat) belongs to the flat itself.
        var groups = new List<DebtorGroup>();
        var byMark = new Dictionary<string, DebtorGroup>();
        foreach (var part in lines.GroupBy(l => (l.UnitId, l.UnitOccupancyId, Name: l.UnitOccupancyId == null ? l.DebtorName.Trim() : "")))
        {
            var person = part.Key.UnitOccupancyId is { } id ? people.GetValueOrDefault(id) : null;
            var name = (person?.FullName ?? part.First().DebtorName).Trim();
            var upper = string.Join(' ', name.ToUpper(Turkish).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var phone = new string((person?.PhoneNumber ?? "").Where(char.IsAsciiDigit).ToArray());
            var marks = new List<string> { $"unit:{part.Key.UnitId}:{upper}" };
            if (person?.IdentityUserId is { } user) marks.Add($"user:{user}");
            if (phone.Length >= 10 && upper.Length > 0) marks.Add($"phone:{phone[^10..]}:{upper}");

            var found = marks.Select(m => byMark.GetValueOrDefault(m)).OfType<DebtorGroup>().Distinct().ToList();
            var group = found.FirstOrDefault();
            if (group is null) groups.Add(group = new DebtorGroup { Name = name });
            foreach (var other in found.Skip(1))
            {
                group.Keys.AddRange(other.Keys);
                group.Units.UnionWith(other.Units);
                group.Lines.AddRange(other.Lines);
                groups.Remove(other);
                foreach (var mark in byMark.Where(p => p.Value == other).Select(p => p.Key).ToList()) byMark[mark] = group;
            }
            foreach (var mark in marks) byMark[mark] = group;
            group.Keys.Add(part.Key.UnitOccupancyId ?? part.Key.UnitId);
            group.Units.Add(part.Key.UnitId);
            group.Lines.AddRange(part.Select(l => new DebtorLine(l.UnitId, UnitLabel(l.Block, l.UnitNumber), l.Type, l.Description, l.EntryDate, l.DueDate,
                l.AmountMinorUnits, l.PaidMinorUnits)));
        }

        var credit = await CreditByPersonAsync(propertyId, groups, ct);
        var sorted = groups.Select(g =>
            {
                var rows = g.Lines.OrderBy(l => l.DueDate).ThenBy(l => l.EntryDate).ThenBy(l => l.Unit, NaturalComparer.Instance).ToList();
                var labels = rows.Select(r => r.Unit).Distinct().OrderBy(x => x, NaturalComparer.Instance).ToList();
                return new DebtorStatement(g.Keys.Min(), g.Keys.Distinct().ToList(), g.Name.Length == 0 ? $"Daire {labels[0]}" : g.Name,
                    labels, g.Units.ToList(), rows, credit.GetValueOrDefault(g), "");
            })
            .OrderBy(d => d.Name, StringComparer.Create(Turkish, true)).ThenBy(d => d.Units[0], NaturalComparer.Instance).ToList();
        return DebtorFile.NameFiles(sorted);
    }

    /// <summary>
    /// The unused part of payments, given to the person the payment is recorded on. A payment on somebody else of the flat is not shown in
    /// this person's file; one without a person goes to the flat's only debtor.
    /// </summary>
    private async Task<Dictionary<DebtorGroup, long>> CreditByPersonAsync(Guid propertyId, List<DebtorGroup> groups, CancellationToken ct)
    {
        var unitIds = groups.SelectMany(g => g.Units).ToHashSet();
        var left = await LeftOfPaymentsAsync(propertyId, null, ct);
        var payers = left.Where(p => p.OccupancyId != null).Select(p => p.OccupancyId!.Value).Distinct().ToList();
        var users = await db.UnitOccupancies.AsNoTracking().Where(o => payers.Contains(o.Id) && o.IdentityUserId != null)
            .ToDictionaryAsync(o => o.Id, o => o.IdentityUserId!.Value, ct);
        var keys = groups.SelectMany(g => g.Keys).ToList();
        var debtorUsers = await db.UnitOccupancies.AsNoTracking().Where(o => keys.Contains(o.Id) && o.IdentityUserId != null)
            .ToDictionaryAsync(o => o.Id, o => o.IdentityUserId!.Value, ct);

        var result = new Dictionary<DebtorGroup, long>();
        foreach (var p in left.Where(p => p.Left > 0 && unitIds.Contains(p.UnitId)))
        {
            DebtorGroup? owner;
            if (p.OccupancyId is { } o)
                owner = groups.FirstOrDefault(g => g.Keys.Contains(o))
                    ?? (users.TryGetValue(o, out var user) ? groups.FirstOrDefault(g => g.Keys.Any(k => debtorUsers.TryGetValue(k, out var x) && x == user)) : null);
            else
            {
                var onUnit = groups.Where(g => g.Units.Contains(p.UnitId)).ToList();
                owner = onUnit.Count == 1 ? onUnit[0] : null;
            }
            if (owner is not null) result[owner] = result.GetValueOrDefault(owner) + p.Left;
        }
        return result;
    }

    /// <summary>"H-5" already names its block; "5" in "A" does not.</summary>
    private static string UnitLabel(string block, string number) => number.Contains('-') ? number : $"{block} / {number}";

    private sealed class DebtorGroup
    {
        public string Name { get; init; } = "";
        public List<Guid> Keys { get; } = [];
        public HashSet<Guid> Units { get; } = [];
        public List<DebtorLine> Lines { get; } = [];
    }
}
