using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.Domain;

public sealed record ScoreModelFileError(int Line, string Message);

public sealed record ScoreModelFileModel(string ScoreType, decimal BaseScore, decimal DiplomaWeight, IReadOnlyList<ScoreModelCoefficient> Coefficients,
    IReadOnlyList<ScoreModelRank> Ranks, decimal UncertaintyShare, decimal? UncertaintyCap);

/// <summary>Fingerprint: SHA-256 of the year and the file's text; apply must send the one the preview returned.</summary>
public sealed record ScoreModelFileResult(string Fingerprint, IReadOnlyList<ScoreModelFileModel> Models, IReadOnlyList<ScoreModelFileError> Errors);

/// <summary>
/// The yearly score model file (moved from Koçluk, ADR-003 B2): one semicolon-separated row per base score, OBP weight,
/// section coefficient, model uncertainty and score-to-rank row. The administrator downloads the template, fills it from
/// the official guides and uploads it; nothing is stored until the previewed file is applied.
/// </summary>
public static class ScoreModelFile
{
    public const string Header = "tur;puan_turu;sinav;ders;deger;siralama;yuzdelik";
    private const int MaxLines = 5_000;

    public static string Template()
    {
        var lines = new List<string> { Header, "# taban: puan türünün sabit puanı; katsayi: dersin net başına puanı; obp: YKS'de OBP başına puan (OBP = diploma notu × 5);",
            "# siralama: deger sütununa puan, siralama sütununa o puanın sıralaması, isteğe bağlı yuzdelik sütununa yüzdelik dilim (LGS ve MEB-AGS'de isteğe bağlı);",
            "# belirsizlik: modelin ± payı, en yüksek puana olan uzaklığın payı (0–1); belirsizlik_siniri: bu payın puan olarak üst sınırı (isteğe bağlı)." };
        foreach (var type in ScoreModelRules.Types)
        {
            lines.Add($"taban;{type.Code};;;;;");
            if (type.UsesDiplomaGrade) lines.Add($"obp;{type.Code};;;;;");
            foreach (var exam in type.Exams)
                lines.AddRange(ExamFormats.All.Single(x => x.Code == exam).Sections.Select(section => $"katsayi;{type.Code};{exam};{section.Code};;;"));
            if (!type.RanksRequired) lines.Add($"belirsizlik;{type.Code};;;;;");
            lines.Add($"siralama;{type.Code};;;;;");
        }
        return string.Join("\n", lines);
    }

