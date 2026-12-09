using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Infrastructure;

/// <summary>
/// ADR-002 rule 4, F5 (09.12.2026): QTI 3.0. A question goes out as an IMS content package (imsmanifest.xml, the item and its
/// images); items come in as drafts. Covered: single and multiple choice, true/false, short text, numeric, ordering and
/// matching (QTI choice, text-entry, order and match interactions). Rich text becomes XHTML; formulas keep their LaTeX in a
/// span the receiving system can typeset.
/// </summary>
public static class Qti
{
    public static readonly XNamespace Ns = "http://www.imsglobal.org/xsd/imsqtiasi_v3p0";
    private static readonly XNamespace Cp = "http://www.imsglobal.org/xsd/qti/qtiv3p0/imscp_v1p1";
    private const string MatchCorrect = "https://purl.imsglobal.org/spec/qti/v3p0/rptemplates/match_correct.xml";
    private const string MapResponse = "https://purl.imsglobal.org/spec/qti/v3p0/rptemplates/map_response.xml";
    public static readonly string[] Exportable = ["single", "multiple", "trueFalse", "shortText", "numeric", "order", "match"];

    /// <summary>The item XML; <paramref name="assetPath"/> names each image file inside the package.</summary>
    public static XDocument Item(string identifier, string title, JsonNode body, Func<Guid, string> assetPath)
    {
        var parts = body["parts"] as JsonArray ?? [];
        if (parts.Count != 1) throw new BusinessRuleException("Content.QtiParts", "QTI dışa aktarımı şimdilik tek bölümlü soruları destekler.");
        var interaction = parts[0]!["interaction"] as JsonObject ?? [];
        var type = RichText.Str(interaction, "type") ?? "";
        if (!Exportable.Contains(type)) throw new BusinessRuleException("Content.QtiType", $"\"{type}\" türü QTI'ye henüz aktarılamıyor.");
        var points = QuestionBody.Num(parts[0]!["points"]) ?? 1;

        var item = new XElement(Ns + "qti-assessment-item",
            new XAttribute("identifier", identifier), new XAttribute("title", title), new XAttribute("adaptive", "false"), new XAttribute("time-dependent", "false"),
            new XAttribute(XNamespace.Xml + "lang", "tr"));
        XElement response, interactionElement; var template = MatchCorrect;
        var stem = Xhtml(body["stem"], assetPath);
        switch (type)
        {
            case "single": case "multiple": case "trueFalse":
            {
                List<(string Id, JsonNode? Content, string Text)> choices = type == "trueFalse"
                    ? new List<(string Id, JsonNode? Content, string Text)> { ("true", null, "Doğru"), ("false", null, "Yanlış") }
                    : (interaction["choices"] as JsonArray ?? []).Select(c => (RichText.Str(c, "id")!, c?["content"], "")).ToList();
                string[] correct = type switch
                {
                    "multiple" => (interaction["correct"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToArray(),
                    "trueFalse" => [interaction["correct"] is JsonValue v && v.TryGetValue<bool>(out var b) && b ? "true" : "false"],
                    _ => [RichText.Str(interaction, "correct") ?? ""]
                };
                response = Declaration(type == "multiple" ? "multiple" : "single", "identifier", correct);
                interactionElement = new XElement(Ns + "qti-choice-interaction", new XAttribute("response-identifier", "RESPONSE"),
                    new XAttribute("max-choices", type == "multiple" ? 0 : 1), new XAttribute("shuffle", interaction["shuffle"] is JsonValue s && s.TryGetValue<bool>(out var sh) && sh ? "true" : "false"),
                    choices.Select(c => new XElement(Ns + "qti-simple-choice", new XAttribute("identifier", c.Id), c.Content is null ? (object)c.Text : Inline(c.Content, assetPath))));
                break;
            }
            case "shortText": case "numeric":
            {
                var numeric = type == "numeric";
                string[] accepted = numeric ? [Convert.ToString(QuestionBody.Num(interaction["answer"]) ?? 0, System.Globalization.CultureInfo.InvariantCulture)]
                    : (interaction["accepted"] as JsonArray ?? []).Select(x => x!.GetValue<string>()).ToArray();
                response = Declaration("single", numeric ? "float" : "string", accepted.Take(1));
                if (!numeric && accepted.Length > 1)
                {
                    response.Add(new XElement(Ns + "qti-mapping", new XAttribute("default-value", 0),
                        accepted.Select(a => new XElement(Ns + "qti-map-entry", new XAttribute("map-key", a), new XAttribute("mapped-value", points),
                            new XAttribute("case-sensitive", interaction["caseSensitive"] is JsonValue c && c.TryGetValue<bool>(out var cs) && cs ? "true" : "false")))));
                    template = MapResponse;
                }
                interactionElement = new XElement(Ns + "p", new XElement(Ns + "qti-text-entry-interaction", new XAttribute("response-identifier", "RESPONSE"),
                    new XAttribute("expected-length", numeric ? 10 : 30)));
                break;
            }
            case "order":
            {
                var items = (interaction["items"] as JsonArray ?? []).ToList();
                response = Declaration("ordered", "identifier", (interaction["correctOrder"] as JsonArray ?? []).Select(x => x!.GetValue<string>()));
                interactionElement = new XElement(Ns + "qti-order-interaction", new XAttribute("response-identifier", "RESPONSE"), new XAttribute("shuffle", "true"),
                    items.Select(c => new XElement(Ns + "qti-simple-choice", new XAttribute("identifier", RichText.Str(c, "id")!), Inline(c?["content"], assetPath))));
                break;
            }
            default: // match
            {
                var pairs = (interaction["pairs"] as JsonArray ?? []).Select(p => $"{RichText.Str(p, "left")} {RichText.Str(p, "right")}");
                response = Declaration("multiple", "directedPair", pairs);
                XElement Set(string field, bool many) => new(Ns + "qti-simple-match-set",
                    (interaction[field] as JsonArray ?? []).Select(c => new XElement(Ns + "qti-simple-associable-choice", new XAttribute("identifier", RichText.Str(c, "id")!),
                        new XAttribute("match-max", many ? 0 : 1), Inline(c?["content"], assetPath))));
                var oneToMany = interaction["oneToMany"] is JsonValue m && m.TryGetValue<bool>(out var otm) && otm;
                interactionElement = new XElement(Ns + "qti-match-interaction", new XAttribute("response-identifier", "RESPONSE"), new XAttribute("shuffle", "true"),
                    new XAttribute("max-associations", 0), Set("left", oneToMany), Set("right", true));
                break;
            }
        }
        item.Add(response,
            new XElement(Ns + "qti-outcome-declaration", new XAttribute("identifier", "SCORE"), new XAttribute("cardinality", "single"), new XAttribute("base-type", "float"),
                new XElement(Ns + "qti-default-value", new XElement(Ns + "qti-value", 0))),
            new XElement(Ns + "qti-outcome-declaration", new XAttribute("identifier", "MAXSCORE"), new XAttribute("cardinality", "single"), new XAttribute("base-type", "float"),
                new XElement(Ns + "qti-default-value", new XElement(Ns + "qti-value", points))),
            new XElement(Ns + "qti-item-body", stem, interactionElement),
            new XElement(Ns + "qti-response-processing", new XAttribute("template", template)));
        if (body["solution"] is JsonObject solution)
            item.Add(new XElement(Ns + "qti-modal-feedback", new XAttribute("outcome-identifier", "SCORE"), new XAttribute("show-hide", "hide"), new XAttribute("identifier", "SOLUTION"),
                new XElement(Ns + "qti-content-body", Xhtml(solution, assetPath))));
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), item);
    }

