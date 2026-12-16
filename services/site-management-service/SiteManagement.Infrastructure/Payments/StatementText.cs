using System.Text.RegularExpressions;

namespace SiteManagement.Infrastructure.Payments;

/// <summary>
/// 15.12.2026: what a bank writes into the description when its statement has no separate sender column (VakıfBank and others):
/// the sender or receiver ("… A.Ş. AD SOYAD hesabından", "… nolu AD SOYAD hesabına"), the biller of an automatic payment
/// (", Sürmeli Gaz Tahsilatı") and a card shop; and the unit a resident writes ("G-14", "H blok daire 12", "g blok kat 5 daire 9").
/// </summary>
public static class StatementText
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Name = @"((?:(?!hesab|HESAB)[^()/,:;]){3,80}?)";
    private static readonly Regex Sender = new(@"(?:A\.Ş\.|A\.S\.|\bnolu|\bnumaralı|\bnumarali)\s+" + Name + @"\s+(?:hesabından|hesabindan|HESABINDAN|tarafından|tarafindan|TARAFINDAN)", Options);
    private static readonly Regex Receiver = new(@"(?:A\.Ş\.|A\.S\.|\bnolu)\s+" + Name + @"\s+(?:hesabına|hesabina|HESABINA)", Options);
    private static readonly Regex Shop = new(@"ISLEM NO\s*:\s*-\s*(.+?)\s{2,}", Options);
    private static readonly Regex Subscriber = new(@"(?:Hesap Numaras[ıi]|Abone Numaras[ıi]|Abone No|Sözleşme No|Sozlesme No|Tesisat No|Sicil No)\s*:?\s*(\d{6,30})", Options);

    /// <summary>
    /// The subscriber, contract or account number of an automatic bill ("Hesap Numarası:7542806162"): one biller can have several
    /// (electricity of block G and of block H), so a remembered category is tied to this number when there is one.
    /// </summary>
    public static string? SubscriberKey(string? description)
    {
        var match = Subscriber.Match(description ?? "");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// The site's own category for a suggested one, when exactly one of the categories the site already uses belongs to the same
    /// family ("SGK" → "Çalışan Sigorta", "Personel maaş" → "Çalışan Maaş"); otherwise the suggestion itself.
    /// </summary>
    public static string SiteCategory(string suggested, IReadOnlyList<string> siteCategories, Func<string, string> fold)
    {
        if (siteCategories.Count == 0 || siteCategories.Contains(suggested)) return suggested;
        string[] family = suggested switch
        {
            "Elektrik" => ["ELEKTRIK"],
            "Su" => [" SU "],
            "Doğalgaz" => ["GAZ", "ISINMA", "YAKIT"],
            "SGK" => ["SGK", "SIGORTA"],
            "Personel maaş" => ["MAAS", "PERSONEL UCRET"],
            "Asansör bakım" => ["ASANSOR"],
            "Temizlik" => ["TEMIZLIK"],
            "Güvenlik" => ["GUVENLIK"],
            "Bahçe" => ["BAHCE", "PEYZAJ"],
            "Banka masrafı" => ["BANKA", "MASRAF", "KOMISYON"],
            "Diğer" => ["DIGER"],
            _ => []
        };
        if (family.Length == 0) return suggested;
        var same = siteCategories.Where(c => family.Any(f => (" " + fold(c) + " ").Contains(f, StringComparison.Ordinal))).Distinct().ToList();
        return same.Count == 1 ? same[0] : suggested;
    }

    // Folded upper-case text (see PaymentChannelOperations.Normalize).
    private static readonly Regex UnitCode = new(@"\b([A-Z])\s*[-/.]?\s*(?:BLOK|BL)?\s*[-/.]?\s*(?:NO|NUMARA|DAIRE|D)?\s*[:.]?\s*(\d{1,3})\b", RegexOptions.CultureInvariant);
    private static readonly Regex BlockWord = new(@"\b([A-Z])\s*[-/.]?\s*BLOK", RegexOptions.CultureInvariant);
    private static readonly Regex Door = new(@"\b(?:DAIRE|NO|NUMARA)\s*[:.]?\s*(\d{1,3})\b", RegexOptions.CultureInvariant);

    /// <summary>The other party named in the description, or null.</summary>
    public static string? Counterparty(string description, bool incoming)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var match = (incoming ? Sender : Receiver).Match(description);
        if (match.Success) return Clean(match.Groups[1].Value);
        if (incoming) return null;
        var last = description.Split(',').Last().Trim();
        if (last.Contains("tahsilat", StringComparison.OrdinalIgnoreCase) || last.Contains("TAHSİLAT", StringComparison.Ordinal)) return Clean(last);
        var shop = Shop.Match(description);
        return shop.Success ? Clean(shop.Groups[1].Value) : null;
    }

    private static string? Clean(string value)
    {
        var text = Regex.Replace(value, @"\s+", " ").Trim(' ', '-', '.');
        return text.Length is < 3 or > 180 ? null : text;
    }

    /// <summary>The single unit the folded text names, or null. <paramref name="units"/>: (unit, block letter, number).</summary>
    public static Guid? Unit(string folded, IReadOnlyList<(Guid UnitId, char Block, int Number)> units)
    {
        if (units.Count == 0) return null;
        Guid? Find(char block, int number)
        {
            var found = units.Where(u => u.Block == block && u.Number == number).Select(u => u.UnitId).Distinct().ToList();
            return found.Count == 1 ? found[0] : null;
        }
        var hits = new HashSet<Guid>();
        foreach (Match m in UnitCode.Matches(folded))
            if (Find(m.Groups[1].Value[0], int.Parse(m.Groups[2].Value)) is { } unit) hits.Add(unit);
        if (hits.Count == 0)
        {
            var letters = units.Select(u => u.Block).Distinct().ToList();
            var named = BlockWord.Matches(folded).Select(m => m.Groups[1].Value[0]).Where(letters.Contains).Distinct().ToList();
            char? block = named.Count == 1 ? named[0] : letters.Count == 1 ? letters[0] : null;
            if (block is { } b)
                foreach (Match m in Door.Matches(folded))
                    if (Find(b, int.Parse(m.Groups[1].Value)) is { } unit) hits.Add(unit);
        }
        return hits.Count == 1 ? hits.First() : null;
    }

    /// <summary>The block letter and number of a unit: "G-14" in block "G Blok" is (G, 14); "5" in "A Blok" is (A, 5).</summary>
    public static (char Block, int Number)? Key(string blockName, string unitNumber, Func<string, string> fold)
    {
        var digits = new string(unitNumber.Where(char.IsDigit).ToArray());
        if (digits.Length is 0 or > 3) return null;
        var number = fold(unitNumber).FirstOrDefault(char.IsLetter);
        var block = number != default ? number : fold(blockName).FirstOrDefault(char.IsLetter);
        return block is >= 'A' and <= 'Z' ? (block, int.Parse(digits)) : null;
    }
}