    public static ScoreModelFileResult Parse(int year, string? csv)
    {
        if (year is < 2018 or > 2100) throw Invalid("Yıl 2018 ile 2100 arasında olmalıdır.");
        var text = (csv ?? string.Empty).TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{year}\n{text}")));
        var lines = text.Split('\n');
        if (lines.Length > MaxLines) throw Invalid($"Dosya en fazla {MaxLines} satır olabilir.");
        if (!string.Equals(lines[0].Trim().TrimEnd(';'), Header, StringComparison.OrdinalIgnoreCase))
            throw Invalid($"İlk satır şu başlık olmalıdır: {Header}");
        var errors = new List<ScoreModelFileError>();
        var bases = new Dictionary<string, decimal>(); var diplomas = new Dictionary<string, decimal>();
        var shares = new Dictionary<string, decimal>(); var caps = new Dictionary<string, decimal>();
        var coefficients = new Dictionary<string, List<ScoreModelCoefficient>>(); var ranks = new Dictionary<string, List<(int Line, ScoreModelRank Rank)>>();
        for (var index = 1; index < lines.Length; index++)
        {
            var line = index + 1; var raw = lines[index].Trim();
            if (raw.Length == 0 || raw.StartsWith('#')) continue;
            var cells = raw.Split(';').Select(x => x.Trim()).ToArray();
            if (cells.Length < 5) { errors.Add(new(line, "Satırda en az 5 sütun olmalı.")); continue; }
            var kind = cells[0].ToLowerInvariant();
            if (ScoreModelRules.Normalize(cells[1]) is not { } type) { errors.Add(new(line, $"Bilinmeyen puan türü: {cells[1]}")); continue; }
            var definition = ScoreModelRules.Get(type);
            if (!TryNumber(cells[4], out var value)) { errors.Add(new(line, $"Değer bir sayı olmalı: {cells[4]}")); continue; }
            switch (kind)
            {
                case "taban":
                    if (!bases.TryAdd(type, value)) errors.Add(new(line, $"{type} için taban puan bir kez yazılmalı."));
                    break;
                case "obp":
                    if (!definition.UsesDiplomaGrade) errors.Add(new(line, "OBP katkısı yalnız YKS puan türlerinde kullanılır."));
                    else if (value is < 0 or > 1) errors.Add(new(line, "OBP katsayısı 0 ile 1 arasında olmalı."));
                    else if (!diplomas.TryAdd(type, value)) errors.Add(new(line, $"{type} için OBP katsayısı bir kez yazılmalı."));
                    break;
                case "katsayi":
                    var exam = cells[2].ToUpperInvariant(); var section = cells[3].ToUpperInvariant();
                    var profile = ExamFormats.All.SingleOrDefault(x => x.Code == exam);
                    if (!definition.Exams.Contains(exam) || profile is null) { errors.Add(new(line, $"{type} puanı {cells[2]} sınavından hesaplanmaz.")); break; }
                    if (profile.Sections.All(x => x.Code != section)) { errors.Add(new(line, $"{exam} sınavında {cells[3]} dersi yok.")); break; }
                    if (value is < 0 or > 100) { errors.Add(new(line, "Katsayı 0 ile 100 arasında olmalı.")); break; }
                    var list = coefficients.TryGetValue(type, out var found) ? found : coefficients[type] = [];
                    if (list.Any(x => x.Exam == exam && x.Section == section)) errors.Add(new(line, $"{exam} {section} katsayısı bir kez yazılmalı."));
                    else list.Add(new(exam, section, value));
                    break;
                case "belirsizlik" or "belirsizlik_siniri" when definition.RanksRequired:
                    errors.Add(new(line, "Belirsizlik payı yalnız LGS ve MEB-AGS puan türlerinde kullanılır."));
                    break;
                case "belirsizlik":
                    if (value is < 0 or > 1) errors.Add(new(line, "Belirsizlik payı 0 ile 1 arasında olmalı."));
                    else if (!shares.TryAdd(type, value)) errors.Add(new(line, $"{type} için belirsizlik payı bir kez yazılmalı."));
                    break;
                case "belirsizlik_siniri":
                    if (value < 0 || value > definition.MaxScore) errors.Add(new(line, $"Belirsizlik sınırı 0 ile {definition.MaxScore:0} arasında olmalı."));
                    else if (!caps.TryAdd(type, value)) errors.Add(new(line, $"{type} için belirsizlik sınırı bir kez yazılmalı."));
                    break;
                case "siralama":
                    if (cells.Length < 6 || !int.TryParse(cells[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rank) || rank < 1)
                    { errors.Add(new(line, "Sıralama 1 ya da daha büyük bir tam sayı olmalı.")); break; }
                    decimal? percentile = null;
                    if (cells.Length > 6 && cells[6].Length > 0)
                    {
                        if (!TryNumber(cells[6], out var p) || p is < 0 or > 100) { errors.Add(new(line, "Yüzdelik 0 ile 100 arasında olmalı.")); break; }
                        percentile = p;
                    }
                    (ranks.TryGetValue(type, out var rows) ? rows : ranks[type] = []).Add((line, new(value, rank, percentile)));
                    break;
                default:
                    errors.Add(new(line, $"Bilinmeyen satır türü: {cells[0]} (taban, obp, katsayi, belirsizlik, belirsizlik_siniri ya da siralama olmalı)."));
                    break;
            }
        }
        var models = new List<ScoreModelFileModel>();
        foreach (var type in ScoreModelRules.Types.Where(x => bases.ContainsKey(x.Code) || coefficients.ContainsKey(x.Code) || ranks.ContainsKey(x.Code)
            || shares.ContainsKey(x.Code) || caps.ContainsKey(x.Code)))
        {
            var ok = true;
            if (!bases.ContainsKey(type.Code)) { errors.Add(new(0, $"{type.Name}: taban puan satırı eksik.")); ok = false; }
            foreach (var exam in type.Exams)
                foreach (var section in ExamFormats.All.Single(x => x.Code == exam).Sections)
                    if (!(coefficients.GetValueOrDefault(type.Code)?.Any(x => x.Exam == exam && x.Section == section.Code) ?? false))
                    { errors.Add(new(0, $"{type.Name}: {exam} {section.Name} katsayısı eksik.")); ok = false; }
            var table = ranks.GetValueOrDefault(type.Code) ?? [];
            // Paket B: LGS and MEB-AGS may come without a rank table (none is published); a table still needs two rows.
            if (table.Count < 2 && (type.RanksRequired || table.Count == 1))
            { errors.Add(new(0, type.RanksRequired ? $"{type.Name}: en az iki sıralama satırı gerekli." : $"{type.Name}: sıralama tablosu ya hiç olmamalı ya da en az iki satır içermeli.")); ok = false; }
            if (caps.ContainsKey(type.Code) && !shares.ContainsKey(type.Code)) { errors.Add(new(0, $"{type.Name}: belirsizlik sınırı belirsizlik payı olmadan yazılamaz.")); ok = false; }
            var ordered = table.OrderByDescending(x => x.Rank.Score).ToArray();
            foreach (var (higher, lower) in ordered.Zip(ordered.Skip(1)))
            {
                if (higher.Rank.Score == lower.Rank.Score) { errors.Add(new(lower.Line, $"{type.Name}: aynı puan iki kez yazılmış.")); ok = false; }
                else if (higher.Rank.Rank > lower.Rank.Rank)
                { errors.Add(new(Math.Max(higher.Line, lower.Line), $"{type.Name}: daha yüksek puanın sıralaması daha kötü olamaz.")); ok = false; }
            }
            if (ok) models.Add(new(type.Code, bases[type.Code], diplomas.GetValueOrDefault(type.Code), coefficients[type.Code], ordered.Select(x => x.Rank).ToArray(),
                shares.GetValueOrDefault(type.Code), caps.TryGetValue(type.Code, out var cap) ? cap : null));
        }
        return new(fingerprint, models, errors.OrderBy(x => x.Line).ToArray());
    }

    private static bool TryNumber(string value, out decimal number) =>
        decimal.TryParse(value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out number);

    private static BusinessRuleException Invalid(string message) => Rule.Invalid("Targets.ScoreModelFileInvalid", message);
}
