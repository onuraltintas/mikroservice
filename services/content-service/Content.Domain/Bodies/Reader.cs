using System.Text.Json;
using System.Text.Json.Nodes;

namespace Content.Domain.Bodies;

/// <summary>Reads the fields of one interaction (or one gap) and reports what is wrong, by path.</summary>
internal sealed class Reader(JsonObject node, string path, BodyIssueList issues)
{
    public JsonObject Node => node;

    private string At(string field) => field.Length == 0 ? path : $"{path}.{field}";

    public void Structure(string field, string code, string message) => issues.Structure(At(field), code, message);

    public void Incomplete(string field, string code, string message) => issues.Incomplete(At(field), code, message);

    /// <summary>A list of <c>{id, content: doc}</c>; returns the valid ids.</summary>
    public HashSet<string> Items(string field, int min)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (node[field] is null)
        {
            Incomplete(field, "Question.ItemsMissing", $"En az {min} seçenek eklenmeli.");
            return ids;
        }
        if (node[field] is not JsonArray list)
        {
            Structure(field, "Question.ItemsNotList", "Seçenekler bir liste olmalıdır.");
            return ids;
        }
        if (list.Count > QuestionBody.MaxOptions) Structure(field, "Question.TooManyItems", $"En çok {QuestionBody.MaxOptions} seçenek olabilir.");
        if (list.Count < min) Incomplete(field, "Question.TooFewItems", $"En az {min} seçenek eklenmeli.");
        for (var i = 0; i < list.Count; i++)
        {
            var itemPath = $"{At(field)}[{i}]";
            if (list[i] is not JsonObject item)
            {
                issues.Structure(itemPath, "Question.ItemInvalid", "Her seçenek bir nesne olmalıdır.");
                continue;
            }
            var id = RichText.Str(item, "id");
            if (!Ids.IsValid(id)) issues.Structure(itemPath + ".id", "Question.ItemId", Ids.Rule);
            else if (!ids.Add(id!)) issues.Structure(itemPath + ".id", "Question.ItemIdTaken", "Seçenek kimlikleri benzersiz olmalıdır.");
            RichText.Check(item["content"], itemPath + ".content", issues);
            if (item["content"] is JsonObject && RichText.IsEmpty(item["content"]))
                issues.Incomplete(itemPath + ".content", "Question.ItemEmpty", "Seçenek boş kalamaz. Kullanmayacaksanız silin.");
        }
        return ids;
    }

    public void OneOf(string field, IReadOnlySet<string> ids, string missing)
    {
        var value = RichText.Str(node, field);
        if (node[field] is null) Incomplete(field, "Question.CorrectMissing", missing);
        else if (value is null) Structure(field, "Question.CorrectInvalid", "Doğru yanıt bir seçenek kimliği olmalıdır.");
        else if (!ids.Contains(value)) Incomplete(field, "Question.CorrectUnknown", "Doğru yanıt olarak seçilen seçenek artık yok.");
    }

    public void SomeOf(string field, IReadOnlySet<string> ids, string missing)
    {
        if (node[field] is null)
        {
            Incomplete(field, "Question.CorrectMissing", missing);
            return;
        }
        if (node[field] is not JsonArray list || list.Any(item => RichText.Str(item is null ? null : new JsonObject { ["v"] = item.DeepClone() }, "v") is null))
        {
            Structure(field, "Question.CorrectInvalid", "Doğru yanıtlar seçenek kimliklerinden oluşan bir liste olmalıdır.");
            return;
        }
        var values = list.Select(item => item!.GetValue<string>()).ToArray();
        if (values.Length == 0) Incomplete(field, "Question.CorrectMissing", missing);
        if (values.Distinct(StringComparer.Ordinal).Count() != values.Length) Structure(field, "Question.CorrectRepeated", "Aynı yanıt iki kez seçilmiş.");
        if (values.Any(value => !ids.Contains(value))) Incomplete(field, "Question.CorrectUnknown", "Doğru olarak seçilen bir seçenek artık yok.");
    }

    public void Bool(string field, bool required, string? missing = null)
    {
        if (node[field] is null)
        {
            if (required) Incomplete(field, "Question.ValueMissing", missing ?? "Değer seçilmemiş.");
            return;
        }
        if (node[field] is not JsonValue value || value.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
            Structure(field, "Question.BoolInvalid", "Değer doğru ya da yanlış (true/false) olmalıdır.");
    }

    public void Enum(string field, string[] allowed)
    {
        if (node[field] is null) return;
        var value = RichText.Str(node, field);
        if (value is null || !allowed.Contains(value))
            Structure(field, "Question.OptionInvalid", $"Değer şunlardan biri olmalıdır: {string.Join(", ", allowed)}.");
    }

    /// <summary>An object keyed by the given ids; every id needs a value that passes <paramref name="valid"/>.</summary>
    public void Map(string field, IReadOnlySet<string> keys, Func<JsonNode?, bool> valid, string missing)
    {
        if (node[field] is null)
        {
            if (keys.Count > 0) Incomplete(field, "Question.CorrectMissing", missing);
            return;
        }
        if (node[field] is not JsonObject map)
        {
            Structure(field, "Question.CorrectInvalid", "Doğru yanıtlar kimlik → değer eşlemesi olmalıdır.");
            return;
        }
        foreach (var (key, value) in map)
        {
            if (!keys.Contains(key)) Incomplete($"{field}.{key}", "Question.CorrectUnknown", "Bu yanıt artık olmayan bir öğeye ait.");
            else if (!valid(value)) Structure($"{field}.{key}", "Question.CorrectInvalid", "Bu öğenin yanıtı geçerli değil.");
        }
        if (keys.Any(key => !map.ContainsKey(key))) Incomplete(field, "Question.CorrectMissing", missing);
    }

    public int Strings(string field, string missing, int min = 1, int maxLength = 200)
    {
        if (node[field] is null)
        {
            Incomplete(field, "Question.ValuesMissing", missing);
            return 0;
        }
        if (node[field] is not JsonArray list || list.Any(item => item is not JsonValue v || v.GetValueKind() != JsonValueKind.String))
        {
            Structure(field, "Question.ValuesInvalid", "Değerler metin listesi olmalıdır.");
            return 0;
        }
        var values = list.Select(item => item!.GetValue<string>()).ToArray();
        if (values.Count(value => !string.IsNullOrWhiteSpace(value)) < min) Incomplete(field, "Question.ValuesMissing", missing);
        if (values.Length > QuestionBody.MaxOptions) Structure(field, "Question.TooManyValues", $"En çok {QuestionBody.MaxOptions} değer olabilir.");
        if (values.Any(value => value.Length > maxLength)) Structure(field, "Question.ValueTooLong", $"Her değer en çok {maxLength} karakter olabilir.");
        return values.Length;
    }

    public void Text(string field, int maxLength, string missing)
    {
        var value = RichText.Str(node, field);
        if (node[field] is null || (value is not null && string.IsNullOrWhiteSpace(value))) Incomplete(field, "Question.ValueMissing", missing);
        else if (value is null) Structure(field, "Question.TextInvalid", "Değer metin olmalıdır.");
        else if (value.Length > maxLength) Structure(field, "Question.ValueTooLong", $"En çok {maxLength} karakter olabilir.");
    }

    public void Latex(string field, string missing) => Text(field, RichText.MaxLatexLength, missing);

    public void Ref(string field, IReadOnlySet<string> ids, string missing) => OneOf(field, ids, missing);

    public void IntRange(string field, int min, int max, bool required)
    {
        if (node[field] is null)
        {
            if (required) Incomplete(field, "Question.ValueMissing", $"{min}–{max} arasında bir değer girilmeli.");
            return;
        }
        if (RichText.Int(node[field]) is not { } value || value < min || value > max)
            Structure(field, "Question.IntRange", $"Değer {min}–{max} arasında bir tam sayı olmalıdır.");
    }

    public double? NumberRange(string field, double min, double max, bool required)
    {
        var value = QuestionBody.Num(node[field]);
        if (node[field] is null)
        {
            if (required) Incomplete(field, "Question.ValueMissing", "Bir sayı girilmeli.");
            return null;
        }
        if (value is null || value < min || value > max)
        {
            Structure(field, "Question.NumberRange", $"Değer {min}–{max} arasında bir sayı olmalıdır.");
            return null;
        }
        return value;
    }

    /// <summary>The gap definitions of a cloze part: one per gap node in the text, matched by id.</summary>
    public void Gaps(List<(string Kind, string Id, string Path)> slots, Action<Reader> required, Action<Reader>? extra = null)
    {
        var inText = slots.Where(slot => slot.Kind == "gap").Select(slot => slot.Id).ToList();
        if (inText.Count == 0) Incomplete("", "Question.NoGaps", "Metne en az bir boşluk ekleyin.");
        if (inText.Distinct(StringComparer.Ordinal).Count() != inText.Count) Structure("", "Question.GapRepeated", "Aynı boşluk metinde iki kez geçiyor.");
        var defined = new HashSet<string>(StringComparer.Ordinal);
        if (node["gaps"] is not null and not JsonArray)
        {
            Structure("gaps", "Question.GapsNotList", "Boşluklar bir liste olmalıdır.");
            return;
        }
        var list = node["gaps"] as JsonArray ?? [];
        for (var i = 0; i < list.Count; i++)
        {
            var gapPath = $"{At("gaps")}[{i}]";
            if (list[i] is not JsonObject gap)
            {
                issues.Structure(gapPath, "Question.GapInvalid", "Her boşluk bir nesne olmalıdır.");
                continue;
            }
            var id = RichText.Str(gap, "id");
            if (!Ids.IsValid(id)) issues.Structure(gapPath + ".id", "Question.GapId", Ids.Rule);
            else if (!defined.Add(id!)) issues.Structure(gapPath + ".id", "Question.GapIdTaken", "Boşluk kimlikleri benzersiz olmalıdır.");
            else if (!inText.Contains(id!)) issues.Incomplete(gapPath, "Question.GapNotInText", "Bu boşluk metinde artık yok; silin ya da metne geri ekleyin.");
            var gapReader = new Reader(gap, gapPath, issues);
            required(gapReader);
            extra?.Invoke(gapReader);
        }
        foreach (var missing in inText.Where(id => !defined.Contains(id)).Distinct())
            Incomplete("gaps", "Question.GapUndefined", $"Metindeki \"{missing}\" boşluğunun yanıtı tanımlanmamış.");
    }

    public void Pairs(string field, IReadOnlySet<string> left, IReadOnlySet<string> right)
    {
        if (node[field] is null)
        {
            Incomplete(field, "Question.CorrectMissing", "Doğru eşleşmeler seçilmemiş.");
            return;
        }
        if (node[field] is not JsonArray list)
        {
            Structure(field, "Question.CorrectInvalid", "Eşleşmeler {left, right} listesi olmalıdır.");
            return;
        }
        if (list.Count == 0) Incomplete(field, "Question.CorrectMissing", "Doğru eşleşmeler seçilmemiş.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            var (l, r) = (RichText.Str(list[i], "left"), RichText.Str(list[i], "right"));
            if (l is null || r is null) issues.Structure($"{At(field)}[{i}]", "Question.PairInvalid", "Eşleşmede sol ve sağ kimlik olmalıdır.");
            else if (!left.Contains(l) || !right.Contains(r)) issues.Incomplete($"{At(field)}[{i}]", "Question.PairUnknown", "Eşleşmedeki bir öğe artık yok.");
            else if (!seen.Add(l + "\u0001" + r)) issues.Structure($"{At(field)}[{i}]", "Question.PairRepeated", "Aynı eşleşme iki kez var.");
        }
        if (node["oneToMany"] is not JsonValue many || many.GetValueKind() != JsonValueKind.True)
        {
            var lefts = list.Select(pair => RichText.Str(pair, "left")).Where(value => value is not null).ToArray();
            if (lefts.Distinct().Count() != lefts.Length) Structure(field, "Question.PairOneToOne", "Bire bir eşleştirmede bir öğe yalnız bir kez eşleşir.");
        }
    }

    public void Permutation(string field, IReadOnlySet<string> ids)
    {
        if (node[field] is null)
        {
            Incomplete(field, "Question.CorrectMissing", "Doğru sıra belirlenmemiş.");
            return;
        }
        if (node[field] is not JsonArray list || list.Any(item => item is not JsonValue v || v.GetValueKind() != JsonValueKind.String))
        {
            Structure(field, "Question.CorrectInvalid", "Doğru sıra kimlik listesi olmalıdır.");
            return;
        }
        var order = list.Select(item => item!.GetValue<string>()).ToArray();
        if (order.Length != ids.Count || !order.ToHashSet(StringComparer.Ordinal).SetEquals(ids))
            Incomplete(field, "Question.OrderIncomplete", "Doğru sıra her öğeyi bir kez içermeli.");
    }

    public void NumericAnswer(HashSet<string> parameters)
    {
        var answer = node["answer"];
        if (answer is null) Incomplete("answer", "Question.ValueMissing", "Doğru sayı yazılmamış.");
        else if (answer is JsonObject formula)
        {
            var text = RichText.Str(formula, "formula");
            if (parameters.Count == 0) Structure("answer", "Question.FormulaWithoutParameters", "Formüllü yanıt yalnız parametreli sorularda kullanılabilir.");
            else if (string.IsNullOrWhiteSpace(text)) Incomplete("answer.formula", "Question.ValueMissing", "Yanıt formülü yazılmamış.");
            else if (text.Length > 500) Structure("answer.formula", "Question.ValueTooLong", "Formül en çok 500 karakter olabilir.");
        }
        else if (QuestionBody.Num(answer) is null) Structure("answer", "Question.NumberInvalid", "Doğru yanıt bir sayı (ya da parametreli soruda formül) olmalıdır.");
        NumberRange("tolerance", 0, 1e12, required: false);
        Enum("toleranceKind", ["absolute", "percent"]);
        if (node["unit"] is not null)
        {
            var unit = RichText.Str(node, "unit");
            if (unit is null || unit.Length > 30) Structure("unit", "Question.UnitInvalid", "Birim en çok 30 karakterlik bir metin olmalıdır.");
        }
        IntRange("decimals", 0, 10, required: false);
    }

    /// <summary>The scoring guide of answers a person scores: criteria, each with levels and points.</summary>
    public void Rubric()
    {
        if (node["rubric"] is null) return;
        if (node["rubric"] is not JsonArray criteria)
        {
            Structure("rubric", "Question.RubricNotList", "Dereceli puanlama anahtarı ölçüt listesi olmalıdır.");
            return;
        }
        for (var i = 0; i < criteria.Count; i++)
        {
            var at = $"{At("rubric")}[{i}]";
            if (string.IsNullOrWhiteSpace(RichText.Str(criteria[i], "criterion"))) issues.Incomplete(at + ".criterion", "Question.RubricCriterion", "Ölçüt adı yazılmalı.");
            if (criteria[i]?["levels"] is not JsonArray levels || levels.Count < 2)
            {
                issues.Incomplete(at + ".levels", "Question.RubricLevels", "Her ölçütte en az iki düzey olmalı.");
                continue;
            }
            for (var j = 0; j < levels.Count; j++)
            {
                if (QuestionBody.Num(levels[j]?["points"]) is not (>= 0 and <= 100))
                    issues.Structure($"{at}.levels[{j}].points", "Question.RubricPoints", "Düzey puanı 0–100 arasında olmalıdır.");
                if (string.IsNullOrWhiteSpace(RichText.Str(levels[j], "description")))
                    issues.Incomplete($"{at}.levels[{j}].description", "Question.RubricDescription", "Düzeyin açıklaması yazılmalı.");
            }
        }
    }

    public void Image(string field)
    {
        if (node[field] is not JsonObject image)
        {
            Incomplete(field, "Question.ImageMissing", "Görsel seçilmemiş.");
            return;
        }
        if (!Guid.TryParse(RichText.Str(image, "assetId"), out var id) || id == Guid.Empty)
            Incomplete(field + ".assetId", "Question.ImageMissing", "Görsel seçilmemiş.");
        if (string.IsNullOrWhiteSpace(RichText.Str(image, "alt")))
            Incomplete(field + ".alt", "RichText.AltMissing", "Görselin alternatif metni yazılmalı.");
    }

    /// <summary>Regions on an image, in coordinates from 0 to 1 so they survive resizing.</summary>
    public HashSet<string> Regions(string field)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (node[field] is not JsonArray list || list.Count == 0)
        {
            Incomplete(field, "Question.RegionsMissing", "Görsel üzerinde en az bir bölge çizilmeli.");
            return ids;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"{At(field)}[{i}]";
            var id = RichText.Str(list[i], "id");
            if (!Ids.IsValid(id)) issues.Structure(at + ".id", "Question.RegionId", Ids.Rule);
            else if (!ids.Add(id!)) issues.Structure(at + ".id", "Question.RegionIdTaken", "Bölge kimlikleri benzersiz olmalıdır.");
            var shape = RichText.Str(list[i], "shape");
            var coords = (list[i]?["coords"] as JsonArray)?.Select(QuestionBody.Num).ToArray();
            var count = shape switch { "rect" => 4, "circle" => 3, "polygon" => -1, _ => 0 };
            if (count == 0) issues.Structure(at + ".shape", "Question.RegionShape", "Bölge şekli rect, circle ya da polygon olmalıdır.");
            else if (coords is null || coords.Any(value => value is null or < 0 or > 1)
                     || (count > 0 && coords.Length != count) || (count < 0 && (coords.Length < 6 || coords.Length % 2 != 0)))
                issues.Structure(at + ".coords", "Question.RegionCoords", "Bölge koordinatları 0–1 arasında olmalı (dikdörtgen 4, çember 3, çokgen en az 3 nokta).");
        }
        return ids;
    }

    public void ImageLabel()
    {
        Image("image");
        var mode = RichText.Str(node, "mode");
        if (mode is not ("text" or "select" or "drag")) Structure("mode", "Question.LabelMode", "Etiketleme biçimi text, select ya da drag olmalıdır.");
        var tokens = mode == "drag" ? Items("tokens", min: 1) : [];
        if (node["targets"] is not JsonArray targets || targets.Count == 0)
        {
            Incomplete("targets", "Question.TargetsMissing", "Görsel üzerinde en az bir etiket kutusu yerleştirilmeli.");
            return;
        }
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < targets.Count; i++)
        {
            var at = $"{At("targets")}[{i}]";
            if (targets[i] is not JsonObject target)
            {
                issues.Structure(at, "Question.TargetInvalid", "Her etiket kutusu bir nesne olmalıdır.");
                continue;
            }
            var id = RichText.Str(target, "id");
            if (!Ids.IsValid(id)) issues.Structure(at + ".id", "Question.TargetId", Ids.Rule);
            else if (!ids.Add(id!)) issues.Structure(at + ".id", "Question.TargetIdTaken", "Etiket kimlikleri benzersiz olmalıdır.");
            if (QuestionBody.Num(target["x"]) is not (>= 0 and <= 1) || QuestionBody.Num(target["y"]) is not (>= 0 and <= 1))
                issues.Structure(at, "Question.TargetPosition", "Etiketin yeri (x, y) 0–1 arasında olmalıdır.");
            var r = new Reader(target, at, issues);
            switch (mode)
            {
                case "text": r.Strings("accepted", "Kabul edilen en az bir yanıt yazılmalı."); break;
                case "select":
                    var count = r.Strings("options", "Seçenekler yazılmalı.", min: 2);
                    var correct = RichText.Int(target["correct"]);
                    if (correct is null) r.Incomplete("correct", "Question.GapCorrect", "Doğru seçenek seçilmemiş.");
                    else if (correct < 0 || correct >= count) r.Structure("correct", "Question.GapCorrectRange", "Doğru seçenek listede yok.");
                    break;
                case "drag": r.Ref("correct", tokens, "Bu kutuya gelecek kart seçilmemiş."); break;
            }
        }
    }

    /// <summary>A JSXGraph board: the visible window, optionally a grid and axes.</summary>
    public void Board(string field)
    {
        if (node[field] is not JsonObject board)
        {
            Structure(field, "Question.BoardMissing", "Çizim alanı (board) tanımlanmalıdır.");
            return;
        }
        var (xMin, xMax, yMin, yMax) = (QuestionBody.Num(board["xMin"]), QuestionBody.Num(board["xMax"]), QuestionBody.Num(board["yMin"]), QuestionBody.Num(board["yMax"]));
        if (xMin is null || xMax is null || yMin is null || yMax is null || xMin >= xMax || yMin >= yMax)
            Structure(field, "Question.BoardWindow", "Çizim alanında xMin < xMax ve yMin < yMax olmalıdır.");
        if (board.ToJsonString().Length > RichText.MaxBoardLength) Structure(field, "Question.BoardTooLarge", "Çizim alanı tanımı çok büyük.");
    }

    /// <summary>The objects the student is expected to draw; the player compares within the tolerance.</summary>
    public void Expected(string field, string[] kinds)
    {
        if (node[field] is not JsonArray list || list.Count == 0)
        {
            Incomplete(field, "Question.ExpectedMissing", "Öğrencinin çizmesi beklenen en az bir nesne tanımlanmalı.");
            return;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var kind = RichText.Str(list[i], "kind");
            if (kind is null || !kinds.Contains(kind))
                issues.Structure($"{At(field)}[{i}].kind", "Question.ExpectedKind", $"Beklenen nesne türü şunlardan biri olmalıdır: {string.Join(", ", kinds)}.");
            else if (list[i] is JsonObject obj && obj.Where(p => p.Key != "kind").Any(p => !NumbersOrNested(p.Value)))
                issues.Structure($"{At(field)}[{i}]", "Question.ExpectedValues", "Beklenen nesnenin değerleri sayı ya da sayı listesi olmalıdır.");
        }
    }

    private static bool NumbersOrNested(JsonNode? value) => value switch
    {
        JsonValue v => v.GetValueKind() is JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False,
        JsonArray a => a.All(NumbersOrNested),
        _ => false
    };

    public void NumberLine()
    {
        var (min, max, step) = (QuestionBody.Num(node["min"]), QuestionBody.Num(node["max"]), QuestionBody.Num(node["step"]));
        if (min is null || max is null || step is null || min >= max || step <= 0)
            Structure("", "Question.NumberLineRange", "Sayı doğrusunda en küçük < en büyük değer ve 0'dan büyük adım olmalıdır.");
        if (node["expected"] is not JsonArray list || list.Count == 0)
        {
            Incomplete("expected", "Question.ExpectedMissing", "İşaretlenmesi beklenen nokta ya da aralık tanımlanmalı.");
            return;
        }
        for (var i = 0; i < list.Count; i++)
        {
            var at = $"{At("expected")}[{i}]";
            switch (RichText.Str(list[i], "kind"))
            {
                case "point" when QuestionBody.Num(list[i]?["value"]) is not null: break;
                case "interval" when QuestionBody.Num(list[i]?["from"]) is { } from && QuestionBody.Num(list[i]?["to"]) is { } to && from < to: break;
                default:
                    issues.Structure(at, "Question.NumberLineExpected", "Beklenen işaret bir nokta (value) ya da aralık (from < to) olmalıdır.");
                    break;
            }
        }
    }

    public void Chart()
    {
        Enum("chartKind", ["bar", "line"]);
        if (RichText.Str(node, "chartKind") is null) Incomplete("chartKind", "Question.ValueMissing", "Grafik türü seçilmemiş.");
        var categories = Strings("categories", "Grafiğin kategorileri yazılmalı.");
        if (node["answer"] is not JsonArray answer || answer.Any(value => QuestionBody.Num(value) is null))
            Incomplete("answer", "Question.ChartAnswer", "Her kategorinin doğru değeri girilmeli.");
        else if (answer.Count != categories) Structure("answer", "Question.ChartAnswerCount", "Doğru değer sayısı kategori sayısıyla aynı olmalıdır.");
        NumberRange("tolerance", 0, 1e12, required: false);
        if (node["yMax"] is not null && QuestionBody.Num(node["yMax"]) is not (> 0)) Structure("yMax", "Question.NumberRange", "Eksenin en büyük değeri 0'dan büyük olmalıdır.");
    }

    public void Upload()
    {
        string[] allowed = ["application/pdf", "image/jpeg", "image/png", "image/webp", "audio/mpeg", "audio/mp4", "video/mp4",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "application/vnd.openxmlformats-officedocument.presentationml.presentation"];
        if (node["accept"] is not JsonArray accept || accept.Count == 0 || accept.Any(item => RichText.Str(new JsonObject { ["v"] = item?.DeepClone() }, "v") is not { } type || !allowed.Contains(type)))
            Structure("accept", "Question.UploadTypes", "Kabul edilen dosya türleri listeden seçilmelidir (PDF, görsel, ses, video, Office).");
        IntRange("maxMegabytes", 1, 200, required: true);
    }
}
