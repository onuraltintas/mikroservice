using CourseManagement.Application;

namespace CourseManagement.Application.UnitTests;

// Group, one-to-one teacher and guardian columns of the student import (15.12.2026).
public sealed class StudentCsvImportColumnsTests
{
    [Fact]
    public void ReadsGroupTeacherAndGuardianColumnsWithTurkishHeaders()
    {
        var result = StudentCsvImportParser.Parse(
            "Ad Soyad;E-posta;Telefon;Grup;Öğretmen;Veli Adı;Veli E-posta;Veli Telefonu;Yakınlık\n"
            + "Ayşe Yılmaz;ayse@ornek.com;0532 111 22 33;8-A;Mehmet Hoca;Fatma Yılmaz;FATMA@ORNEK.COM;0532 999 88 77;Anne");

        var row = Assert.Single(result.Rows);
        Assert.Null(row.Error);
        Assert.Equal("8-A", row.Group);
        Assert.Equal("Mehmet Hoca", row.Teacher);
        Assert.Equal("Fatma Yılmaz", row.GuardianName);
        Assert.Equal("fatma@ornek.com", row.GuardianEmail);
        Assert.Equal("0532 999 88 77", row.GuardianPhone);
        Assert.Equal("Anne", row.Relationship);
        Assert.True(row.HasGuardian);
    }

    [Fact]
    public void KeepsTheOldThreeColumnFileUnchanged()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad,e-posta,telefon\nAda,ada@ornek.com,555").Rows);
        Assert.Null(row.Error);
        Assert.Null(row.Group);
        Assert.Null(row.Teacher);
        Assert.False(row.HasGuardian);
    }

    [Fact]
    public void DoesNotReadASchoolClassColumnAsAGroup()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad;sınıf\nAda;8-A").Rows);
        Assert.Null(row.Error);
        Assert.Null(row.Group);
    }

    [Fact]
    public void AGuardianWithoutANameIsAnError()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad;veli telefonu\nAda;0532 000 00 00").Rows);
        Assert.Equal("Veli adı boş; veli adı sütununu doldurun.", row.Error);
    }

    [Fact]
    public void AnUnknownRelationshipIsAnError()
    {
        var row = Assert.Single(StudentCsvImportParser.Parse("ad;veli adı;yakınlık\nAda;Fatma;teyze").Rows);
        Assert.Equal("Yakınlık anne, baba, veli, vasi ya da diğer olmalı.", row.Error);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("Veli", 1)]
    [InlineData("ANNE", 2)]
    [InlineData("baba", 3)]
    [InlineData("Yasal vasi", 4)]
    [InlineData("vasi", 4)]
    [InlineData("Diğer", 5)]
    [InlineData("dede", null)]
    public void ParsesRelationships(string? text, int? expected) =>
        Assert.Equal(expected, StudentCsvImportParser.ParseRelationship(text));
}
