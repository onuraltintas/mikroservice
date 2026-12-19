namespace SiteManagement.Domain;

public enum MeetingKind { Ordinary = 1, Extraordinary = 2 }

public enum MeetingSession { First = 1, Second = 2 }

public enum MeetingStatus { Draft = 1, Called = 2, Held = 3, Closed = 4 }

public enum VoteMode { None = 0, PerPerson = 1, Totals = 2 }

public enum Presence { Absent = 0, InPerson = 1, ByProxy = 2 }

public enum VoteChoice { Yes = 1, No = 2, Abstain = 3 }

/// <summary>19.12.2026: a general assembly (genel kurul) of the owners; every step after creating it is optional.</summary>
public sealed class GeneralMeeting
{
    public Guid Id { get; set; }
    public Guid PropertyId { get; set; }
    public MeetingKind Kind { get; set; } = MeetingKind.Ordinary;
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset FirstAt { get; set; }
    public string FirstPlace { get; set; } = string.Empty;
    public DateTimeOffset? SecondAt { get; set; }
    public string? SecondPlace { get; set; }
    public MeetingSession? HeldSession { get; set; }
    public MeetingStatus Status { get; set; } = MeetingStatus.Draft;
    public string? CallText { get; set; }
    public string? ChairName { get; set; }
    public string? SecretaryNames { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? CalledAtUtc { get; set; }
    public Guid? PublishedAnnouncementId { get; set; }
}

public sealed class MeetingAgendaItem
{
    public Guid Id { get; set; }
    public Guid MeetingId { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? DecisionText { get; set; }
    public VoteMode VoteMode { get; set; }
    public int YesCount { get; set; }
    public int NoCount { get; set; }
    public int AbstainCount { get; set; }
}

/// <summary>One row per unit, copied from the owners on the day attendance is first opened; a co-owned unit is one row.</summary>
public sealed class MeetingAttendee
{
    public Guid Id { get; set; }
    public Guid MeetingId { get; set; }
    public Guid UnitId { get; set; }
    public string OccupancyIdsJson { get; set; } = "[]";
    public string PersonKeysJson { get; set; } = "[]";
    public string Block { get; set; } = string.Empty;
    public string UnitNumber { get; set; } = string.Empty;
    public string OwnerNames { get; set; } = string.Empty;
    public decimal LandShare { get; set; }
    public Presence Presence { get; set; }
    public string? ProxyName { get; set; }
}

public sealed class MeetingVote
{
    public Guid Id { get; set; }
    public Guid MeetingId { get; set; }
    public Guid AgendaItemId { get; set; }
    public Guid AttendeeId { get; set; }
    public VoteChoice Choice { get; set; }
}

/// <summary>A call handed over in person, recorded optionally.</summary>
public sealed class MeetingDelivery
{
    public Guid Id { get; set; }
    public Guid MeetingId { get; set; }
    public Guid UnitId { get; set; }
    public Guid? OccupancyId { get; set; }
    public string Channel { get; set; } = "hand";
    public DateOnly? DeliveredOn { get; set; }
    public string? ReceivedBy { get; set; }
}

/// <summary>A call sent through the platform: who, which channels, or why they were skipped. Only the link's hash is kept.</summary>
public sealed class MeetingRecipient
{
    public Guid Id { get; set; }
    public Guid MeetingId { get; set; }
    public Guid UnitId { get; set; }
    public Guid OccupancyId { get; set; }
    public Guid? UserId { get; set; }
    public OccupancyRole Role { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Channels { get; set; } = string.Empty;
    public string? SkipReason { get; set; }
    public DateTimeOffset SentAtUtc { get; set; }
    public string? TokenHash { get; set; }
    public DateTimeOffset? TokenExpiresAtUtc { get; set; }
}
