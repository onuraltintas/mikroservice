using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L1.9: a student's maxöğren data for the account-erasure chain (KVKK) and the "download my data" export.
/// Packages an editor wrote stay (they are the platform's content); the editor's id on them is cleared.
/// </summary>
public sealed class LearningPrivacy(LearningDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyDictionary<string, int>> CountAsync(Guid userId, CancellationToken cancellationToken) => new Dictionary<string, int>
    {
        ["StudyRecords"] = await db.StudyRecords.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["TopicProgress"] = await db.TopicProgress.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["TestSessions"] = await db.TestSessions.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["Favorites"] = await db.Favorites.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["Notes"] = await db.Notes.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["Ratings"] = await db.Ratings.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["Reports"] = await db.Reports.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["TeacherAnswers"] = await db.TeacherAnswers.CountAsync(row => row.StudentId == userId || row.TeacherId == userId, cancellationToken),
        ["TutorConsents"] = await db.TutorConsents.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["Goals"] = await db.Goals.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["TutorConversations"] = await db.TutorConversations.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["PackagesEdited"] = await db.Packages.CountAsync(row => row.CreatedBy == userId || row.UpdatedBy == userId, cancellationToken),
        ["ClassMemberships"] = await db.ClassMembers.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["AssignmentsReceived"] = await db.AssignmentRecipients.CountAsync(row => row.StudentId == userId, cancellationToken),
        ["ClassesOwned"] = await db.Classes.CountAsync(row => row.OwnerId == userId, cancellationToken)
    };

    /// <summary>Deletes everything of the student; safe to run again (a repeated request deletes nothing more).</summary>
    public async Task<int> EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var deleted = 0;
        deleted += await db.TestAnswers.Where(answer => db.TestSessions.Any(session => session.Id == answer.SessionId && session.StudentId == userId))
            .ExecuteDeleteAsync(cancellationToken);
        deleted += await db.TestSessions.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.StudyRecords.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.TopicProgress.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.Favorites.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.Notes.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.Ratings.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.Reports.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        // A student's answers to their teachers' questions; a teacher's account takes the answers to their questions with it.
        deleted += await db.TeacherAnswers.Where(row => row.StudentId == userId || row.TeacherId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.TutorConsents.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.Goals.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.TutorConversations.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.AssignmentRecipients.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        deleted += await db.ClassMembers.Where(row => row.StudentId == userId).ExecuteDeleteAsync(cancellationToken);
        // A teacher's classes go with the account (with their members and assignments; the students' own test results stay theirs).
        deleted += await db.Classes.Where(row => row.OwnerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Packages.Where(row => row.CreatedBy == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.CreatedBy, Guid.Empty), cancellationToken);
        await db.Packages.Where(row => row.UpdatedBy == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.UpdatedBy, (Guid?)Guid.Empty), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted;
    }

    /// <summary>Everything maxöğren keeps about the student, as they can read it.</summary>
    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var sessions = await db.TestSessions.AsNoTracking().Include(session => session.Answers)
            .Where(row => row.StudentId == userId).OrderBy(row => row.StartedAt).ToListAsync(cancellationToken);
        return new
        {
            service = "maxöğren",
            exportedAt = clock.GetUtcNow().UtcDateTime,
            studyRecords = await db.StudyRecords.AsNoTracking().Where(row => row.StudentId == userId).OrderBy(row => row.FirstOpenedAt)
                .Select(row => new { row.TopicId, row.ContentId, row.FirstOpenedAt, row.LastOpenedAt, row.PositionSeconds, row.SecondsSpent, row.CompletedAt })
                .ToListAsync(cancellationToken),
            topicProgress = await db.TopicProgress.AsNoTracking().Where(row => row.StudentId == userId)
                .Select(row => new { row.TopicId, row.LessonId, Status = row.Status.ToString(), row.StartedAt, row.CompletedAt, row.BestScorePercent, row.LastScorePercent })
                .ToListAsync(cancellationToken),
            tests = sessions.Select(session => new
            {
                session.TopicId, Kind = session.Kind.ToString(), Status = session.Status.ToString(), session.StartedAt, session.SubmittedAt,
                session.Score, session.Max, session.CorrectCount, session.WrongCount, session.EmptyCount,
                answers = session.Answers.OrderBy(answer => answer.Index).Select(answer => new
                {
                    answer.Index, answer.ContentId, answer.VersionNo, answer.ResponseJson, answer.AnsweredAt, answer.DurationMs, answer.Score,
                    answer.Max, Outcome = answer.Outcome.ToString(), answer.Flagged
                })
            }),
            favorites = await db.Favorites.AsNoTracking().Where(row => row.StudentId == userId)
                .Select(row => new { Kind = row.Kind.ToString(), row.TargetId, row.CreatedAt }).ToListAsync(cancellationToken),
            notes = await db.Notes.AsNoTracking().Where(row => row.StudentId == userId)
                .Select(row => new { row.TopicId, row.Text, row.AtSeconds, row.CreatedAt, row.UpdatedAt }).ToListAsync(cancellationToken),
            ratings = await db.Ratings.AsNoTracking().Where(row => row.StudentId == userId)
                .Select(row => new { row.ContentId, row.Stars, row.RatedAt }).ToListAsync(cancellationToken),
            teacherAnswers = await db.TeacherAnswers.AsNoTracking().Where(row => row.StudentId == userId).OrderBy(row => row.AnsweredAt)
                .Select(row => new { row.TopicId, row.ContentId, row.Title, row.Response, row.Attempts, row.AnsweredAt, row.Score, row.Max,
                    row.GradePercent, row.GradeNote, row.GradedAt }).ToListAsync(cancellationToken),
            goal = await db.Goals.AsNoTracking().Where(row => row.StudentId == userId)
                .Select(row => new { row.Stage, row.UpdatedAt }).FirstOrDefaultAsync(cancellationToken)
        };
    }
}
