namespace Curriculum.Domain;

/// <summary>One section of an exam as practice exams are entered (Türkçe 40, Temel Matematik 40, ...).</summary>
public sealed record ExamFormatSection(string Code, string Name, int QuestionCount);

/// <summary>
/// The structure of an exam: its sections and question counts, and how many wrong answers cancel a correct one (0: wrong
/// answers do not count). Moved from Koçluk's PracticeExamRules with the same codes (ADR-003, B2, 07.12.2026): the shape of
/// an exam describes the curriculum; the student's practice results stay in Koçluk.
/// </summary>
public sealed record ExamFormat(string Code, string Name, int WrongAnswerDivisor, IReadOnlyList<ExamFormatSection> Sections);

/// <summary>Standard exam formats, based on the 2026 MEB/ÖSYM guides.</summary>
public static class ExamFormats
{
    /// <summary>correct − wrong / divisor, rounded to hundredths; a divisor of 0 means wrong answers cost nothing.</summary>
    public static decimal Net(int correct, int wrong, int divisor) =>
        decimal.Round(divisor == 0 ? correct : correct - wrong / (decimal)divisor, 2, MidpointRounding.AwayFromZero);

    public static bool IsLanguageExam(string examCode) => examCode == "YDS_EN" || examCode.StartsWith("YOKDIL_", StringComparison.Ordinal);

