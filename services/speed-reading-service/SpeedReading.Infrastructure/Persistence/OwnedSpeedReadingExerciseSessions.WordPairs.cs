using System.Text.Json;
using EduPlatform.Shared.Kernel.Exceptions;
using SpeedReading.Application.ExerciseSessions;
using SpeedReading.Domain.Catalog;
using SpeedReading.Domain.Sessions;

namespace SpeedReading.Infrastructure.Persistence;

/// <summary>
/// "Kelime Çiftleri" (decision 26.12.2026): the server deals the cards, validates every tap, owns the clock and scores
/// found pairs minus wrong taps. The clock stands still on the review screen between two rounds.
/// </summary>
internal sealed partial class OwnedSpeedReadingExerciseSessions
{
    /// <summary>A tap made in time may reach the server this much later and still counts.</summary>
    private const long WordPairsLateTapMs = 2000;

    /// <summary>At most this much connection delay is taken off the clock in one session.</summary>
    private const long WordPairsMaxDelayMs = 10 * 60_000;

    private static bool IsWordPairs(SessionState state)
    {
        if (string.IsNullOrWhiteSpace(state.EngineType)) return false;
        try { return ExerciseConfigurationRules.NormalizeEngineType(state.EngineType) == WordPairsRules.EngineType; }
        catch (ArgumentException) { return false; }
    }

    private static void InitializeWordPairs(SessionState state, JsonElement config)
    {
        WordPairsSettings settings;
        try { settings = WordPairsRules.Read(config); }
        catch (ArgumentException exception)
        {
            throw new BusinessRuleException("ExerciseSession.WordPairsContentInvalid",
                $"Kelime çiftleri ayarları geçersiz: {exception.Message}");
        }
        state.WordPairsCards = WordPairsRules.CreateLayout(settings, Random.Shared);
        state.WordPairsCardsPerRound = settings.CardsPerRound;
        state.WordPairsRound = 0;
        state.WordPairsInReview = false;
        state.WordPairsHits = [];
        state.WordPairsFalseTaps = [];
        state.WordPairsCompleted = false;
        state.WordPairsElapsedMs = 0;
        state.WordPairsDelayMs = 0;
        state.TotalSteps = settings.Rounds * settings.DifferentPerRound;
        state.TimeLimitSeconds = settings.TimeLimitSeconds;
        state.Questions.Clear();
        state.ReadingPausedMilliseconds = 0;
    }

    private static decimal WordPairsAccuracy(SessionState state) =>
        WordPairsRules.Accuracy(state.WordPairsHits.Count, state.WordPairsFalseTaps.Count, state.TotalSteps);

    private static decimal WordPairsScore(SessionState state) =>
        WordPairsRules.Score(state.WordPairsHits.Count, state.WordPairsFalseTaps.Count, state.TotalSteps);

