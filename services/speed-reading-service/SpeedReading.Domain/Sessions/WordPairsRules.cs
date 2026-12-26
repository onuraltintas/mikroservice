using System.Text.Json;

namespace SpeedReading.Domain.Sessions;

public sealed record WordPair(string First, string Second);

/// <summary>One card; the student should tap it when the two words differ.</summary>
public sealed record WordPairCard(string First, string Second);

public sealed record WordPairsSettings(
    IReadOnlyList<WordPair> Pairs,
    int Rounds,
    int CardsPerRound,
    int DifferentPerRound,
    int TimeLimitSeconds);

/// <summary>
/// "Kelime Çiftleri" (decision 26.12.2026): cards with two real words each, most of them equal. The student taps the
/// cards whose words differ, in short rounds. Score is the found percentage minus five points per wrong tap, uncapped.
/// </summary>
public static class WordPairsRules
{
    public const string EngineType = "word_pairs";
    public const int MaxRounds = 5;
    public const int MinCardsPerRound = 6;
    public const int MaxCardsPerRound = 16;
    public const int MinWordLength = 2;
    public const int MaxWordLength = 14;
    public const int MaxPairs = 100;
    public const int MinTimeLimitSeconds = 20;
    public const int MaxTimeLimitSeconds = 600;

    public static WordPairsSettings Read(JsonElement engineConfig)
    {
        if (engineConfig.ValueKind != JsonValueKind.Object
            || !engineConfig.TryGetProperty("pairs", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() is < 1 or > MaxPairs)
            throw new ArgumentException($"Kelime çiftleri için 1–{MaxPairs} kelime çifti gerekir.");
        var pairs = new List<WordPair>();
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 2)
                throw new ArgumentException("Her çift iki kelimeden oluşmalıdır.");
            var pair = new WordPair(Word(item[0]), Word(item[1]));
            if (!words.Add(pair.First) || !words.Add(pair.Second))
                throw new ArgumentException("Listedeki bütün kelimeler birbirinden farklı olmalıdır.");
            pairs.Add(pair);
        }
        var rounds = Integer(engineConfig, "rounds", 1, MaxRounds, "Tur sayısı");
        var cards = Integer(engineConfig, "cardsPerRound", MinCardsPerRound, MaxCardsPerRound, "Turdaki kart sayısı");
        var different = Integer(engineConfig, "differentPerRound", 1, cards / 2, "Farklı çift sayısı (en fazla kartların yarısı)");
        var timeLimit = Integer(engineConfig, "timeLimit", MinTimeLimitSeconds, MaxTimeLimitSeconds, "Süre (sn)");
        // Equal cards use the words of the unused pairs, so a word never repeats and never gives the answer away.
        var required = rounds * different + (rounds * (cards - different) + 1) / 2;
        if (pairs.Count < required)
            throw new ArgumentException($"Bu ayar için en az {required} kelime çifti gerekir.");
        return new WordPairsSettings(pairs, rounds, cards, different, timeLimit);
    }

    /// <summary>All cards, one round after another.</summary>
    public static WordPairCard[] CreateLayout(WordPairsSettings settings, Random random)
    {
        var pairs = settings.Pairs.ToArray();
        random.Shuffle(pairs);
        var differentCount = settings.Rounds * settings.DifferentPerRound;
        var different = pairs[..differentCount]
            .Select(pair => random.Next(2) == 0 ? new WordPairCard(pair.First, pair.Second) : new WordPairCard(pair.Second, pair.First))
            .ToArray();
        var spareWords = pairs[differentCount..].SelectMany(pair => new[] { pair.First, pair.Second }).ToArray();
        random.Shuffle(spareWords);
        var equalPerRound = settings.CardsPerRound - settings.DifferentPerRound;
        return Enumerable.Range(0, settings.Rounds).SelectMany(round =>
        {
            var differentCards = new Queue<WordPairCard>(different.Skip(round * settings.DifferentPerRound).Take(settings.DifferentPerRound));
            var equalWords = new Queue<string>(spareWords.Skip(round * equalPerRound).Take(equalPerRound));
            var positions = SpreadPositions(settings.CardsPerRound, settings.DifferentPerRound, random);
            return Enumerable.Range(0, settings.CardsPerRound).Select(index => positions.Contains(index)
                ? differentCards.Dequeue()
                : new WordPairCard(equalWords.Peek(), equalWords.Dequeue())).ToArray();
        }).ToArray();
    }

    /// <summary>
    /// Random places for the different cards: never one right after another and, where the settings allow it, at most one
    /// pair below each other in the two-column (phone) or four-column grid. Some closeness stays, so the places cannot be
    /// predicted.
    /// </summary>
    private static HashSet<int> SpreadPositions(int cards, int different, Random random)
    {
        HashSet<int> best = [];
        var fewest = int.MaxValue;
        for (var attempt = 0; attempt < 40 && fewest > 1; attempt++)
        {
            // Choosing from a shorter row and widening it by one place per card leaves a gap between any two of them.
            var row = Enumerable.Range(0, cards - different + 1).ToArray();
            random.Shuffle(row);
            var positions = row.Take(different).Order().Select((place, index) => place + index).ToHashSet();
            var stacked = positions.Count(place => positions.Contains(place + 2)) + positions.Count(place => positions.Contains(place + 4));
            if (stacked >= fewest) continue;
            fewest = stacked;
            best = positions;
        }
        return best;
    }

    public static decimal Accuracy(int hits, int falseTaps, int targets) => targets > 0
        ? Math.Round(100m * hits / (targets + falseTaps), 2) : 0;

    public static decimal Score(int hits, int falseTaps, int targets) => targets > 0
        ? Math.Max(0, Math.Round(100m * hits / targets - falseTaps * 5, 2)) : 0;

    private static string Word(JsonElement element)
    {
        var value = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        if (value is null || value.Length is < MinWordLength or > MaxWordLength || value.Any(char.IsWhiteSpace))
            throw new ArgumentException($"Kelimeler {MinWordLength}–{MaxWordLength} harf olmalı ve boşluk içermemelidir.");
        return value;
    }

    private static int Integer(JsonElement config, string name, int min, int max, string label)
    {
        if (!config.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number
            || !element.TryGetInt32(out var value) || value < min || value > max)
            throw new ArgumentException($"{label} {min}–{max} arasında olmalıdır.");
        return value;
    }
}
