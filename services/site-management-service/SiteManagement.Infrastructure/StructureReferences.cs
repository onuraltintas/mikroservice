using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

/// <summary>
/// 07.12.2026: whether any record still points at a unit or a resident record. Every table of the model is checked by its
/// column names (…UnitId, …OccupancyId), so a table added later is covered without changing this list.
/// </summary>
public static class StructureReferences
{
    private static readonly MethodInfo AnyOfMethod = typeof(StructureReferences).GetMethod(nameof(AnyOf), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static async Task<bool> AnyAsync(SiteManagementDbContext db, IReadOnlyCollection<Guid> unitIds, IReadOnlyCollection<Guid> occupancyIds, CancellationToken ct)
    {
        foreach (var entity in db.Model.GetEntityTypes())
        {
            if (entity.IsOwned() || entity.HasSharedClrType || entity.GetTableName() is null) continue;
            // 14.12.2026: the message log and payment links are not records that keep a unit; they go with it.
            if (entity.ClrType == typeof(MessageLog) || entity.ClrType == typeof(PaymentLink)) continue;
            foreach (var property in entity.GetProperties())
            {
                if (property.ClrType != typeof(Guid) && property.ClrType != typeof(Guid?)) continue;
                IReadOnlyCollection<Guid> ids;
                if (property.Name.EndsWith("OccupancyId", StringComparison.Ordinal)) ids = occupancyIds;
                else if (property.Name.EndsWith("UnitId", StringComparison.Ordinal)) ids = unitIds;
                else continue;
                // The resident records of the unit itself are removed with it.
                if (entity.ClrType == typeof(UnitOccupancy) && property.Name == nameof(UnitOccupancy.UnitId)) continue;
                if (ids.Count == 0) continue;
                var task = (Task<bool>)AnyOfMethod.MakeGenericMethod(entity.ClrType)
                    .Invoke(null, [db, property.Name, property.ClrType == typeof(Guid?), ids, ct])!;
                if (await task) return true;
            }
        }
        return false;
    }

    private static Task<bool> AnyOf<T>(SiteManagementDbContext db, string column, bool nullable, IReadOnlyCollection<Guid> ids, CancellationToken ct) where T : class
    {
        var set = db.Set<T>().IgnoreQueryFilters().AsNoTracking();
        if (nullable)
        {
            List<Guid?> values = [.. ids.Select(x => (Guid?)x)];
            return set.AnyAsync(e => values.Contains(EF.Property<Guid?>(e, column)), ct);
        }
        List<Guid> list = [.. ids];
        return set.AnyAsync(e => list.Contains(EF.Property<Guid>(e, column)), ct);
    }
}
