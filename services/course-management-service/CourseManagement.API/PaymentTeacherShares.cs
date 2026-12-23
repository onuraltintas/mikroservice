using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseManagement.API;

/// <summary>
/// Whose students paid: a lesson's fee belongs to the lesson's teacher; any other fee to the teacher of the student's group
/// in that course (several: evenly), or else to the student's one-to-one teacher. Money without a fee belongs to nobody.
/// </summary>
internal static class PaymentTeacherShares
{
    public static async Task<IReadOnlyList<PaymentTeacherShare>> ResolveAsync(CourseManagementDbContext db, Guid workspaceId,
        IReadOnlyCollection<(Guid PaymentId, Guid InstallmentId, decimal Amount)> allocations, CancellationToken ct)
    {
        if (allocations.Count == 0) return [];
        var installmentIds = allocations.Select(item => item.InstallmentId).Distinct().ToArray();
        var fees = await (from installment in db.Installments.AsNoTracking()
            join agreement in db.FeeAgreements.AsNoTracking() on installment.FeeAgreementId equals agreement.Id
            where installment.WorkspaceId == workspaceId && Enumerable.Contains(installmentIds, installment.Id)
            select new { installment.Id, installment.StudentId, agreement.CourseId,
                LessonTeacher = db.LessonSessions.Where(lesson => lesson.Id == installment.SourceLessonId).Select(lesson => (Guid?)lesson.TeacherUserId).FirstOrDefault(),
                OneToOneTeacher = db.Students.Where(student => student.Id == installment.StudentId).Select(student => student.OneToOneTeacherUserId).FirstOrDefault() })
            .ToDictionaryAsync(item => item.Id, ct);
        var studentIds = fees.Values.Select(item => item.StudentId).Distinct().ToArray();
        var groups = await (from enrollment in db.Enrollments.AsNoTracking()
            join courseGroup in db.Groups.AsNoTracking() on enrollment.GroupId equals courseGroup.Id
            where enrollment.WorkspaceId == workspaceId && Enumerable.Contains(studentIds, enrollment.StudentId)
            select new { enrollment.StudentId, courseGroup.CourseId, courseGroup.TeacherUserId, enrollment.Status }).ToListAsync(ct);

        return allocations.SelectMany(allocation =>
            {
                if (!fees.TryGetValue(allocation.InstallmentId, out var fee)) return [];
                var own = groups.Where(item => item.StudentId == fee.StudentId && item.CourseId == fee.CourseId).ToArray();
                var active = own.Where(item => item.Status == EnrollmentStatus.Active).ToArray();
                Guid[] teachers = fee.LessonTeacher is Guid lessonTeacher ? [lessonTeacher]
                    : active.Length > 0 ? active.Select(item => item.TeacherUserId).ToArray()
                    : fee.OneToOneTeacher is Guid oneToOne ? [oneToOne]
                    : own.Select(item => item.TeacherUserId).ToArray(); // The student left the group and pays what is still owed.
                return TeacherPay.Split(allocation.Amount, teachers).Select(part => (allocation.PaymentId, part.TeacherUserId, part.Amount));
            })
            .GroupBy(item => (item.PaymentId, item.TeacherUserId))
            .Select(group => PaymentTeacherShare.Create(workspaceId, group.Key.PaymentId, group.Key.TeacherUserId, group.Sum(item => item.Amount)))
            .ToArray();
    }
}
