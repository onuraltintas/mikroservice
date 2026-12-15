using Microsoft.VisualBasic.FileIO;

namespace CourseManagement.Application;

/// <summary>
/// One student row. The optional cells (15.12.2026) are read as written; the service resolves the group and the teacher
/// against the workspace and checks the guardian's e-mail address.
/// </summary>
public sealed record StudentCsvImportRow(int RowNumber, string DisplayName, string? Email, string? PhoneNumber, string? Error,
    string? Group = null, string? Teacher = null, string? GuardianName = null, string? GuardianEmail = null,
    string? GuardianPhone = null, string? Relationship = null, DateOnly? BirthDate = null, bool IsTrial = false)
{
    public bool IsValid => Error is null;
    public bool HasGuardian => GuardianName is not null || GuardianEmail is not null || GuardianPhone is not null || Relationship is not null;
}

public sealed record StudentCsvImportDocument(IReadOnlyList<StudentCsvImportRow> Rows);

public sealed class StudentCsvImportParseException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public static class StudentCsvImportParser
{
    public const int MaximumCsvLength = 1_000_000;
    public const int MaximumRows = 500;

    public static StudentCsvImportDocument Parse(string? csv) => Parse(csv, DateOnly.FromDateTime(DateTime.UtcNow));

    /// <summary><paramref name="today"/>: a birth date after it is an error.</summary>
    public static StudentCsvImportDocument Parse(string? csv, DateOnly today)
    {
        if (string.IsNullOrEmpty(csv)) throw new StudentCsvImportParseException("StudentImport.EmptyFile");
        if (csv.Length > MaximumCsvLength) throw new StudentCsvImportParseException("StudentImport.FileTooLarge");

        var text = csv.TrimStart('\uFEFF');
        using var reader = new StringReader(text);
        using var parser = new TextFieldParser(reader)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(Delimiter(text));

        string[]? headers;
        try
        {
            headers = parser.ReadFields();
        }
        catch (MalformedLineException)
        {
            throw new StudentCsvImportParseException("StudentImport.MalformedCsv");
        }

        if (headers is null || headers.Length == 0)
            throw new StudentCsvImportParseException("StudentImport.InvalidHeader");

        var normalizedHeaders = headers.Select(Column).ToArray();
        var known = normalizedHeaders.Where(header => header is not null).ToArray();
        if (known.Distinct(StringComparer.Ordinal).Count() != known.Length || !known.Contains(DisplayName, StringComparer.Ordinal))
            throw new StudentCsvImportParseException("StudentImport.InvalidHeader");

        var displayNameIndex = Array.IndexOf(normalizedHeaders, DisplayName);
        var emailIndex = Array.IndexOf(normalizedHeaders, Email);
        var phoneIndex = Array.IndexOf(normalizedHeaders, Phone);
        var groupIndex = Array.IndexOf(normalizedHeaders, Group);
        var teacherIndex = Array.IndexOf(normalizedHeaders, Teacher);
        var guardianNameIndex = Array.IndexOf(normalizedHeaders, GuardianName);
        var guardianEmailIndex = Array.IndexOf(normalizedHeaders, GuardianEmail);
        var guardianPhoneIndex = Array.IndexOf(normalizedHeaders, GuardianPhone);
        var relationshipIndex = Array.IndexOf(normalizedHeaders, Relationship);
        var birthDateIndex = Array.IndexOf(normalizedHeaders, BirthDate);
        var trialIndex = Array.IndexOf(normalizedHeaders, Trial);
        var rows = new List<StudentCsvImportRow>();
        while (!parser.EndOfData)
        {
            string[]? fields;
            try
            {
                fields = parser.ReadFields();
            }
            catch (MalformedLineException)
            {
                throw new StudentCsvImportParseException("StudentImport.MalformedCsv");
            }

            if (fields is null || fields.All(string.IsNullOrWhiteSpace)) continue;
            if (rows.Count == MaximumRows) throw new StudentCsvImportParseException("StudentImport.TooManyRows");

            var rowNumber = rows.Count + 2;
            if (fields.Length != normalizedHeaders.Length)
            {
                rows.Add(new StudentCsvImportRow(rowNumber, string.Empty, null, null, "Satırdaki sütun sayısı başlıkla eşleşmiyor."));
                continue;
            }

            var displayName = fields[displayNameIndex].Trim();
            var email = Optional(fields, emailIndex)?.ToLowerInvariant();
            var phoneNumber = Optional(fields, phoneIndex);
            var group = Optional(fields, groupIndex);
            var teacher = Optional(fields, teacherIndex);
            var guardianName = Optional(fields, guardianNameIndex);
            var guardianEmail = Optional(fields, guardianEmailIndex)?.ToLowerInvariant();
            var guardianPhone = Optional(fields, guardianPhoneIndex);
            var relationship = Optional(fields, relationshipIndex);
            var birthDateText = Optional(fields, birthDateIndex);
            var birthDate = ParseBirthDate(birthDateText);
            var trialText = Optional(fields, trialIndex);
            var trial = ParseYesNo(trialText);
            var hasGuardian = guardianName is not null || guardianEmail is not null || guardianPhone is not null || relationship is not null;
            var error = displayName.Length < 1 ? "Öğrenci adı boş; ad sütununu doldurun."
                : displayName.Length > 200 ? "Öğrenci adı en fazla 200 karakter olabilir."
                : email?.Length > 320 ? "E-posta en fazla 320 karakter olabilir."
                : phoneNumber?.Length > 40 ? "Telefon en fazla 40 karakter olabilir."
                : group?.Length > 200 ? "Grup adı en fazla 200 karakter olabilir."
                : teacher?.Length > 320 ? "Öğretmen en fazla 320 karakter olabilir."
                : hasGuardian && guardianName is null ? "Veli adı boş; veli adı sütununu doldurun."
                : guardianName?.Length > 200 ? "Veli adı en fazla 200 karakter olabilir."
                : guardianEmail?.Length > 320 ? "Veli e-postası en fazla 320 karakter olabilir."
                : guardianPhone?.Length > 40 ? "Veli telefonu en fazla 40 karakter olabilir."
                : relationship is not null && ParseRelationship(relationship) is null ? "Yakınlık anne, baba, veli, vasi ya da diğer olmalı."
                : birthDateText is not null && birthDate is null ? "Doğum tarihi gün.ay.yıl biçiminde olmalı (ör. 14.03.2015)."
                : birthDate < new DateOnly(1900, 1, 1) || birthDate > today ? "Doğum tarihi 1900 ile bugün arasında olmalı."
                : trialText is not null && trial is null ? "Deneme sütunu evet ya da hayır olmalı."
                : null;
            rows.Add(new StudentCsvImportRow(rowNumber, displayName, email, phoneNumber, error,
                group, teacher, guardianName, guardianEmail, guardianPhone, relationship, birthDate, trial ?? false));
        }

        return new StudentCsvImportDocument(rows);
    }