    private static ExerciseActionValidationResponse ValidateWordPairs(ExerciseSession session, SessionState state,
        ExerciseActionRequest request, DateTime now)
    {
        if (state.WordPairsCards.Length == 0 || state.TotalSteps == 0) return Invalid("Egzersizi yeniden başlatın.");
        var action = request.Action?.Trim().ToLowerInvariant();
        if (action is not ("word_pairs_start" or "word_pairs_tap" or "word_pairs_end_round" or "word_pairs_next_round"
            or "word_pairs_finish"))
            return Invalid("Kelime çiftleri yalnız doğrulanmış dokunuşlarla ilerler.");
        if (state.WordPairsCompleted) return Invalid("Kelime çiftleri zaten tamamlandı.");
        if (action == "word_pairs_start") EnsureTimingStarted(session, state, now);
        if (!state.TimingStartedAt.HasValue) return Invalid("Önce egzersizi başlatın.");

        if (action == "word_pairs_next_round")
        {
            if (!state.WordPairsInReview) return Invalid("Önce bu turu bitirin.");
            CloseWordPairsReview(state, now);
            state.WordPairsRound++;
        }
        else if (state.WordPairsInReview && action is ("word_pairs_tap" or "word_pairs_end_round"))
            return Invalid("Bu tur bitti. Sonraki tura geçin.");

        var limitMs = (state.TimeLimitSeconds ?? 60) * 1000L;
        if (!state.WordPairsInReview) ForgiveWordPairsDelay(state, request.ElapsedMs, now);
        var elapsed = state.WordPairsInReview ? state.WordPairsElapsedMs : ErrorAnalysisActiveMs(state, now);
        bool? correct = null;
        if (action == "word_pairs_finish" || elapsed >= limitMs + WordPairsLateTapMs)
            state.WordPairsCompleted = true;
        else if (action == "word_pairs_tap")
        {
            var start = state.WordPairsRound * state.WordPairsCardsPerRound;
            if (request.Index is not { } index || index < start || index >= start + state.WordPairsCardsPerRound)
                return Invalid("Bu kart açık turda değil.");
            if (state.WordPairsHits.Contains(index) || state.WordPairsFalseTaps.Contains(index))
                return Invalid("Bu karta zaten dokundunuz.");
            correct = IsDifferentPair(state.WordPairsCards[index]);
            if (correct.Value) { state.WordPairsHits.Add(index); session.Advance(); }
            else { state.WordPairsFalseTaps.Add(index); session.RecordIncorrectAttempt(); }
            var different = state.WordPairsCards.Skip(start).Take(state.WordPairsCardsPerRound).Count(IsDifferentPair);
            if (state.WordPairsHits.Count(hit => hit >= start) == different) EndWordPairsRound(state, elapsed >= limitMs, now);
        }
        else if (action == "word_pairs_end_round")
            EndWordPairsRound(state, elapsed >= limitMs, now);
        state.WordPairsElapsedMs = Math.Min(elapsed, limitMs);
        return Valid(correct switch { true => "Doğru, bu iki kelime farklı.", false => "Bu iki kelime aynı.", null => "Kelime çiftleri doğrulandı." },
            nextStep: session.CurrentStep, isCompleted: state.WordPairsCompleted, isCorrect: correct,
            feedbackData: JsonSerializer.SerializeToElement(new
            {
                hits = state.WordPairsHits, falseTaps = state.WordPairsFalseTaps, round = state.WordPairsRound,
                inReview = state.WordPairsInReview, timeElapsed = state.WordPairsElapsedMs,
                accuracy = WordPairsAccuracy(state), score = WordPairsScore(state)
            }, JsonOptions));
    }

    /// <summary>
    /// A tap can arrive long after it was made. The time between the two is not exercise time, so it is taken off the
    /// clock: never below the last confirmed time, and only up to a fixed total.
    /// </summary>
    private static void ForgiveWordPairsDelay(SessionState state, long? reportedMs, DateTime now)
    {
        if (reportedMs is not { } reported) return;
        var delay = ErrorAnalysisActiveMs(state, now) - Math.Max(reported, state.WordPairsElapsedMs);
        delay = Math.Min(delay, WordPairsMaxDelayMs - state.WordPairsDelayMs);
        if (delay <= 0) return;
        state.WordPairsDelayMs += delay;
        state.ReadingPausedMilliseconds = (state.ReadingPausedMilliseconds ?? 0) + delay;
    }

    private static bool IsDifferentPair(WordPairCard card) => card.First != card.Second;

    private static void EndWordPairsRound(SessionState state, bool timeIsUp, DateTime now)
    {
        var lastRound = (state.WordPairsRound + 1) * state.WordPairsCardsPerRound >= state.WordPairsCards.Length;
        if (lastRound || timeIsUp) { state.WordPairsCompleted = true; return; }
        state.WordPairsInReview = true;
        state.WordPairsReviewStartedAt = now;
        state.WordPairsPausedMsAtReview = state.ReadingPausedMilliseconds ?? 0;
    }

    /// <summary>Sets (does not add) the paused time, so a pause taken inside the review is not subtracted twice.</summary>
    private static void CloseWordPairsReview(SessionState state, DateTime now)
    {
        var reviewMs = (long)Math.Max(0, (now - (state.WordPairsReviewStartedAt ?? now)).TotalMilliseconds);
        state.ReadingPausedMilliseconds = state.WordPairsPausedMsAtReview + reviewMs;
        state.WordPairsInReview = false;
        state.WordPairsReviewStartedAt = null;
    }

    private sealed partial class SessionState
    {
        public WordPairCard[] WordPairsCards { get; set; } = [];
        public int WordPairsCardsPerRound { get; set; }
        public int WordPairsRound { get; set; }
        public bool WordPairsInReview { get; set; }
        public DateTime? WordPairsReviewStartedAt { get; set; }
        public long WordPairsPausedMsAtReview { get; set; }
        public List<int> WordPairsHits { get; set; } = [];
        public List<int> WordPairsFalseTaps { get; set; } = [];
        public bool WordPairsCompleted { get; set; }
        public long WordPairsElapsedMs { get; set; }
        public long WordPairsDelayMs { get; set; }
    }
}
