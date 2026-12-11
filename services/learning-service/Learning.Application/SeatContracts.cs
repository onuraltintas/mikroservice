namespace Learning.Application;

/// <summary>A student of the teacher's classes and their maxöğren seat.</summary>
public sealed record SeatStudent(Guid StudentId, string Name, bool HasSeat, bool Covered, DateTime? HoldsPlaceUntil);

/// <summary>
/// ADR-004 L3.3: the seats a teacher gives. <paramref name="Required"/> is false where billing is off (development): every
/// assignment opens then. <paramref name="Owner"/> is "Öğretmen" for the teacher's own package or the kurum's name.
/// </summary>
public sealed record TeacherSeats(bool Required, string? Owner, string? PlanName, DateTime? EndsAt, int Capacity, int Used, int Waiting,
    IReadOnlyList<SeatStudent> Students);

/// <summary><paramref name="Code"/>: Assigned, AlreadyAssigned, Released, NotAssigned, NoPool, PoolFull, TransferWait, NotMember, Off.</summary>
public sealed record SeatChange(bool Done, string Code, string Message, TeacherSeats Seats);

public sealed record ClassSeatsResult(int Given, int AlreadyHad, int Refused, string Message, TeacherSeats Seats);

/// <summary>A teacher's (or their kurum's) maxöğren seat package as the billing service keeps it.</summary>
public sealed record LearningSeatPool(Guid? OwnerUserId, Guid? OrganizationId, string Owner, string PlanName, DateTime EndsAt, int Capacity, int Used,
    int Waiting, IReadOnlyList<LearningSeat> Seats);

public sealed record LearningSeat(Guid UserId, bool IsSuspended, bool IsCovered, DateTime? HoldsPlaceUntil);

public sealed record LearningSeatAnswer(bool Done, string Code, LearningSeatPool? Pool);

/// <summary>The billing service's seat pools for maxöğren (product "learning").</summary>
public interface ILearningSeatPools
{
    bool Enabled { get; }
    /// <summary>
    /// Whether teachers need seats now: the billing product's "Bu üründe abonelik iste" or "Öğretmen ve kurumlar paket alsın" switch for maxöğren, as the
    /// admin sets it on the Abonelik page (11.12.2026, like Koçluk). False where billing is off. When billing cannot be asked the
    /// answer is true: a seat is never assumed.
    /// </summary>
    Task<bool> RequiredAsync(Guid teacherId, CancellationToken cancellationToken);
    /// <summary>The teacher's own pool, otherwise the first running pool of a kurum the teacher administers; null when none.</summary>
    Task<LearningSeatPool?> FindAsync(Guid teacherId, CancellationToken cancellationToken);
    Task<LearningSeatAnswer> AssignAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken);
    Task<LearningSeatAnswer> ReleaseAsync(LearningSeatPool pool, Guid studentId, Guid actorId, CancellationToken cancellationToken);
}

public interface ITeacherSeats
{
    Task<TeacherSeats> SeatsAsync(Guid teacherId, CancellationToken cancellationToken);
    Task<SeatChange> GiveAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken);
    Task<SeatChange> TakeBackAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken);
    Task<ClassSeatsResult?> GiveClassAsync(Guid teacherId, Guid classId, CancellationToken cancellationToken);
}
