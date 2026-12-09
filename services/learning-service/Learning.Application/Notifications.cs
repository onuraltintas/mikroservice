namespace Learning.Application;

/// <summary>
/// ADR-004 L2.4: maxöğren's in-app notices (the notification service keeps the inbox, app key "maxogren"). A notice that
/// cannot be sent never fails the student's or the teacher's action.
/// </summary>
public interface ILearningNotifier
{
    public const string App = "maxogren";

    Task NotifyAsync(IReadOnlyCollection<Guid> userIds, string category, string title, string body, string? link, CancellationToken cancellationToken);
}

/// <summary>Where nothing is configured to carry notices (tests without a broker).</summary>
public sealed class SilentLearningNotifier : ILearningNotifier
{
    public Task NotifyAsync(IReadOnlyCollection<Guid> userIds, string category, string title, string body, string? link, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
