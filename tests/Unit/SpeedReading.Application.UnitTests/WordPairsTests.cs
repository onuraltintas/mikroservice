using System.Text.Json;
using SpeedReading.Application.DailyProgress;
using SpeedReading.Domain.Catalog;
using SpeedReading.Domain.Gamification;
using SpeedReading.Domain.Sessions;

namespace SpeedReading.Application.UnitTests;

/// <summary>
/// Decision 26.12.2026: "Kelime Çiftleri" — cards with two real words each; the student taps the cards whose words
/// differ. Wrong taps cost five points without a cap, so tapping blindly cannot pass.
/// </summary>
public sealed class WordPairsTests
{
    [Fact]
    public void Score_has_no_penalty_cap()
    {
        Assert.Equal(100m, WordPairsRules.Score(12, 0, 12));
        Assert.Equal(70m, WordPairsRules.Score(12, 6, 12));
        Assert.Equal(65m, WordPairsRules.Score(12, 7, 12));
        Assert.Equal(0m, WordPairsRules.Score(12, 20, 12));
        Assert.Equal(50m, WordPairsRules.Score(6, 0, 12));
        Assert.Equal(75m, WordPairsRules.Accuracy(12, 4, 12));
    }

    [Fact]
    public void Layout_never_repeats_a_word_and_hides_no_clue()
    {
        var settings = WordPairsRules.Read(Config());
        for (var seed = 0; seed < 50; seed++)
        {
            var cards = WordPairsRules.CreateLayout(settings, new Random(seed));

            Assert.Equal(36, cards.Length);
            foreach (var round in cards.Chunk(12)) Assert.Equal(4, round.Count(IsDifferent));
            var words = cards.SelectMany(card => new[] { card.First, card.Second }.Distinct()).ToArray();
            Assert.Equal(words.Length, words.Distinct().Count());
            var usedAsDifferent = cards.Where(IsDifferent).SelectMany(card => new[] { card.First, card.Second }).ToHashSet();
            Assert.All(cards.Where(IsDifferent), card => Assert.Contains(settings.Pairs, pair =>
                pair == new WordPair(card.First, card.Second) || pair == new WordPair(card.Second, card.First)));
            Assert.All(cards.Where(card => !IsDifferent(card)), card => Assert.DoesNotContain(settings.Pairs, pair =>
                (pair.First == card.First || pair.Second == card.First) && usedAsDifferent.Contains(pair.First)));
        }
    }

    /// <summary>Feedback 26.12.2026: plain shuffling put different cards next to each other in 75% of the rounds.</summary>
    [Fact]
    public void Layout_spreads_the_different_cards_without_a_fixed_pattern()
    {
        var settings = WordPairsRules.Read(Config());
        var seen = new HashSet<string>();
        var used = new HashSet<int>();
        for (var seed = 0; seed < 300; seed++)
        foreach (var round in WordPairsRules.CreateLayout(settings, new Random(seed)).Chunk(12))
        {
            var at = Enumerable.Range(0, 12).Where(index => IsDifferent(round[index])).ToArray();
            Assert.Equal(4, at.Length);
            Assert.DoesNotContain(at, index => at.Contains(index + 1));
            // Below each other in the two-column (phone) or four-column grid: at most one such pair.
            Assert.True(at.Count(index => at.Contains(index + 2)) + at.Count(index => at.Contains(index + 4)) <= 1, string.Join(",", at));
            seen.Add(string.Join(",", at));
            used.UnionWith(at);
        }
        Assert.True(seen.Count >= 40, $"{seen.Count} arrangements");
        Assert.Equal(12, used.Count);
    }

    [Theory]
    [InlineData(6, 3)]
    [InlineData(12, 6)]
    [InlineData(16, 8)]
    [InlineData(12, 1)]
    public void Layout_keeps_different_cards_apart_for_every_allowed_count(int cards, int different)
    {
        var settings = WordPairsRules.Read(Config(Pairs(24), rounds: 1, cards: cards, different: different));
        for (var seed = 0; seed < 50; seed++)
        {
            var layout = WordPairsRules.CreateLayout(settings, new Random(seed));
            Assert.Equal(different, layout.Count(IsDifferent));
            for (var index = 1; index < cards; index++) Assert.False(IsDifferent(layout[index - 1]) && IsDifferent(layout[index]));
        }
    }

    [Fact]
    public void Read_rejects_inconsistent_settings_with_a_message()
    {
        var pairs = Pairs(24);
        AssertRejected(Config([.. pairs[..23], pairs[0]]), "farklı");
        AssertRejected(Config([.. pairs[..23], ["aynı", "aynı"]]), "farklı");
        AssertRejected(Config([.. pairs[..23], ["iki kelime", "kelime"]]), "boşluk");
        AssertRejected(Config(pairs[..23]), "24");
        AssertRejected(Config(rounds: 0), "Tur");
        AssertRejected(Config(different: 7), "Farklı");
        AssertRejected(Config(timeLimit: 5), "Süre");
        AssertRejected(JsonSerializer.SerializeToElement(new { rounds = 3 }), "çift");
    }

    [Fact]
    public void Catalogue_knows_word_pairs()
    {
        Assert.Contains("word_pairs", ExerciseConfigurationRules.GetSupportedEngineTypes());
        Assert.Equal("word_pairs", ExerciseConfigurationRules.NormalizeEngineType("WordPairs"));
        Assert.Equal("attention-and-eye-movement", ExerciseTaxonomy.ResolveCategoryKey("word_pairs"));
        Assert.Contains("WordPairs", AchievementCriteriaRules.VerifiableExerciseTypes);
        ExerciseConfigurationRules.ValidateActiveConfiguration(Json(Config()), "word_pairs");
        Assert.ThrowsAny<ArgumentException>(() =>
            ExerciseConfigurationRules.ValidateActiveConfiguration(Json(Config(Pairs(23))), "word_pairs"));
        Assert.Equal(2, SpeedReadingDailyProgressRules.EstimateDurationMinutes(Json(Config(timeLimit: 120))));
    }

    private static bool IsDifferent(WordPairCard card) => card.First != card.Second;

    private static void AssertRejected(JsonElement config, string expected) =>
        Assert.Contains(expected, Assert.ThrowsAny<ArgumentException>(() => WordPairsRules.Read(config)).Message);

    internal static string[][] Pairs(int count) => Enumerable.Range(0, count)
        .Select(index => new[] { $"k{(char)('a' + index)}r", $"k{(char)('a' + index)}l" }).ToArray();

    internal static JsonElement Config(string[][]? pairs = null, int rounds = 3, int cards = 12, int different = 4, int timeLimit = 120) =>
        JsonSerializer.SerializeToElement(new { pairs = pairs ?? Pairs(24), rounds, cardsPerRound = cards,
            differentPerRound = different, timeLimit });

    internal static string Json(JsonElement engineConfig) =>
        JsonSerializer.Serialize(new { engineType = "word_pairs", engineConfig });
}
