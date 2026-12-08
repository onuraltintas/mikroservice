using System.Text.Json;
using System.Text.Json.Nodes;
using Content.Application;
using Content.Domain;
using Content.Domain.Bodies;
using Microsoft.EntityFrameworkCore;

namespace Content.Infrastructure;

/// <summary>
/// ADR-002 F2: "havuzdan test kurma" — published, not retired questions of a lesson (and its topics or outcomes, grade and
/// difficulties) picked at random, never the same question twice in one form; and the booklet of a form for printing.
/// </summary>
public sealed class AssessmentAssembly(ContentDbContext db) : IAssessmentAssembly
{
    /// <summary>The most candidates read for one section; a larger pool is sampled by the database first.</summary>
    public const int MaxCandidates = 5000;

    public async Task<PickResult> PickAsync(PickRequest request, CancellationToken cancellationToken)
    {
        if (request.Sections is not { Count: > 0 } || request.Sections.Count > AssessmentBody.MaxSections)
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Content.PickSections", $"1–{AssessmentBody.MaxSections} bölüm seçilmelidir.");
        if (request.Sections.Sum(s => Math.Max(0, s.Count)) > AssessmentBody.MaxItems)
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Content.PickTooMany", $"Bir testte en çok {AssessmentBody.MaxItems} soru olabilir.");
        var seed = request.Seed ?? Random.Shared.Next(1, int.MaxValue);
        var random = new Random(seed);
        var taken = new HashSet<Guid>(request.ExcludeIds ?? []);
        var results = new List<PickedSection>();
        foreach (var section in request.Sections)
        {
            var count = Math.Clamp(section.Count, 0, AssessmentBody.MaxItems);
            var pool = db.Items.AsNoTracking().Where(item => item.Type == ContentType.Question && item.PublishedVersionNo != null && !item.IsRetired
                && item.LessonId == section.LessonId);
            if (request.LibraryId is { } library) pool = pool.Where(item => item.LibraryId == library);
            if (section.Grade is { } grade) pool = pool.Where(item => item.Grade == grade);
            if (section.TopicIds is { Count: > 0 } topics) pool = pool.Where(item => item.TopicId != null && topics.Contains(item.TopicId.Value));
            if (section.OutcomeIds is { Count: > 0 } outcomes) pool = pool.Where(item => item.OutcomeIds.Any(id => outcomes.Contains(id)));
            var candidates = await pool.OrderBy(item => item.Id).Take(MaxCandidates)
                .Select(item => new { item.Id, item.Title, item.Difficulty, item.TopicId, item.PrimaryOutcomeId, Version = item.PublishedVersionNo!.Value })
                .ToListAsync(cancellationToken);
            var shuffled = candidates.Where(c => !taken.Contains(c.Id)).OrderBy(_ => random.Next()).ToList();

            var picked = new List<PickedItem>();
            var notes = new List<string>();
            void Take(IEnumerable<int> indexes, int howMany)
            {
                foreach (var index in indexes.Take(howMany))
                {
                    var c = shuffled[index];
                    taken.Add(c.Id);
                    picked.Add(new PickedItem(c.Id, c.Version, c.Title, c.Difficulty, c.TopicId, c.PrimaryOutcomeId, null));
                }
            }
            if (section.Difficulties is { Count: > 0 } wanted)
            {
                for (var d = 0; d < Math.Min(5, wanted.Count); d++)
                {
                    var want = Math.Max(0, wanted[d]);
                    if (want == 0) continue;
                    var matching = Enumerable.Range(0, shuffled.Count).Where(i => shuffled[i].Difficulty == d + 1 && !taken.Contains(shuffled[i].Id)).ToList();
                    if (matching.Count < want) notes.Add($"Zorluk {d + 1}: {want} istendi, havuzda {matching.Count} var; eksik olan başka zorluktan tamamlandı.");
                    Take(matching, Math.Min(want, count - picked.Count));
                }
            }
            var rest = Enumerable.Range(0, shuffled.Count).Where(i => !taken.Contains(shuffled[i].Id)).ToList();
            Take(rest, count - picked.Count);
            results.Add(new PickedSection(section.Key, count, picked, count - picked.Count, notes));
        }

        // Questions that read a shared text are marked so the author can keep them together.
        var ids = results.SelectMany(s => s.Items).Select(i => (i.ContentId, i.VersionNo)).ToArray();
        var stimuli = await StimulusLinksAsync(ids, cancellationToken);
        return new PickResult(seed, results.Select(s => s with
        {
            Items = s.Items.Select(i => i with { StimulusId = stimuli.GetValueOrDefault(i.ContentId) }).ToArray()
        }).ToArray());
    }

