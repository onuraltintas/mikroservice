using System.Reflection;
using Content.API;
using Content.Domain;
using EduPlatform.Shared.Curriculum;
using ContentUnavailable = Content.Application.CurriculumUnavailableException;
using SharedUnavailable = EduPlatform.Shared.Curriculum.CurriculumUnavailableException;

namespace Content.IntegrationTests;

/// <summary>
/// ADR-003 C: the content service asks the curriculum only through the shared client. The adapter passes the ids and the
/// place through unchanged and turns the client's "away" into the content service's own retry-later answer.
/// </summary>
public sealed class CurriculumDirectoryTests
{
    private static readonly Guid Lesson = Guid.NewGuid(), Topic = Guid.NewGuid(), Outcome = Guid.NewGuid();

    [Fact]
    public async Task Nodes_and_placement_checks_come_from_the_shared_client()
    {
        var client = Fake.Create();
        var directory = new CurriculumDirectory(client);

        var nodes = await directory.ResolveAsync([Lesson, Topic], default);
        Assert.Equal("Matematik", nodes[Lesson].Name);
        Assert.Equal("LGS", nodes[Lesson].ExamCode);
        Assert.Equal(Lesson, nodes[Topic].LessonId);

        var classification = ContentClassification.Empty with { LessonId = Lesson, TopicId = Topic, Outcomes = [new OutcomeLink(Outcome, OutcomeRole.Primary)] };
        var check = await directory.CheckAsync(classification, default);
        Assert.False(check.Valid);
        var issue = Assert.Single(check.Issues);
        Assert.Equal(("outcomes[0]", "Curriculum.Archived", true), (issue.Field, issue.Code, issue.Blocking));
        var asked = Fake.Of(client).Placement!;
        Assert.Equal((Lesson, (Guid?)null, Topic), (asked.LessonId!.Value, asked.UnitId, asked.TopicId!.Value));
        Assert.Equal(new[] { Outcome }, asked.OutcomeIds);
    }

    [Fact]
    public async Task When_the_curriculum_service_is_away_the_content_service_says_so_in_its_own_words()
    {
        var client = Fake.Create();
        Fake.Of(client).Away = true;
        var directory = new CurriculumDirectory(client);

        var unavailable = await Assert.ThrowsAsync<ContentUnavailable>(() => directory.ResolveAsync([Lesson], default));
        Assert.IsType<SharedUnavailable>(unavailable.InnerException);
        await Assert.ThrowsAsync<ContentUnavailable>(() => directory.CheckAsync(
            ContentClassification.Empty with { LessonId = Lesson }, default));
    }

    /// <summary>The shared client with only the two reads the content service uses.</summary>
    public class Fake : DispatchProxy
    {
        public bool Away;
        public CurriculumPlacement? Placement;

        public static ICurriculumClient Create() => DispatchProxy.Create<ICurriculumClient, Fake>();

        public static Fake Of(ICurriculumClient client) => (Fake)(object)client;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (Away) return Fail(method!);
            switch (method!.Name)
            {
                case nameof(ICurriculumClient.ResolveAsync):
                    var known = new Dictionary<Guid, CurriculumNode>
                    {
                        [Lesson] = new(Lesson, "lesson", null, "Matematik", true, "Matematik", null, 8, "LGS", null),
                        [Topic] = new(Topic, "topic", null, "Çarpanlar", true, "Matematik / Çarpanlar", Lesson, 8, "LGS", null)
                    };
                    IReadOnlyDictionary<Guid, CurriculumNode> found = ((IEnumerable<Guid>)args![0]!).Where(known.ContainsKey).ToDictionary(id => id, id => known[id]);
                    return Task.FromResult(found);
                case nameof(ICurriculumClient.CheckPlacementAsync):
                    Placement = (CurriculumPlacement)args![0]!;
                    return Task.FromResult(new CurriculumPlacementCheck(false,
                        [new CurriculumPlacementIssue("outcomes[0]", "Curriculum.Archived", "Kazanım arşivde.", true)], []));
                default:
                    throw new NotSupportedException(method.Name);
            }
        }

        private static object Fail(MethodInfo method)
        {
            var result = method.ReturnType.GetGenericArguments()[0];
            var fromException = typeof(Task).GetMethod(nameof(Task.FromException), 1, [typeof(Exception)])!.MakeGenericMethod(result);
            return fromException.Invoke(null, [new SharedUnavailable("curriculum-service away")])!;
        }
    }
}
