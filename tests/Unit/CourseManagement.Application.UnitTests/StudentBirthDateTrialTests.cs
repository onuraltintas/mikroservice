using CourseManagement.Application;
using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

// Birth date, trial students and one-time fees (15.12.2026, first real institution: an art and music academy).
public sealed class StudentBirthDateTrialTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    [Theory]
    [InlineData("14.03.2015")]
    [InlineData("14.3.2015")]
    [InlineData("14/03/2015")]
    [InlineData("2015-03-14")]
    [InlineData("14.03.2015 00:00:00")]
    [InlineData("42077")]
    public void ReadsABirthDateAsPeopleAndExcelWriteIt(string cell)
    {
        var row = Assert.Single(StudentCsvImportParser.Parse($"ad;doğum tarihi\nAda;{cell}", Today).Rows);
        Assert.Null(row.Error);
        Assert.Equal(new DateOnly(2015, 3, 14), row.BirthDate);
    }

    [Theory]
    [InlineData("31.02.2015", "gün.ay.yıl")]
    [InlineData("yedi yaş", "gün.ay.yıl")]
    [InlineData("01.01.2030", "1900 ile bugün")]
    [InlineData("01.01.1890", "1900 ile bugün")]
    public void StopsARowWithAWrongBirthDate(string cell, string message)
    {
        var row = Assert.Single(StudentCsvImportParser.Parse($"ad;doğum tarihi\nAda;{cell}", Today).Rows);
        Assert.Contains(message, row.Error);
    }

    [Theory]
    [InlineData("evet", true)]
    [InlineData("E", true)]
    [InlineData("x", true)]
    [InlineData("✓", true)]
    [InlineData("hayır", false)]
    [InlineData("", false)]
    public void ReadsTheTrialColumn(string cell, bool trial)
    {
        var row = Assert.Single(StudentCsvImportParser.Parse($"ad;deneme;telefon\nAda;{cell};555", Today).Rows);
        Assert.Null(row.Error);
        Assert.Equal(trial, row.IsTrial);
    }

    [Fact]
    public void StopsARowWithAnUnclearTrialCell()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad;deneme\nAda;belki", Today).Rows);
        Assert.Contains("evet ya da hayır", row.Error);
    }

    [Fact]
    public void AnOldFileHasNoBirthDateAndNoTrial()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad,e-posta\nAda,ada@ornek.com", Today).Rows);
        Assert.Null(row.BirthDate);
        Assert.False(row.IsTrial);
    }

    [Fact]
    public void AStudentKeepsHisBirthDateAndTrialStateAndLosesTheDateOnErasure()
    {
        var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var student = StudentRecord.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST Öğrenci", null, null, now, null,
            new DateOnly(2018, 5, 1), isTrial: true);
        Assert.Equal(new DateOnly(2018, 5, 1), student.BirthDate);
        Assert.True(student.IsTrial);
        student.SetTrial(false);
        Assert.False(student.IsTrial);
        Assert.Throws<ArgumentOutOfRangeException>(() => student.SetBirthDate(new DateOnly(2027, 1, 1), now));
        Assert.Throws<ArgumentOutOfRangeException>(() => StudentRecord.Create(Guid.NewGuid(), Guid.NewGuid(), "TEST", null, null, now,
            birthDate: new DateOnly(1899, 12, 31)));
        student.AnonymizeIdentity();
        Assert.Null(student.BirthDate);
    }

    [Fact]
    public void AOneTimeFeeIsAModelOfItsOwn()
    {
        var agreement = FeeAgreement.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            FeeModel.OneTime, 750, null, null, null, DateTimeOffset.UtcNow);
        Assert.Equal(5, (int)agreement.Model);
        Assert.Throws<ArgumentException>(() => FeeAgreement.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), FeeModel.OneTime, 750, LessonBillingUnit.Lesson, null, null, DateTimeOffset.UtcNow));
    }
}
