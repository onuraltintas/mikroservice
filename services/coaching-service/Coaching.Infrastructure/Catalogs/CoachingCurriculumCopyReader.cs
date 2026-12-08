using System.Data;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Infrastructure.Catalogs;

/// <summary>
/// Koçluk's copy of the curriculum in the snapshot format (ADR-003, step 3), read in one read-only snapshot of the catalog
/// tables. Koçluk-only columns (topic minutes, yield weight) are not part of it.
/// </summary>
public sealed class CoachingCurriculumCopyReader(CoachingDbContext db)
{
    public Task<string> ReadAsync(CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", token);
            var copy = await db.Database.SqlQueryRaw<string>(CurriculumShadowSql.Query).SingleAsync(token);
            await transaction.CommitAsync(token);
            return copy;
        }, cancellationToken);
}
