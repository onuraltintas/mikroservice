using EduPlatform.Shared.Kernel.Exceptions;
using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>ADR-004 L1.6: favorites ("Takibimdekiler"), notes, flagged questions and ratings. Only the student's own.</summary>
public sealed class TrackingService(LearningDbContext db, PackageItemAccess items, TimeProvider clock) : ITracking
{
    public const int MaxFavorites = 500;
    public const int MaxNotes = 5_000;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<FavoriteView>> FavoritesAsync(Guid studentId, CancellationToken cancellationToken) =>
        await db.Favorites.AsNoTracking().Where(row => row.StudentId == studentId).OrderByDescending(row => row.CreatedAt)
            .Select(row => new FavoriteView(row.Id, row.Kind, row.TargetId, row.CreatedAt)).ToListAsync(cancellationToken);

    public async Task<FavoriteView> AddFavoriteAsync(Guid studentId, FavoriteRequest request, CancellationToken cancellationToken)
    {
        var exists = request.Kind switch
        {
            FavoriteKind.Item => await items.FindAsync(studentId, request.TargetId, cancellationToken) is not null,
            _ => await db.Packages.AnyAsync(package => package.TopicId == request.TargetId && package.Status == PackageStatus.Published, cancellationToken)
        };
        if (!exists) throw new BusinessRuleException("Learning.FavoriteTarget", "Takibe alınacak konu ya da içerik bulunamadı.");
        var found = await db.Favorites.AsNoTracking().FirstOrDefaultAsync(row => row.StudentId == studentId && row.Kind == request.Kind
            && row.TargetId == request.TargetId, cancellationToken);
        if (found is not null) return new FavoriteView(found.Id, found.Kind, found.TargetId, found.CreatedAt);
        if (await db.Favorites.CountAsync(row => row.StudentId == studentId, cancellationToken) >= MaxFavorites)
            throw new BusinessRuleException("Learning.FavoriteLimit", $"En çok {MaxFavorites} konu ya da içerik takip edilebilir.");
        var favorite = Favorite.Create(studentId, request.Kind, request.TargetId, Now);
        db.Favorites.Add(favorite);
        await db.SaveChangesAsync(cancellationToken);
        return new FavoriteView(favorite.Id, favorite.Kind, favorite.TargetId, favorite.CreatedAt);
    }

    public async Task<bool> RemoveFavoriteAsync(Guid studentId, Guid favoriteId, CancellationToken cancellationToken) =>
        await db.Favorites.Where(row => row.Id == favoriteId && row.StudentId == studentId).ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<IReadOnlyList<NoteView>> NotesAsync(Guid studentId, Guid? itemId, Guid? topicId, CancellationToken cancellationToken)
    {
        var query = db.Notes.AsNoTracking().Where(row => row.StudentId == studentId);
        if (itemId is { } item) query = query.Where(row => row.PackageItemId == item);
        if (topicId is { } topic) query = query.Where(row => row.TopicId == topic);
        return await query.OrderBy(row => row.AtSeconds ?? int.MaxValue).ThenByDescending(row => row.CreatedAt).Take(1_000)
            .Select(row => new NoteView(row.Id, row.PackageItemId, row.TopicId, row.Text, row.AtSeconds, row.CreatedAt, row.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<NoteView?> AddNoteAsync(Guid studentId, NoteRequest request, CancellationToken cancellationToken)
    {
        if (await items.FindAsync(studentId, request.ItemId, cancellationToken) is not { } found) return null;
        if (await db.Notes.CountAsync(row => row.StudentId == studentId, cancellationToken) >= MaxNotes)
            throw new BusinessRuleException("Learning.NoteLimit", $"En çok {MaxNotes} not tutulabilir.");
        var note = StudyNote.Create(studentId, request.ItemId, found.TopicId, request.Text, request.AtSeconds, Now);
        db.Notes.Add(note);
        await db.SaveChangesAsync(cancellationToken);
        return View(note);
    }

    public async Task<NoteView?> EditNoteAsync(Guid studentId, Guid noteId, NoteEditRequest request, CancellationToken cancellationToken)
    {
        var note = await db.Notes.FirstOrDefaultAsync(row => row.Id == noteId && row.StudentId == studentId, cancellationToken);
        if (note is null) return null;
        note.Edit(request.Text, request.AtSeconds, Now);
        await db.SaveChangesAsync(cancellationToken);
        return View(note);
    }

    public async Task<bool> RemoveNoteAsync(Guid studentId, Guid noteId, CancellationToken cancellationToken) =>
        await db.Notes.Where(row => row.Id == noteId && row.StudentId == studentId).ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<IReadOnlyList<FlaggedQuestion>> FlaggedAsync(Guid studentId, CancellationToken cancellationToken) =>
        await (from answer in db.TestAnswers.AsNoTracking()
               join session in db.TestSessions.AsNoTracking() on answer.SessionId equals session.Id
               where session.StudentId == studentId && answer.Flagged
               orderby session.StartedAt descending, answer.Index
               select new FlaggedQuestion(session.Id, answer.Index, answer.ContentId, answer.VersionNo, session.TopicId, answer.Outcome, answer.AnsweredAt))
            .Take(500).ToListAsync(cancellationToken);

    public async Task<bool> RateAsync(Guid studentId, Guid itemId, int stars, CancellationToken cancellationToken)
    {
        if (await items.FindAsync(studentId, itemId, cancellationToken) is not { } found) return false;
        var rating = await db.Ratings.FirstOrDefaultAsync(row => row.StudentId == studentId && row.ContentId == found.Item.ContentId, cancellationToken);
        if (rating is null) db.Ratings.Add(ContentRating.Create(studentId, found.Item.ContentId, stars, Now));
        else rating.Set(stars, Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static NoteView View(StudyNote note) =>
        new(note.Id, note.PackageItemId, note.TopicId, note.Text, note.AtSeconds, note.CreatedAt, note.UpdatedAt);

    public async Task<string?> GoalAsync(Guid studentId, CancellationToken cancellationToken) =>
        await db.Goals.AsNoTracking().Where(row => row.StudentId == studentId).Select(row => row.Stage).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> SetGoalAsync(Guid studentId, string? stage, CancellationToken cancellationToken)
    {
        var value = stage?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!StudyGoal.Stages.Contains(value)) return false;
        var goal = await db.Goals.FirstOrDefaultAsync(row => row.StudentId == studentId, cancellationToken);
        if (goal is null) db.Goals.Add(StudyGoal.Create(studentId, value, Now));
        else goal.Change(value, Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
