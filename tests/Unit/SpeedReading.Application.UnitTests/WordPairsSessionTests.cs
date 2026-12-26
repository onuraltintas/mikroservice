using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SpeedReading.Application.ExerciseSessions;
using SpeedReading.Domain.Catalog;
using SpeedReading.Infrastructure.Persistence;

namespace SpeedReading.Application.UnitTests;

/// <summary>Decision 26.12.2026: the server owns the cards, rounds, clock and score of "Kelime Çiftleri".</summary>
public sealed class WordPairsSessionTests
{
    [Fact]
    public async Task Perfect_play_scores_100()
    {
        await using var play = await Play.Start();
        Assert.Equal(36, play.Different.Length); Assert.Equal(12, play.Started.TotalSteps);
        for (var round = 0; round < 3; round++)
        {
            var last = await play.TapDifferent(round, 4);
            Assert.Equal(round == 2, last.IsCompleted);
            if (round < 2) Assert.True((await play.Act("word_pairs_next_round")).IsValid);
        }
        var result = await play.Complete();
        Assert.Equal(100m, result.Score); Assert.Equal(100m, result.Accuracy);
        Assert.Equal(12, result.CorrectCount); Assert.Null(result.RawWPM); Assert.Null(result.WordsRead);
        Assert.True(result.XpGained > 0);
    }

    [Fact]
    public async Task Wrong_taps_cost_five_each()
    {
        await using var play = await Play.Start();
        foreach (var index in play.Same(0).Take(7)) Assert.False((await play.Tap(index)).IsCorrect);
        await play.TapDifferent(0, 4); await play.Act("word_pairs_next_round");
        await play.TapDifferent(1, 4); await play.Act("word_pairs_next_round");
        await play.TapDifferent(2, 4);
        var result = await play.Complete();
        Assert.Equal(65m, result.Score); Assert.Equal(7, result.IncorrectCount);
    }

    [Fact]
    public async Task Tap_outside_the_open_round_or_repeated_is_invalid()
    {
        await using var play = await Play.Start(begin: false);
        Assert.False((await play.Tap(0)).IsValid);
        await play.Act("word_pairs_start");
        Assert.True((await play.Tap(0)).IsValid);
        Assert.False((await play.Tap(0)).IsValid);
        Assert.False((await play.Tap(12)).IsValid);
        Assert.False((await play.Tap(-1)).IsValid);
        Assert.False((await play.Act("word_pairs_tap")).IsValid);
        Assert.False((await play.Act("word_pairs_next_round")).IsValid);
        Assert.False((await play.Act("advance")).IsValid);
    }

    [Fact]
    public async Task Finding_the_fourth_pair_opens_review()
    {
        await using var play = await Play.Start();
        Assert.False(Review(await play.TapDifferent(0, 3)));
        var last = await play.TapDifferent(0, 1, skip: 3);
        Assert.True(Review(last)); Assert.False(last.IsCompleted);
        Assert.False((await play.Tap(play.Same(0)[0])).IsValid);
        var next = await play.Act("word_pairs_next_round");
        Assert.False(Review(next)); Assert.Equal(1, next.FeedbackData!.Value.GetProperty("round").GetInt32());
        Assert.True((await play.Tap(play.Same(1)[0])).IsValid);
    }