    private static XElement Declaration(string cardinality, string baseType, IEnumerable<string> values) =>
        new(Ns + "qti-response-declaration", new XAttribute("identifier", "RESPONSE"), new XAttribute("cardinality", cardinality), new XAttribute("base-type", baseType),
            new XElement(Ns + "qti-correct-response", values.Select(v => new XElement(Ns + "qti-value", v))));

    /// <summary>An IMS content package with the item and its files.</summary>
    public static byte[] Package(string identifier, XDocument item, IReadOnlyDictionary<string, byte[]> files)
    {
        var manifest = new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(Cp + "manifest", new XAttribute("identifier", "MANIFEST-" + identifier),
                new XElement(Cp + "metadata", new XElement(Cp + "schema", "QTI Package"), new XElement(Cp + "schemaversion", "3.0.0")),
                new XElement(Cp + "organizations"),
                new XElement(Cp + "resources", new XElement(Cp + "resource", new XAttribute("identifier", identifier), new XAttribute("type", "imsqti_item_xmlv3p0"),
                    new XAttribute("href", "item.xml"), new XElement(Cp + "file", new XAttribute("href", "item.xml")),
                    files.Keys.Select(f => new XElement(Cp + "file", new XAttribute("href", f)))))));
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] bytes) { using var stream = zip.CreateEntry(name).Open(); stream.Write(bytes); }
            Add("imsmanifest.xml", Encoding.UTF8.GetBytes(manifest.ToString(SaveOptions.None)));
            Add("item.xml", Encoding.UTF8.GetBytes(item.Declaration + "\n" + item.Root));
            foreach (var (name, bytes) in files) Add(name, bytes);
        }
        return memory.ToArray();
    }

    public sealed record Imported(string Title, JsonObject? Body, string? Problem);

    /// <summary>Items of a QTI 3.0 file: an item XML or a package (every item XML in it). Unsupported items come back with the reason.</summary>
    public static IReadOnlyList<Imported> Read(byte[] file)
    {
        var documents = new List<(string Name, XDocument Xml)>();
        if (file.Length >= 4 && file[0] == 0x50 && file[1] == 0x4B)
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && !e.FullName.EndsWith("imsmanifest.xml", StringComparison.OrdinalIgnoreCase)).Take(300))
            {
                if (entry.Length > 2_000_000) continue;
                using var stream = entry.Open();
                if (Load(stream) is { } xml && xml.Root?.Name.LocalName == "qti-assessment-item") documents.Add((entry.FullName, xml));
            }
        }
        else if (Load(new MemoryStream(file)) is { } single) documents.Add(("item.xml", single));
        if (documents.Count == 0) throw new BusinessRuleException("Content.QtiFile", "Dosyada QTI 3.0 soru (qti-assessment-item) bulunamadı.");
        return documents.Select(d => ReadItem(d.Name, d.Xml)).ToArray();
    }

    private static XDocument? Load(Stream stream)
    {
        // No DTDs, no external entities.
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 5_000_000 });
        try { return XDocument.Load(reader); } catch (XmlException) { return null; }
    }

    private static Imported ReadItem(string name, XDocument xml)
    {
        var root = xml.Root!; var ns = root.Name.Namespace;
        var title = (string?)root.Attribute("title") ?? Path.GetFileNameWithoutExtension(name);
        var body = root.Element(ns + "qti-item-body");
        if (body is null) return new(title, null, "qti-item-body yok.");
        var responseId = "RESPONSE";
        string[] Correct(string id) => root.Elements(ns + "qti-response-declaration").FirstOrDefault(r => (string?)r.Attribute("identifier") == id)
            ?.Element(ns + "qti-correct-response")?.Elements(ns + "qti-value").Select(v => v.Value.Trim()).ToArray() ?? [];
        var choice = body.Descendants(ns + "qti-choice-interaction").FirstOrDefault();
        var text = body.Descendants(ns + "qti-text-entry-interaction").FirstOrDefault();
        var interactions = body.Descendants().Count(e => e.Name.LocalName.EndsWith("-interaction", StringComparison.Ordinal));
        if (interactions != 1) return new(title, null, interactions == 0 ? "Etkileşim yok." : "Birden çok etkileşimli sorular henüz alınamıyor.");
        JsonObject interaction;
        if (choice is not null)
        {
            responseId = (string?)choice.Attribute("response-identifier") ?? responseId;
            var options = choice.Elements(ns + "qti-simple-choice").Select(c => ((string)c.Attribute("identifier")!, Text(c))).ToList();
            var correct = Correct(responseId);
            var max = (int?)choice.Attribute("max-choices") ?? 1;
            var ids = options.Select((o, i) => (Original: o.Item1, Id: ((char)('A' + i)).ToString(), o.Item2)).ToList();
            string Map(string original) => ids.FirstOrDefault(x => x.Original == original).Id ?? "";
            var list = new JsonArray(ids.Select(x => (JsonNode)new JsonObject { ["id"] = x.Id, ["content"] = Doc(x.Item3) }).ToArray());
            interaction = max == 1
                ? new JsonObject { ["type"] = "single", ["choices"] = list, ["correct"] = correct.Length > 0 ? Map(correct[0]) : null }
                : new JsonObject { ["type"] = "multiple", ["choices"] = list, ["correct"] = new JsonArray(correct.Select(c => (JsonNode)Map(c)).ToArray()), ["scoring"] = "allOrNothing" };
            choice.Remove();
        }
        else if (text is not null)
        {
            responseId = (string?)text.Attribute("response-identifier") ?? responseId;
            var declaration = root.Elements(ns + "qti-response-declaration").FirstOrDefault(r => (string?)r.Attribute("identifier") == responseId);
            var accepted = Correct(responseId).Concat(declaration?.Descendants(ns + "qti-map-entry").Select(e => (string)e.Attribute("map-key")!) ?? []).Distinct().ToArray();
            interaction = (string?)declaration?.Attribute("base-type") is "float" or "integer" && double.TryParse(accepted.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? new JsonObject { ["type"] = "numeric", ["answer"] = number, ["tolerance"] = 0, ["toleranceKind"] = "absolute" }
                : new JsonObject { ["type"] = "shortText", ["accepted"] = new JsonArray(accepted.Select(a => (JsonNode)a).ToArray()) };
            text.Remove();
        }
        else return new(title, null, "Şimdilik yalnız seçmeli ve yazılı yanıtlı (text-entry) QTI soruları alınabilir.");
        var stem = string.Join("\n", body.Elements().Select(Text).Where(t => t.Length > 0));
        var question = new JsonObject
        {
            ["stem"] = Doc(stem),
            ["parts"] = new JsonArray(new JsonObject { ["id"] = "a", ["points"] = 1, ["interaction"] = interaction })
        };
        return new(title.Length > 200 ? title[..200] : title, question, null);
    }

    private static string Text(XElement element) => string.Join(" ", element.DescendantNodes().OfType<XText>().Select(t => t.Value.Trim()).Where(t => t.Length > 0));

    private static JsonObject Doc(string text) => new()
    {
        ["type"] = "doc",
        ["content"] = new JsonArray(text.Split('\n').Where(l => l.Trim().Length > 0)
            .Select(l => (JsonNode)new JsonObject { ["type"] = "paragraph", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = l.Trim() }) }).ToArray())
    };

    // --- rich text → XHTML -------------------------------------------------------------------------------------------
    private static XElement Xhtml(JsonNode? doc, Func<Guid, string> assetPath) => new(Ns + "div", Nodes(doc?["content"], assetPath));
    private static IEnumerable<object> Inline(JsonNode? doc, Func<Guid, string> assetPath)
    {
        var blocks = doc?["content"] as JsonArray ?? [];
        // A one-paragraph choice is written inline, as QTI choices usually are.
        return blocks.Count == 1 && RichText.Str(blocks[0], "type") == "paragraph" ? Nodes(blocks[0]!["content"], assetPath) : Nodes(blocks, assetPath);
    }

    private static IEnumerable<object> Nodes(JsonNode? list, Func<Guid, string> assetPath)
    {
        foreach (var node in list as JsonArray ?? [])
        {
            var content = Nodes(node?["content"], assetPath);
            switch (RichText.Str(node, "type"))
            {
                case "paragraph": yield return new XElement(Ns + "p", content); break;
                case "heading": yield return new XElement(Ns + (RichText.Int(node!["attrs"]?["level"]) == 4 ? "h4" : "h3"), content); break;
                case "bulletList": yield return new XElement(Ns + "ul", content); break;
                case "orderedList": yield return new XElement(Ns + "ol", content); break;
                case "premiseList": yield return new XElement(Ns + "ol", new XAttribute("type", "I"), content); break;
                case "listItem": yield return new XElement(Ns + "li", content); break;
                case "blockquote": yield return new XElement(Ns + "blockquote", content); break;
                case "table": yield return new XElement(Ns + "table", new XElement(Ns + "tbody", content)); break;
                case "tableRow": yield return new XElement(Ns + "tr", content); break;
                case "tableCell": yield return new XElement(Ns + "td", content); break;
                case "tableHeader": yield return new XElement(Ns + "th", content); break;
                case "hardBreak": yield return new XElement(Ns + "br"); break;
                case "horizontalRule": yield return new XElement(Ns + "hr"); break;
                case "inlineMath": yield return new XElement(Ns + "span", new XAttribute("class", "math-tex"), $"\\({RichText.Str(node!["attrs"], "latex")}\\)"); break;
                case "blockMath": yield return new XElement(Ns + "div", new XAttribute("class", "math-tex"), $"\\[{RichText.Str(node!["attrs"], "latex")}\\]"); break;
                case "image":
                    if (Guid.TryParse(RichText.Str(node!["attrs"], "assetId"), out var id))
                        yield return new XElement(Ns + "img", new XAttribute("src", assetPath(id)), new XAttribute("alt", RichText.Str(node["attrs"], "alt") ?? ""));
                    break;
                case "text":
                {
                    object text = RichText.Str(node, "text") ?? "";
                    foreach (var mark in node!["marks"] as JsonArray ?? [])
                        text = RichText.Str(mark, "type") switch
                        {
                            "bold" => new XElement(Ns + "strong", text), "italic" => new XElement(Ns + "em", text), "underline" => new XElement(Ns + "u", text),
                            "superscript" => new XElement(Ns + "sup", text), "subscript" => new XElement(Ns + "sub", text), "highlight" => new XElement(Ns + "mark", text),
                            _ => text
                        };
                    yield return text;
                    break;
                }
                default: foreach (var c in content) yield return c; break;
            }
        }
    }
}
