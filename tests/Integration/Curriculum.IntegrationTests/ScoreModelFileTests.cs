using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B3.2: the yearly score model file and the 2026 packs (content-packs/coaching-score-models) are read by the
/// curriculum service. These rules moved from Koçluk's tests (CoachingScoreEstimateTests, CoachingScoreEstimatesAllExamsTests,
/// CoachingScoreModelPack2026Tests) unchanged.
/// </summary>
public sealed class ScoreModelFileTests
{
    private static string Pack(string folder, string file)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "content-packs"))) root = root.Parent;
        return Path.Combine(root!.FullName, "content-packs", "coaching-score-models", folder, file);
    }

    private static IReadOnlyDictionary<string, ScoreModel> Apply(int year, string csv)
    {
        var parsed = ScoreModelFile.Parse(year, csv);
        Assert.Empty(parsed.Errors);
        return parsed.Models.ToDictionary(x => x.ScoreType, x => ScoreModel.Create(year, x.ScoreType, x.BaseScore, x.DiplomaWeight, x.Coefficients,
            x.Ranks, Guid.NewGuid(), DateTime.UtcNow, x.UncertaintyShare, x.UncertaintyCap));
    }

    [Fact]
    public void The_2026_YKS_pack_reads_without_errors_and_its_rank_tables_follow_OSYM()
    {
        var parsed = ScoreModelFile.Parse(2026, File.ReadAllText(Pack("2026", "puan-modelleri-2026.csv")));
        Assert.Empty(parsed.Errors);
        Assert.Equal(new[] { ("TYT", 9), ("SAY", 13), ("EA", 13), ("SOZ", 16), ("DIL", 10) }.OrderBy(x => x.Item1),
            parsed.Models.Select(x => (x.ScoreType, x.Coefficients.Count)).OrderBy(x => x.ScoreType));
        Assert.All(parsed.Models, x => Assert.True(x.Ranks.Count >= 100));

        // ÖSYM 2026-YKS Sayısal Bilgiler, cumulative placement-score distribution (candidates at or above the score).
        var models = Apply(2026, File.ReadAllText(Pack("2026", "puan-modelleri-2026.csv")));
        foreach (var (type, score, osym) in new[] { ("TYT", 350m, 412_011), ("SAY", 450m, 63_669), ("EA", 390m, 58_772), ("SOZ", 370m, 45_237), ("DIL", 350m, 43_129) })
        {
            Assert.Equal(0.12m, models[type].DiplomaWeight);
            Assert.InRange(models[type].RankOf(score).Rank, osym - osym / 100, osym + osym / 100);
        }
        Assert.Equal(1, models["TYT"].RankOf(560).Rank);
        Assert.InRange(models["TYT"].RankOf(300).Percentile!.Value, 30, 50);
    }

    [Fact]
    public void The_MEB_AGS_and_LGS_packs_read_without_a_rank_table_and_with_the_models_own_range()
    {
        var ags = ScoreModelFile.Parse(2026, File.ReadAllText(Pack("2026-meb-ags", "puan-modelleri-2026-meb-ags.csv")));
        Assert.Empty(ags.Errors);
        Assert.Equal(19, ags.Models.Count);
        Assert.Equal(6, ags.Models.Single(x => x.ScoreType == "P1").Coefficients.Count);
        Assert.All(ags.Models.Where(x => x.ScoreType != "P1"), x => Assert.True(x.Coefficients.Count == 7 && x.ScoreType.StartsWith("P2_")));
        Assert.All(ags.Models, x => Assert.True(x.Ranks.Count == 0 && x.UncertaintyShare > 0));

        var lgs = Assert.Single(ScoreModelFile.Parse(2026, File.ReadAllText(Pack("2026-lgs", "puan-modelleri-2026-lgs.csv"))).Models);
        Assert.Equal((0.2m, (decimal?)30m), (lgs.UncertaintyShare, lgs.UncertaintyCap));
    }

    [Fact]
    public void Only_YKS_needs_a_rank_table_and_the_range_rows_are_checked()
    {
        static string Lgs(string extra) => ScoreModelFile.Header + "\ntaban;LGS;;;200;;\n" +
            string.Join("\n", new[] { "TUR", "MAT", "FEN", "INK", "DIN", "ENG" }.Select(x => $"katsayi;LGS;LGS;{x};3;;")) + "\n" + extra;
        Assert.Empty(ScoreModelFile.Parse(2026, Lgs("belirsizlik;LGS;;;0,2;;\nbelirsizlik_siniri;LGS;;;30;;")).Errors);
        Assert.Contains("ya hiç olmamalı ya da en az iki satır", Assert.Single(ScoreModelFile.Parse(2026, Lgs("siralama;LGS;;;500;1;")).Errors).Message);
        Assert.Contains("0 ile 1", Assert.Single(ScoreModelFile.Parse(2026, Lgs("belirsizlik;LGS;;;1,5;;")).Errors).Message);
        Assert.Contains("0 ile 500", Assert.Single(ScoreModelFile.Parse(2026, Lgs("belirsizlik;LGS;;;0,2;;\nbelirsizlik_siniri;LGS;;;600;;")).Errors).Message);
        var tyt = ScoreModelFile.Header + "\ntaban;TYT;;;100;;\n" + string.Join("\n",
            ExamFormats.Find("TYT")!.Sections.Select(x => $"katsayi;TYT;TYT;{x.Code};3;;"));
        Assert.Contains("en az iki sıralama satırı", Assert.Single(ScoreModelFile.Parse(2026, tyt).Errors).Message);
        Assert.Equal("Belirsizlik payı yalnız LGS ve MEB-AGS puan türlerinde kullanılır.",
            Assert.Single(ScoreModelFile.Parse(2026, tyt + "\nsiralama;TYT;;;400;10000;\nsiralama;TYT;;;200;800000;\nbelirsizlik;TYT;;;0,1;;").Errors).Message);
        Assert.Contains("belirsizlik;P1;;;;;", ScoreModelFile.Template());
        Assert.Contains("katsayi;P2_16;OABT_DIN;ALAN;;;", ScoreModelFile.Template());
        Assert.StartsWith(ScoreModelFile.Header, ScoreModelFile.Template());
    }

    [Fact]
    public void Problems_are_listed_by_line_and_the_year_is_checked()
    {
        var csv = ScoreModelFile.Header + "\n" +
            "taban;TYT;;;100;;\n" +
            "katsayi;TYT;TYT;TUR;3;;\n" +                 // the other TYT sections are missing
            "siralama;TYT;;;300;100000;\n" +
            "siralama;TYT;;;400;200000;\n" +              // a higher score cannot have a worse rank
            "katsayi;XYZ;XYZ;TUR;3;;\n" +
            "taban;LGS;;;yüz;;";
        var parsed = ScoreModelFile.Parse(2025, csv);
        Assert.Contains(6, parsed.Errors.Select(x => x.Line));
        Assert.Contains(7, parsed.Errors.Select(x => x.Line));
        Assert.Contains(parsed.Errors, x => x.Message.Contains("Temel Matematik"));
        Assert.Contains(parsed.Errors, x => x.Message.Contains("sıralama"));
        Assert.Empty(parsed.Models);
        Assert.Throws<BusinessRuleException>(() => ScoreModelFile.Parse(1999, ScoreModelFile.Header));
        Assert.Equal(parsed.Fingerprint, ScoreModelFile.Parse(2025, csv).Fingerprint);
        Assert.NotEqual(parsed.Fingerprint, ScoreModelFile.Parse(2025, csv + "\n").Fingerprint);
    }
}