    [Fact]
    public async Task End_round_keeps_missed_pairs_missed()
    {
        await using var play = await Play.Start();
        await play.TapDifferent(0, 2);
        Assert.True(Review(await play.Act("word_pairs_end_round")));
        await play.Act("word_pairs_next_round"); await play.TapDifferent(1, 4);
        await play.Act("word_pairs_next_round"); await play.TapDifferent(2, 4);
        Assert.Equal(83.33m, (await play.Complete()).Score);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Review_time_and_a_pause_inside_it_are_not_counted(bool pauseInReview)
    {
        await using var play = await Play.Start();
        await play.Wait(10); await play.Act("word_pairs_end_round");
        await play.Wait(15);
        if (pauseInReview) await play.Pause();
        await play.Wait(30);
        if (pauseInReview) await play.Resume();
        await play.Wait(15); await play.Act("word_pairs_next_round");
        await play.Wait(10); await play.Act("word_pairs_finish");
        Assert.Equal(20, (await play.Complete()).TimeSpentSeconds);
    }

    [Fact]
    public async Task Pause_in_a_round_is_not_counted()
    {
        await using var play = await Play.Start();
        await play.Wait(10); await play.Pause(); await play.Wait(300); await play.Resume();
        await play.Wait(5); await play.Act("word_pairs_finish");
        Assert.Equal(15, (await play.Complete()).TimeSpentSeconds);
    }

    [Fact]
    public async Task Timeout_scores_partial_result()
    {
        await using var play = await Play.Start();
        await play.TapDifferent(0, 3); await play.Wait(200);
        Assert.True((await play.Act("word_pairs_finish")).IsCompleted);
        var result = await play.Complete();
        Assert.Equal(25m, result.Score); Assert.Equal(120, result.TimeSpentSeconds);
        Assert.Equal(0, result.DetailedResults.GetProperty("wordPairsRound").GetInt32());
        Assert.Equal(3, result.DetailedResults.GetProperty("wordPairsHits").GetArrayLength());
    }

    [Theory]
    [InlineData(121.5, true)]
    [InlineData(122.5, false)]
    public async Task Tap_up_to_two_seconds_late_counts(double seconds, bool counts)
    {
        await using var play = await Play.Start();
        await play.Wait(seconds);
        var tap = await play.TapDifferent(0, 1);
        Assert.Equal(counts ? true : null, tap.IsCorrect); Assert.Equal(!counts, tap.IsCompleted);
    }

    [Fact]
    public async Task Connection_outage_across_a_round_end_is_not_counted()
    {
        await using var play = await Play.Start();
        await play.TapDifferent(0, 3);
        // The fourth tap was made at 10 s, but the connection came back 140 s later.
        await play.Wait(150);
        var last = await play.TapDifferent(0, 1, skip: 3, elapsedMs: 10_000);
        Assert.True(last.IsCorrect); Assert.True(Review(last)); Assert.Equal(10_000, Elapsed(last));
        await play.Act("word_pairs_next_round", 10_000);
        await play.Wait(5);
        Assert.InRange(Elapsed(await play.TapDifferent(1, 1, elapsedMs: 15_000)), 15_000, 15_500);
    }

    [Fact]
    public async Task Reported_time_never_goes_back_or_past_the_server_clock()
    {
        await using var play = await Play.Start();
        await play.Wait(30);
        Assert.InRange(Elapsed(await play.TapDifferent(0, 1)), 30_000, 30_500);
        await play.Wait(5);
        Assert.InRange(Elapsed(await play.TapDifferent(0, 1, skip: 1, elapsedMs: 0)), 30_000, 30_500);
        Assert.InRange(Elapsed(await play.TapDifferent(0, 1, skip: 2, elapsedMs: 90_000)), 30_000, 30_500);
    }

    [Fact]
    public async Task Outage_allowance_is_limited()
    {
        await using var play = await Play.Start();
        await play.Wait(13 * 60);
        var tap = await play.TapDifferent(0, 1, elapsedMs: 1000);
        Assert.Null(tap.IsCorrect); Assert.True(tap.IsCompleted);
    }

    [Fact]
    public async Task A_round_that_ends_after_the_limit_finishes_the_exercise()
    {
        await using var play = await Play.Start();
        await play.TapDifferent(0, 3); await play.Wait(121);
        Assert.True((await play.TapDifferent(0, 1, skip: 3)).IsCompleted);
    }

    [Fact]
    public async Task Same_action_id_counts_once()
    {
        await using var play = await Play.Start();
        var id = Guid.NewGuid(); var index = play.Same(0)[0];
        await play.Tap(index, id); var again = await play.Tap(index, id);
        Assert.True(again.IsValid);
        Assert.Equal(1, again.FeedbackData!.Value.GetProperty("falseTaps").GetArrayLength());
    }

    [Fact]
    public async Task Incomplete_session_cannot_be_completed()
    {
        await using var play = await Play.Start();
        var error = await Assert.ThrowsAnyAsync<Exception>(play.Complete);
        Assert.Contains("Kelime çiftleri", error.Message);
    }

    private static long Elapsed(ExerciseActionValidationResponse response) =>
        response.FeedbackData!.Value.GetProperty("timeElapsed").GetInt64();

    private static bool Review(ExerciseActionValidationResponse response) =>
        response.FeedbackData!.Value.GetProperty("inReview").GetBoolean();

    private sealed class Play : IAsyncDisposable
    {
        private readonly OwnedSpeedReadingDbContext db = new(new DbContextOptionsBuilder<OwnedSpeedReadingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        private readonly Guid user = Guid.NewGuid();
        private ISpeedReadingExerciseSessions service = null!;
        public StartExerciseSessionResponse Started = null!;
        public bool[] Different = [];

        public static async Task<Play> Start(bool begin = true)
        {
            var play = new Play();
            var type = ExerciseType.Create(Guid.NewGuid(), "WordPairs", "Kelime Çiftleri", "word_pairs");
            var exercise = Exercise.Create("Kelime Çiftleri", "word_pairs", WordPairsTests.Json(WordPairsTests.Config()), 1, play.user, type.Id);
            play.db.ExerciseTypes.Add(type); play.db.Exercises.Add(exercise); await play.db.SaveChangesAsync();
            play.service = (ISpeedReadingExerciseSessions)Activator.CreateInstance(
                typeof(OwnedSpeedReadingDbContext).Assembly.GetType("SpeedReading.Infrastructure.Persistence.OwnedSpeedReadingExerciseSessions")!,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [play.db], null)!;
            play.Started = await play.service.StartAsync(play.user, new() { ExerciseId = exercise.Id });
            play.Different = play.Started.InitialData.GetProperty("wordPairsCards").EnumerateArray()
                .Select(card => card.GetProperty("first").GetString() != card.GetProperty("second").GetString()).ToArray();
            if (begin) Assert.True((await play.Act("word_pairs_start")).IsValid);
            return play;
        }

        public int[] Same(int round) => Enumerable.Range(round * 12, 12).Where(index => !Different[index]).ToArray();

        public Task<ExerciseActionValidationResponse> Act(string action, long? elapsedMs = null) =>
            service.ValidateActionAsync(user, Started.SessionId, new() { Action = action, ElapsedMs = elapsedMs });

        public Task<ExerciseActionValidationResponse> Tap(int index, Guid? id = null, long? elapsedMs = null) =>
            service.ValidateActionAsync(user, Started.SessionId, new() { Action = "word_pairs_tap", Index = index, ActionId = id, ElapsedMs = elapsedMs });

        public async Task<ExerciseActionValidationResponse> TapDifferent(int round, int count, int skip = 0, long? elapsedMs = null)
        {
            ExerciseActionValidationResponse last = null!;
            foreach (var index in Enumerable.Range(round * 12, 12).Where(index => Different[index]).Skip(skip).Take(count).ToArray())
                last = await Tap(index, elapsedMs: elapsedMs);
            return last;
        }

        public Task Pause() => service.PauseAsync(user, Started.SessionId);
        public Task Resume() => service.ResumeAsync(user, Started.SessionId);
        public Task<ExerciseSessionResult> Complete() => service.CompleteAsync(user, Started.SessionId, new());

        /// <summary>Moves the stored clock marks back, as if the time had passed.</summary>
        public async Task Wait(double seconds)
        {
            var session = await db.ExerciseSessions.SingleAsync();
            var state = JsonNode.Parse(session.SessionDataJson)!;
            foreach (var name in new[] { "timingStartedAt", "readingPausedAt", "wordPairsReviewStartedAt" })
                if (state[name] is { } mark) state[name] = mark.GetValue<DateTime>().AddSeconds(-seconds);
            session.SetState(state.ToJsonString()); await db.SaveChangesAsync();
        }

        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