    public static IReadOnlyList<ExamFormat> All { get; } = Array.AsReadOnly(new ExamFormat[] {
        new("LGS", "LGS", 3, Array.AsReadOnly(new ExamFormatSection[] {
            new("TUR", "Türkçe", 20), new("MAT", "Matematik", 20), new("FEN", "Fen Bilimleri", 20),
            new("INK", "T.C. İnkılap Tarihi ve Atatürkçülük", 10), new("DIN", "Din Kültürü ve Ahlak Bilgisi", 10), new("ENG", "İngilizce", 10) })),
        new("TYT", "TYT", 4, Array.AsReadOnly(new ExamFormatSection[] {
            new("TUR", "Türkçe", 40), new("MAT", "Temel Matematik", 40), new("TAR", "Tarih", 5), new("COG", "Coğrafya", 5),
            new("FEL", "Felsefe", 5), new("DIN", "Din Kültürü ve Ahlak Bilgisi", 5), new("FIZ", "Fizik", 7), new("KIM", "Kimya", 7), new("BIO", "Biyoloji", 6) })),
        new("AYT_SAY", "AYT, Sayısal", 4, Array.AsReadOnly(new ExamFormatSection[] {
            new("MAT", "Matematik", 40), new("FIZ", "Fizik", 14), new("KIM", "Kimya", 13), new("BIO", "Biyoloji", 13) })),
        new("AYT_EA", "AYT, Eşit Ağırlık", 4, Array.AsReadOnly(new ExamFormatSection[] {
            new("MAT", "Matematik", 40), new("EDB", "Türk Dili ve Edebiyatı", 24), new("TAR1", "Tarih-1", 10), new("COG1", "Coğrafya-1", 6) })),
        new("AYT_SOZ", "AYT, Sözel", 4, Array.AsReadOnly(new ExamFormatSection[] {
            new("EDB", "Türk Dili ve Edebiyatı", 24), new("TAR1", "Tarih-1", 10), new("COG1", "Coğrafya-1", 6),
            new("TAR2", "Tarih-2", 11), new("COG2", "Coğrafya-2", 11), new("FEL", "Felsefe Grubu", 12), new("DIN", "Din Kültürü ve Ahlak Bilgisi", 6) })),
        new("YDT_EN", "YDT, İngilizce", 4, Array.AsReadOnly(new ExamFormatSection[] { new("ENG", "İngilizce", 80) })),
        // KM1 (01.11.2026). AGS: 80 questions (ÖSYM, 2026-MEB-AGS konu dağılımı, 08.01.2026,
        // https://dokuman.osym.gov.tr/pdfdokuman/2026/MEB-AGS/konudagilimi08012026.pdf: "AGS Konuları (80 soru)", weights
        // Sözel Yetenek %18,75, Sayısal Yetenek %18,75, Tarih %7,5, Türkiye Coğrafyası %7,5, Eğitim Bilimleri ve Türk Millî
        // Eğitim Sistemi %37,5, Mevzuat %10 → 15/15/6/6/30/8). Wrong answers: "Doğru cevap sayısından yanlış cevap sayısının
        // dörtte biri çıkarılarak ... ham puanı bulunacaktır" (ÖSYM, 2025-MEB-AGS konu dağılımı,
        // https://dokuman.osym.gov.tr/pdfdokuman/2025/MEB-AGS/konudagilimi16012025.pdf).
        new("AGS", "AGS", 4, Array.AsReadOnly(new ExamFormatSection[] {
            new("SOZ", "Sözel Yetenek", 15), new("SAY", "Sayısal Yetenek", 15), new("TAR", "Tarih", 6), new("COG", "Türkiye Coğrafyası", 6),
            new("EGT", "Eğitim Bilimleri ve Türk Millî Eğitim Sistemi", 30), new("MEV", "Mevzuat", 8) })),
        // ÖABT: 50 questions per field ("AGS'de 80; ÖABT'de 50 çoktan seçmeli sorudan oluşan testler", same 2025 document; MEB
        // 2026 announcement "soru sayısı ... toplam 50"), same quarter rule. The 17 fields are listed in the 2026-MEB-AGS
        // Başvuru Kılavuzu, section 22 (https://dokuman.osym.gov.tr/web/2026/7/basvuru-kilavuzu-p9djhk-30105733.pdf). The guide
        // gives no fixed Alan Bilgisi / Alan Eğitimi question counts (only topic weights for a few fields), so one section.
        Oabt("OABT_TUR", "Türkçe"), Oabt("OABT_IMAT", "İlköğretim Matematik"), Oabt("OABT_FEN", "Fen Bilimleri"),
        Oabt("OABT_SOS", "Sosyal Bilgiler"), Oabt("OABT_TDE", "Türk Dili ve Edebiyatı"), Oabt("OABT_TAR", "Tarih"),
        Oabt("OABT_COG", "Coğrafya"), Oabt("OABT_MAT", "Matematik"), Oabt("OABT_FIZ", "Fizik"),
        Oabt("OABT_KIM", "Kimya/Kimya Teknolojisi"), Oabt("OABT_BIO", "Biyoloji"),
        Oabt("OABT_DIN", "Din Kültürü ve Ahlâk Bilgisi / İmam-Hatip Lisesi Meslek Dersleri"), Oabt("OABT_REH", "Rehberlik"),
        Oabt("OABT_SINIF", "Sınıf Öğretmenliği"), Oabt("OABT_OKUL", "Okul Öncesi"), Oabt("OABT_BED", "Beden Eğitimi"),
        Oabt("OABT_OZEL", "Özel Eğitim"),
        // YDS: "çoktan seçmeli 80 sorudan oluşan testler" (2026-YDS/1 Kılavuzu, section 3,
        // https://dokuman.osym.gov.tr/pdfdokuman/2026/YDS-1/kilavuz_yd1d18022026.pdf). Wrong answers do not count: "yalnız doğru
        // cevaplar dikkate alınır, yanlış cevaplar dikkate alınmaz" (2026 e-YDS Kılavuzu, section 3.6,
        // https://dokuman.osym.gov.tr/web/2026/8/2026-elektronik-yabanci-dil-sinavi-2026-e-yds-kilavuzu-1zhshr-05113115.pdf).
        new("YDS_EN", "YDS, İngilizce", 0, Array.AsReadOnly(new ExamFormatSection[] { new("ENG", "İngilizce", 80) })),
        // YÖKDİL: "Sınavda soru sayısı 80" and English in Fen Bilimleri, Sağlık Bilimleri, Sosyal Bilimler (2026-YÖKDİL/2
        // Kılavuzu, sections 1.1 and 3, https://dokuman.osym.gov.tr/pdfdokuman/2026/YOKDIL-2/kilavuz_ykdl2d16062026.pdf);
        // wrong answers do not count (e-YÖKDİL Kılavuzu, section 3.6,
        // https://dokuman.osym.gov.tr/pdfdokuman/2022/e-YOKDIL/kilavuz06042022.pdf).
        Yokdil("YOKDIL_FEN", "Fen Bilimleri"), Yokdil("YOKDIL_SAG", "Sağlık Bilimleri"), Yokdil("YOKDIL_SOS", "Sosyal Bilimler")
    });

    private static ExamFormat Oabt(string code, string field) =>
        new(code, $"ÖABT, {field}", 4, Array.AsReadOnly(new ExamFormatSection[] { new("ALAN", "Alan Bilgisi ve Alan Eğitimi", 50) }));
    private static ExamFormat Yokdil(string code, string field) =>
        new(code, $"YÖKDİL, {field}, İngilizce", 0, Array.AsReadOnly(new ExamFormatSection[] { new("ENG", "İngilizce", 80) }));

    public static ExamFormat? Find(string? code) => All.SingleOrDefault(x => x.Code == code);
}
