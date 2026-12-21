using SiteManagement.Domain;

namespace SiteManagement.Application.GeneralMeetings;

public sealed record SaveMeetingRequest(MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt,
    string? SecondPlace, string? CallText, IReadOnlyList<string> Agenda);

public sealed record MeetingSummaryDto(Guid Id, MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, MeetingStatus Status,
    DateTimeOffset? CalledAtUtc);

public sealed record AgendaItemDto(Guid Id, int Order, string Title, string? DecisionText, VoteMode VoteMode, int Yes, int No, int Abstain);

public sealed record MeetingDto(Guid Id, MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, MeetingStatus Status,
    DateTimeOffset? CalledAtUtc, DateTimeOffset? SecondAt, string? SecondPlace, string? CallText, MeetingSession? HeldSession, string? ChairName,
    string? SecretaryNames, IReadOnlyList<AgendaItemDto> Agenda, bool ShowLandShare, int DaysUntilFirst);

public sealed record SetHeldRequest(MeetingSession Session, string? ChairName, string? SecretaryNames);

public sealed record AttendeeDto(Guid Id, Guid UnitId, string Block, string UnitNumber, string OwnerNames, decimal? LandShare, Presence Presence, string? ProxyName);

/// <summary>21.12.2026: ProxyWarnings: proxies standing for more owners than KMK md. 31 allows (reported, not blocked).</summary>
public sealed record AttendanceDto(IReadOnlyList<AttendeeDto> Rows, Quorum Quorum, bool ShowLandShare, bool Marked, IReadOnlyList<ProxyWarning> ProxyWarnings);

public sealed record PresenceItem(Guid AttendeeId, Presence Presence, string? ProxyName);

public sealed record SetPresenceRequest(IReadOnlyList<PresenceItem> Items);

public sealed record VoteItem(Guid AttendeeId, VoteChoice Choice);

public sealed record SaveDecisionRequest(string? DecisionText, int? Yes, int? No, int? Abstain, IReadOnlyList<VoteItem>? Votes);

/// <summary>Votes holds the per-person choices (attendee id to choice) when attendance is marked; empty otherwise.</summary>
public sealed record DecisionDto(AgendaItemDto Item, ItemResult Result, IReadOnlyList<string> NoNames, IReadOnlyList<string> AbstainNames,
    IReadOnlyDictionary<Guid, VoteChoice> Votes);

public sealed record SendCallRequest(bool IncludeTenants, bool Push, bool Email, bool Sms, bool OnlyNew);

public sealed record SendCallResult(int App, int Email, int Sms, int Skipped);

public sealed record RecipientDto(Guid UnitId, string Block, string UnitNumber, string Name, string Role, string Channels, string? SkipReason, DateTimeOffset SentAtUtc);

public sealed record SaveDeliveryRequest(Guid UnitId, DateOnly? DeliveredOn, string? ReceivedBy);

public sealed record DeliveryDto(Guid UnitId, DateOnly? DeliveredOn, string? ReceivedBy);

public sealed record PublicCallDto(string SiteName, MeetingKind Kind, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt, string? SecondPlace,
    IReadOnlyList<string> Agenda);

public sealed record ResidentMeetingDto(Guid Id, MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt,
    string? SecondPlace, IReadOnlyList<string> Agenda, bool DecisionsPublished);
