using Identity.Domain.Entities;
using Identity.Domain.Enums;
using Identity.Infrastructure.Persistence;
using Identity.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.IntegrationTests;

/// <summary>What the billing service asks Identity before it lets somebody buy for an institution.</summary>
public sealed class BillingAdministeredInstitutionsTests
{
    [Fact]
    public async Task Only_active_admins_of_active_institutions_are_named_once_per_institution()
    {
        await using var context = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var school = Institution.Create("B Okulu", InstitutionType.School);
        var course = Institution.Create("A Kursu", InstitutionType.School);
        var closed = Institution.Create("Kapalı Kurum", InstitutionType.School);
        closed.Deactivate();
        var admin = User.Create(Guid.NewGuid(), "admin@billing.test", "Kurum", "Yöneticisi");
        var former = User.Create(Guid.NewGuid(), "former@billing.test", "Eski", "Yönetici");
        var teacher = User.Create(Guid.NewGuid(), "teacher@billing.test", "Bir", "Öğretmen");
        var removed = InstitutionAdmin.Create(former.Id, school.Id, InstitutionAdminRole.Owner, PlatformProduct.Coaching);
        removed.Deactivate();
        context.Institutions.AddRange(school, course, closed);
        context.Users.AddRange(admin, former, teacher);
        context.InstitutionAdmins.AddRange(
            // The same institution in two products is one institution, and one billing account.
            InstitutionAdmin.Create(admin.Id, school.Id, InstitutionAdminRole.Owner, PlatformProduct.Coaching),
            InstitutionAdmin.Create(admin.Id, school.Id, InstitutionAdminRole.Owner, PlatformProduct.SpeedReading),
            InstitutionAdmin.Create(admin.Id, course.Id, InstitutionAdminRole.Owner, PlatformProduct.Coaching),
            InstitutionAdmin.Create(admin.Id, closed.Id, InstitutionAdminRole.Owner, PlatformProduct.Coaching),
            removed);
        await context.SaveChangesAsync();
        var repository = new InstitutionRepository(context);

        var administered = await repository.GetAdministeredInstitutionsAsync(admin.Id, CancellationToken.None);

        Assert.Equal([(course.Id, "A Kursu"), (school.Id, "B Okulu")], administered.Select(item => (item.Id, item.Name)));
        Assert.Empty(await repository.GetAdministeredInstitutionsAsync(former.Id, CancellationToken.None));
        Assert.Empty(await repository.GetAdministeredInstitutionsAsync(teacher.Id, CancellationToken.None));
    }

    [Fact]
    public async Task A_teacher_is_named_with_the_active_institution_of_their_active_profile()
    {
        await using var context = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var school = Institution.Create("C Okulu", InstitutionType.School);
        var closed = Institution.Create("Kapalı", InstitutionType.School);
        closed.Deactivate();
        var teacher = User.Create(Guid.NewGuid(), "ogretmen@billing.test", "Ayşe", "Öğretmen");
        var other = User.Create(Guid.NewGuid(), "diger@billing.test", "Can", "Öğretmen");
        var independent = User.Create(Guid.NewGuid(), "bagimsiz@billing.test", "Ece", "Öğretmen");
        context.Institutions.AddRange(school, closed);
        context.Users.AddRange(teacher, other, independent);
        context.TeacherProfiles.AddRange(TeacherProfile.Create(teacher.Id, "Ayşe", "Öğretmen", school.Id),
            TeacherProfile.Create(other.Id, "Can", "Öğretmen", closed.Id), TeacherProfile.Create(independent.Id, "Ece", "Öğretmen"));
        await context.SaveChangesAsync();
        var repository = new InstitutionRepository(context);

        Assert.Equal([(school.Id, "C Okulu")], (await repository.GetTeachingInstitutionsAsync(teacher.Id, CancellationToken.None)).Select(item => (item.Id, item.Name)));
        Assert.Empty(await repository.GetTeachingInstitutionsAsync(other.Id, CancellationToken.None));
        Assert.Empty(await repository.GetTeachingInstitutionsAsync(independent.Id, CancellationToken.None));
    }

    [Fact]
    public async Task A_student_is_named_with_the_active_institution_of_their_profile()
    {
        await using var context = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var school = Institution.Create("D Okulu", InstitutionType.School);
        var student = User.Create(Guid.NewGuid(), "ogrenci@billing.test", "Ada", "Öğrenci");
        var alone = User.Create(Guid.NewGuid(), "yalniz@billing.test", "Ece", "Öğrenci");
        context.Institutions.Add(school);
        context.Users.AddRange(student, alone);
        context.StudentProfiles.AddRange(StudentProfile.Create(student.Id, "Ada", "Öğrenci", school.Id), StudentProfile.Create(alone.Id, "Ece", "Öğrenci"));
        await context.SaveChangesAsync();
        var repository = new InstitutionRepository(context);

        Assert.Equal([(school.Id, "D Okulu")], (await repository.GetStudentInstitutionsAsync(student.Id, CancellationToken.None)).Select(item => (item.Id, item.Name)));
        Assert.Empty(await repository.GetStudentInstitutionsAsync(alone.Id, CancellationToken.None));
    }

    [Fact]
    public void The_endpoint_is_reachable_only_with_the_internal_service_key()
    {
        var action = typeof(Identity.API.Controllers.InternalBillingController).GetMethod(nameof(Identity.API.Controllers.InternalBillingController.AdministeredInstitutions))!;
        Assert.Contains(action.GetCustomAttributes(inherit: true), attribute => attribute is Identity.API.InternalServiceKeyAttribute);
        var teaching = typeof(Identity.API.Controllers.InternalBillingController).GetMethod(nameof(Identity.API.Controllers.InternalBillingController.TeachingInstitutions))!;
        Assert.Contains(teaching.GetCustomAttributes(inherit: true), attribute => attribute is Identity.API.InternalServiceKeyAttribute);
        var route = (Microsoft.AspNetCore.Mvc.RouteAttribute)typeof(Identity.API.Controllers.InternalBillingController)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), inherit: true).Single();
        Assert.Equal("api/internal/billing", route.Template);
    }
}