    private const string DisplayName = "displayname";
    private const string Email = "email";
    private const string Phone = "phonenumber";
    private const string Group = "group";
    private const string Teacher = "teacher";
    private const string GuardianName = "guardianname";
    private const string GuardianEmail = "guardianemail";
    private const string GuardianPhone = "guardianphone";
    private const string Relationship = "relationship";
    private const string BirthDate = "birthdate";
    private const string Trial = "trial";

    private static readonly string[] BirthDateFormats =
        ["d.M.yyyy", "dd.MM.yyyy", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "yyyy-MM-dd", "yyyy-M-d", "d.M.yy", "dd.MM.yy"];

    /// <summary>
    /// A birth date as people write it in Turkey ("14.03.2015", "14/3/2015", "2015-03-14"), or as Excel stores a date cell
    /// (days since 30.12.1899, e.g. "42077"); null when the text is none of these (15.12.2026).
    /// </summary>
    public static DateOnly? ParseBirthDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = text.Trim();
        // An Excel date cell, maybe with a time part ("42077.5").
        if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var serial)
            && serial >= 1 && serial < 2_958_466 && !value.Contains('-') && !value.Contains('/') && value.Count(letter => letter == '.') <= 1
            && (value.IndexOf('.') is < 0 or > 4))
            return new DateOnly(1899, 12, 30).AddDays((int)Math.Floor(serial));
        // "14.03.2015 00:00" from a CSV saved by Excel.
        var datePart = value.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return DateOnly.TryParseExact(datePart, BirthDateFormats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>"evet", "e", "x", "1", "var" (and English yes/true) is yes; "hayır", "h", "0", "yok" is no; else null.</summary>
    public static bool? ParseYesNo(string? text) => text?.Trim() is "✓" or "✔" ? true : Fold(text ?? string.Empty) switch
    {
        "evet" or "e" or "x" or "1" or "var" or "yes" or "true" or "deneme" => true,
        "hayir" or "h" or "0" or "yok" or "no" or "false" or "" => false,
        _ => null
    };

    /// <summary>
    /// The relationship a cell names, as the value of the domain's GuardianRelationship (Parent 1, Mother 2, Father 3,
    /// LegalGuardian 4, Other 5), or null when the text is not one of them. An empty cell means "veli".
    /// </summary>
    public static int? ParseRelationship(string? text) => Fold(text ?? string.Empty) switch
    {
        "" or "veli" => 1,
        "anne" => 2,
        "baba" => 3,
        "vasi" or "yasalvasi" => 4,
        "diger" => 5,
        _ => null
    };

    /// <summary>
    /// Header names the panel tells people to write ("ad, e-posta, telefon") and the English API names. Since 15.12.2026
    /// the group, the one-to-one teacher and the guardian are read too; any other column (a school class, a note) is left
    /// out, so an Excel list can be sent as it is (20.11.2026 live test). "Sınıf" is not read as a group on purpose: it is
    /// usually the school class, and a value that matches no group would stop the whole import.
    /// </summary>
    private static readonly Dictionary<string, string> Columns = new(StringComparer.Ordinal)
    {
        ["displayname"] = DisplayName, ["name"] = DisplayName, ["ad"] = DisplayName, ["adi"] = DisplayName, ["adsoyad"] = DisplayName,
        ["adisoyadi"] = DisplayName, ["adsoyadi"] = DisplayName, ["isim"] = DisplayName, ["isimsoyisim"] = DisplayName,
        ["ogrenci"] = DisplayName, ["ogrenciadi"] = DisplayName, ["ogrenciadisoyadi"] = DisplayName,
        ["email"] = Email, ["eposta"] = Email, ["mail"] = Email, ["epostaadresi"] = Email,
        ["phonenumber"] = Phone, ["phone"] = Phone, ["telefon"] = Phone, ["tel"] = Phone, ["telefonnumarasi"] = Phone,
        ["gsm"] = Phone, ["cep"] = Phone, ["ceptelefonu"] = Phone,
        ["grup"] = Group, ["grupadi"] = Group, ["group"] = Group,
        ["ogretmen"] = Teacher, ["ogretmenadi"] = Teacher, ["ogretmeneposta"] = Teacher, ["birebirogretmen"] = Teacher, ["teacher"] = Teacher,
        ["veli"] = GuardianName, ["veliadi"] = GuardianName, ["veliadisoyadi"] = GuardianName, ["veliadsoyad"] = GuardianName,
        ["velieposta"] = GuardianEmail, ["veliemail"] = GuardianEmail, ["velimail"] = GuardianEmail, ["veliepostaadresi"] = GuardianEmail,
        ["velitelefon"] = GuardianPhone, ["velitelefonu"] = GuardianPhone, ["velitel"] = GuardianPhone, ["veligsm"] = GuardianPhone,
        ["velicep"] = GuardianPhone,
        ["yakinlik"] = Relationship, ["yakinlikderecesi"] = Relationship, ["veliyakinlik"] = Relationship, ["veliyakinligi"] = Relationship,
        ["dogumtarihi"] = BirthDate, ["dogumtarih"] = BirthDate, ["dogum"] = BirthDate, ["dt"] = BirthDate, ["birthdate"] = BirthDate,
        ["deneme"] = Trial, ["denemedersi"] = Trial, ["denemeogrencisi"] = Trial, ["trial"] = Trial
    };

    /// <summary>The column a header names, or null for a column the import does not read.</summary>
    private static string? Column(string header) => Columns.GetValueOrDefault(Fold(header));

    /// <summary>Lower case, Turkish letters folded, letters and digits only ("Veli E-posta" → "velieposta").</summary>
    private static string Fold(string text) =>
        new(text.Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))
            .Select(letter => letter switch { 'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u', _ => letter })
            .Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Excel in Turkish saves CSV with semicolons; the first line shows which separator the file uses.</summary>
    private static string Delimiter(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        var first = end < 0 ? text : text[..end];
        var semicolons = first.Count(letter => letter == ';');
        var tabs = first.Count(letter => letter == '\t');
        var commas = first.Count(letter => letter == ',');
        return semicolons > commas && semicolons >= tabs ? ";" : tabs > commas ? "\t" : ",";
    }

    private static string? Optional(string[] fields, int index)
    {
        if (index < 0 || string.IsNullOrWhiteSpace(fields[index])) return null;
        return fields[index].Trim();
    }
}
