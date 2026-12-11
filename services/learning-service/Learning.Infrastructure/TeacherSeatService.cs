using Learning.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L3.3: a teacher gives maxöğren seats to the students of their classes from their own (or their kurum's) package,
/// and an assignment opens its items only to students who hold a seat of the teacher's pool. Where billing is off, or the
/// admin turned the product's "abonelik iste / öğretmen ve kurumlar paket alsın" switch off, every assignment opens.
/// </summary>
public sealed class TeacherSeatService(LearningDbContext db, ILearningSeatPools pools, IMemoryCache cache) : ITeacherSeats
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    public async Task<TeacherSeats> SeatsAsync(Guid teacherId, CancellationToken cancellationToken)
    {
        var required = await RequiredAsync(teacherId, cancellationToken);
        return await ViewAsync(teacherId, required, required ? await pools.FindAsync(teacherId, cancellationToken) : null, cancellationToken);
    }

    /// <summary>Billing on and the product's "abonelik iste / öğretmen ve kurumlar paket alsın" switch on; remembered for a minute.</summary>
    private async Task<bool> RequiredAsync(Guid teacherId, CancellationToken cancellationToken)
    {
        if (!pools.Enabled) return false;
        return await cache.GetOrCreateAsync(("learning-seats-required", teacherId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Fresh;
            return await pools.RequiredAsync(teacherId, cancellationToken);
        });
    }

    public async Task<SeatChange> GiveAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken)
    {
        if (!await RequiredAsync(teacherId, cancellationToken)) return new(false, "Off", "Bu ortamda koltuk gerekmiyor; ödevler herkese açılır.", await SeatsAsync(teacherId, cancellationToken));
        if (!await MemberAsync(teacherId, studentId, cancellationToken))
            return new(false, "NotMember", "Yalnız sınıflarındaki öğrencilere koltuk verebilirsin.", await SeatsAsync(teacherId, cancellationToken));
        if (await pools.FindAsync(teacherId, cancellationToken) is not { } pool)
            return new(false, "NoPool", NoPool, await ViewAsync(teacherId, true, null, cancellationToken));
        var answer = await pools.AssignAsync(pool, studentId, teacherId, cancellationToken);
        Forget(teacherId);
        return new(answer.Done, answer.Code, Message(answer), await ViewAsync(teacherId, true, answer.Pool ?? pool, cancellationToken));
    }

    public async Task<SeatChange> TakeBackAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken)
    {
        if (!await RequiredAsync(teacherId, cancellationToken)) return new(false, "Off", "Bu ortamda koltuk gerekmiyor.", await SeatsAsync(teacherId, cancellationToken));
        if (await pools.FindAsync(teacherId, cancellationToken) is not { } pool)
            return new(false, "NoPool", NoPool, await ViewAsync(teacherId, true, null, cancellationToken));
        var answer = await pools.ReleaseAsync(pool, studentId, teacherId, cancellationToken);
        Forget(teacherId);
        return new(answer.Done, answer.Code, Message(answer), await ViewAsync(teacherId, true, answer.Pool ?? pool, cancellationToken));
    }

    public async Task<ClassSeatsResult?> GiveClassAsync(Guid teacherId, Guid classId, CancellationToken cancellationToken)
    {
        if (!await db.Classes.AnyAsync(row => row.Id == classId && row.OwnerId == teacherId, cancellationToken)) return null;
        if (!await RequiredAsync(teacherId, cancellationToken)) return new(0, 0, 0, "Bu ortamda koltuk gerekmiyor; ödevler herkese açılır.", await SeatsAsync(teacherId, cancellationToken));
        if (await pools.FindAsync(teacherId, cancellationToken) is not { } pool) return new(0, 0, 0, NoPool, await ViewAsync(teacherId, true, null, cancellationToken));
        var students = await db.ClassMembers.AsNoTracking().Where(member => member.ClassId == classId).OrderBy(member => member.JoinedAt)
            .Select(member => member.StudentId).ToListAsync(cancellationToken);
        int given = 0, had = 0, refused = 0;
        var last = pool;
        foreach (var student in students)
        {
            var answer = await pools.AssignAsync(last, student, teacherId, cancellationToken);
            last = answer.Pool ?? last;
            if (answer.Code == "Assigned") given++;
            else if (answer.Code == "AlreadyAssigned") had++;
            else refused++;
        }
        Forget(teacherId);
        var message = refused == 0
            ? $"{given} öğrenciye koltuk verildi." + (had > 0 ? $" {had} öğrencinin zaten koltuğu vardı." : "")
            : $"{given} öğrenciye koltuk verildi; {refused} öğrenciye yer kalmadı. Ek koltuk alabilir ya da bir koltuğu geri alabilirsin.";
        return new(given, had, refused, message, await ViewAsync(teacherId, true, last, cancellationToken));
    }

    /// <summary>Whether the teacher's pool gives the student a seat now; always true where seats are not required.</summary>
    public async Task<bool> CoversAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken)
    {
        if (!await RequiredAsync(teacherId, cancellationToken)) return true;
        var covered = await cache.GetOrCreateAsync(Key(teacherId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = Fresh;
            var pool = await pools.FindAsync(teacherId, cancellationToken);
            return pool is null || pool.EndsAt <= DateTime.UtcNow ? new HashSet<Guid>()
                : pool.Seats.Where(seat => seat.IsCovered && !seat.IsSuspended).Select(seat => seat.UserId).ToHashSet();
        });
        return covered!.Contains(studentId);
    }

    private const string NoPool = "maxöğren koltuk paketin yok. Öğrencilerine konu ve test açmak için Abonelik sayfasından bir öğretmen ya da kurum paketi al.";

    private static string Message(LearningSeatAnswer answer) => answer.Code switch
    {
        "Assigned" => "Koltuk verildi; öğrenci maxöğren'e girebilir.",
        "AlreadyAssigned" => "Öğrencinin zaten koltuğu var.",
        "Released" => "Koltuk geri alındı. Bir koltuk ayda en çok bir kez başka bir öğrenciye geçer.",
        "NotAssigned" => "Bu öğrencinin koltuğu yok.",
        "PoolFull" => "Koltukların dolu. Ek koltuk alabilir ya da bir koltuğu geri alabilirsin.",
        "TransferWait" => "Boş görünen yer, bu ay geri alınan bir koltuğa ait. Koltuk ayda en çok bir kez başka bir öğrenciye geçer; "
            + (answer.Pool?.Seats.Where(seat => seat.HoldsPlaceUntil is not null).Min(seat => seat.HoldsPlaceUntil) is { } until
                ? $"yer {until.AddHours(3):dd.MM.yyyy} tarihinde boşalır."
                : "yer ay dolunca boşalır."),
        "NoPool" => NoPool,
        _ => "Koltuk değiştirilemedi."
    };

    private async Task<bool> MemberAsync(Guid teacherId, Guid studentId, CancellationToken cancellationToken) =>
        await (from member in db.ClassMembers join klass in db.Classes on member.ClassId equals klass.Id
               where klass.OwnerId == teacherId && member.StudentId == studentId select member.Id).AnyAsync(cancellationToken);

    private async Task<TeacherSeats> ViewAsync(Guid teacherId, bool required, LearningSeatPool? pool, CancellationToken cancellationToken)
    {
        var members = await (from member in db.ClassMembers.AsNoTracking() join klass in db.Classes.AsNoTracking() on member.ClassId equals klass.Id
                             where klass.OwnerId == teacherId select new { member.StudentId, member.DisplayName }).ToListAsync(cancellationToken);
        var seats = pool?.Seats.ToDictionary(seat => seat.UserId) ?? [];
        var students = members.GroupBy(row => row.StudentId).Select(group =>
            {
                seats.TryGetValue(group.Key, out var seat);
                return new SeatStudent(group.Key, group.First().DisplayName, seat is { IsSuspended: false }, seat is { IsSuspended: false, IsCovered: true }, seat?.HoldsPlaceUntil);
            })
            .OrderBy(row => row.Name, StringComparer.Create(new("tr-TR"), true)).ToArray();
        return new TeacherSeats(required, pool?.Owner, pool?.PlanName, pool?.EndsAt, pool?.Capacity ?? 0, pool?.Used ?? 0, pool?.Waiting ?? 0, students);
    }

    private void Forget(Guid teacherId) => cache.Remove(Key(teacherId));
    private static (string, Guid) Key(Guid teacherId) => ("learning-seats", teacherId);
}