    public async Task<BookletResponse?> BookletAsync(Guid formId, int? versionNo, bool withAnswers, CancellationToken cancellationToken)
    {
        var form = await db.Items.AsNoTracking().Include(item => item.Versions).AsSplitQuery()
            .FirstOrDefaultAsync(item => item.Id == formId && item.Type == ContentType.AssessmentForm, cancellationToken);
        if (form is null) return null;
        var formVersion = versionNo is { } number ? form.Versions.FirstOrDefault(v => v.VersionNo == number)
            : form.OpenVersion ?? form.PublishedVersion ?? form.Versions.MaxBy(v => v.VersionNo);
        if (formVersion is null) return null;
        var formBody = JsonNode.Parse(formVersion.Body);
        var refs = AssessmentBody.Items(formBody);

        var ids = refs.Select(r => r.ContentId).Distinct().ToArray();
        var rows = await (from version in db.Versions.AsNoTracking()
                          join item in db.Items.AsNoTracking() on version.ContentItemId equals item.Id
                          where ids.Contains(version.ContentItemId) && item.Type == ContentType.Question && version.Status == ContentStatus.Published
                          select new { item.Id, item.Title, version.VersionNo, version.Body }).ToListAsync(cancellationToken);
        var byRef = rows.ToDictionary(r => (r.Id, r.VersionNo));

        var items = new List<BookletItem>();
        var missing = new List<string>();
        var stimulusRefs = new Dictionary<Guid, int>();
        foreach (var (contentId, no) in refs)
        {
            if (!byRef.TryGetValue((contentId, no), out var row)) { missing.Add($"{contentId}@{no}"); continue; }
            var body = JsonNode.Parse(row.Body)!;
            Guid? stimulus = null;
            if (body["stimulus"] is JsonObject link && Guid.TryParse(link["contentId"]?.GetValue<string>(), out var sid) && link["versionNo"] is JsonValue sv
                && sv.TryGetValue<int>(out var sno))
            {
                stimulus = sid; stimulusRefs[sid] = sno;
            }
            if (!withAnswers) ContentPreview.StripAnswers(body);
            items.Add(new BookletItem(contentId, no, row.Title, JsonSerializer.SerializeToElement(body), stimulus));
        }

        var stimulusIds = stimulusRefs.Keys.ToArray();
        var stimulusRows = await db.Versions.AsNoTracking().Where(v => stimulusIds.Contains(v.ContentItemId))
            .Select(v => new { v.ContentItemId, v.VersionNo, v.Body }).ToListAsync(cancellationToken);
        var texts = stimulusRows.Where(r => stimulusRefs[r.ContentItemId] == r.VersionNo)
            .ToDictionary(r => r.ContentItemId, r => JsonSerializer.Deserialize<JsonElement>(r.Body));

        return new BookletResponse(form.Id, formVersion.VersionNo, form.Title, JsonSerializer.Deserialize<JsonElement>(formVersion.Body), withAnswers,
            items, texts, missing);
    }

    private async Task<Dictionary<Guid, Guid>> StimulusLinksAsync(IReadOnlyList<(Guid ContentId, int VersionNo)> refs, CancellationToken cancellationToken)
    {
        var ids = refs.Select(r => r.ContentId).ToArray();
        if (ids.Length == 0) return [];
        var bodies = await db.Versions.AsNoTracking().Where(v => ids.Contains(v.ContentItemId) && v.Status == ContentStatus.Published)
            .Select(v => new { v.ContentItemId, v.Body }).ToListAsync(cancellationToken);
        var links = new Dictionary<Guid, Guid>();
        foreach (var row in bodies)
        {
            using var document = JsonDocument.Parse(row.Body);
            if (document.RootElement.TryGetProperty("stimulus", out var link) && link.ValueKind == JsonValueKind.Object
                && link.TryGetProperty("contentId", out var id) && Guid.TryParse(id.GetString(), out var stimulus))
                links[row.ContentItemId] = stimulus;
        }
        return links;
    }
}
