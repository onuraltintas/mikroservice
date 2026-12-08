using System.Collections;
using Coaching.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// Paket C: rows written with the columns every migration has, so a seed also works on a schema migrated only to an older
/// migration (student_profiles gains columns in 20261113090000_StudentOnboarding).
/// </summary>
internal static class LegacyRows
{
    public static Task StudentProfileAsync(DbContext db, Guid user, int educationStatus = 0, int? gradeLevel = null) => db.Database.ExecuteSqlInterpolatedAsync(
        $"""INSERT INTO coaching.student_profiles ("Id","UserId","EducationStatus","GradeLevel","ShareProgressWithTeachers","IsActive","CreatedAt","CreatedBy","Version") VALUES ({Guid.NewGuid()},{user},{educationStatus},{gradeLevel},true,true,{DateTime.UtcNow},{user.ToString()},1)""");

    /// <summary>
    /// ADR-003 B4c: Koçluk's old curriculum tables are no longer in the model. Tests of old migrations (and of content packs that
    /// ran on them) write catalog records with the columns the table has at that schema version: each public property whose
    /// name is a column of the table is written. An exam's sessions follow it when their table exists.
    /// </summary>
    public static async Task CatalogAsync(DbContext db, params object[] records)
    {
        foreach (var record in records)
        {
            await InsertAsync(db, record);
            if (record is StudyCatalogExam exam && await ColumnsAsync(db, Tables[typeof(StudyCatalogExamSession)]) is { Count: > 0 })
                foreach (var session in exam.Sessions) await InsertAsync(db, session);
        }
    }

    private static readonly Dictionary<Type, string> Tables = new()
    {
        [typeof(StudyCatalogExam)] = "study_catalog_exams", [typeof(StudyCatalogExamSession)] = "study_catalog_exam_sessions",
        [typeof(CurriculumVersion)] = "curriculum_versions", [typeof(StudyCatalogLesson)] = "study_catalog_lessons",
        [typeof(StudyCatalogUnit)] = "study_catalog_units", [typeof(StudyCatalogTopic)] = "study_catalog_topics",
        [typeof(OfficialCurriculumEdition)] = "official_curriculum_editions", [typeof(OfficialCurriculumTopic)] = "official_curriculum_topics",
        [typeof(StudyCatalogOutcome)] = "study_catalog_outcomes", [typeof(StudyCatalogOutcomeSource)] = "study_catalog_outcome_sources",
        [typeof(StudyCatalogTopicOutcome)] = "study_catalog_topic_outcomes", [typeof(OutcomeDurationEstimate)] = "outcome_duration_estimates",
        [typeof(StudyCatalogTopicOutcomeShare)] = "study_catalog_topic_outcome_shares", [typeof(StudyCatalogYksScope)] = "study_catalog_yks_scopes",
        [typeof(OfficialCurriculumLessonBinding)] = "official_curriculum_lesson_bindings",
    };

    private static async Task<List<string>> ColumnsAsync(DbContext db, string table) => await db.Database.SqlQuery<string>(
        $"SELECT column_name::text AS \"Value\" FROM information_schema.columns WHERE table_schema = 'coaching' AND table_name = {table}").ToListAsync();

    private static async Task InsertAsync(DbContext db, object record)
    {
        var table = Tables[record.GetType()];
        var columns = (await ColumnsAsync(db, table)).ToHashSet();
        if (columns.Count == 0) throw new InvalidOperationException($"coaching.{table} does not exist at this schema version.");
        var values = record.GetType().GetProperties().Where(x => x.CanRead && x.GetIndexParameters().Length == 0 && columns.Contains(x.Name))
            .Select(x => (x.Name, Value: x.GetValue(record) switch
            {
                IEnumerable<Guid> ids => (object)ids.ToArray(),
                string text => text,
                IEnumerable and not string => null,
                var value => value
            })).ToList();
        var sql = $"INSERT INTO coaching.{table} ({string.Join(",", values.Select(x => $"\"{x.Name}\""))}) VALUES ({string.Join(",", values.Select((_, i) => $"@p{i}"))})";
        await db.Database.ExecuteSqlRawAsync(sql, values.Select((x, i) => (object)new NpgsqlParameter($"p{i}", x.Value ?? DBNull.Value)).ToArray());
    }
}
