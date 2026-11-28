using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notification.Infrastructure.Services;

/// <summary>The platform SMS account a provider sends from (decrypted only for the call).</summary>
public sealed record TextProviderAccount(string UserCode, string Password, string SenderName);

/// <summary>One send attempt. <see cref="Permanent"/> failures are not tried again.</summary>
public sealed record TextSendResult(bool Sent, string? ProviderMessageId, bool Permanent, string? Error)
{
    public static TextSendResult Ok(string? id) => new(true, id, false, null);
    public static TextSendResult Fail(string error, bool permanent) => new(false, null, permanent, error);
}

public sealed record TextSenderNamesResult(bool Ok, IReadOnlyList<string> SenderNames, string? Error);

/// <summary>A text-message provider (28.11.2026: Netgsm). Informational messages only; commercial SMS needs İYS.</summary>
public interface ITextMessageProvider
{
    string Name { get; }
    Task<TextSendResult> SendAsync(TextProviderAccount account, string recipient, string body, CancellationToken ct);
    /// <summary>The account's approved sender names. Costs no credit, so it is also the credential check.</summary>
    Task<TextSenderNamesResult> SenderNamesAsync(TextProviderAccount account, CancellationToken ct);
}

/// <summary>
/// Netgsm REST v2: POST /sms/rest/v2/send and GET /sms/rest/v2/msgheader with HTTP Basic (subscriber number : API
/// sub-user password). Netgsm answers errors as JSON, usually with HTTP 406, so the body is read whatever the status.
/// </summary>
public sealed class NetgsmTextMessageProvider(HttpClient http) : ITextMessageProvider
{
    public const string BaseAddress = "https://api.netgsm.com.tr/";
    public string Name => "Netgsm";

    // Codes of /sms/rest/v2/send (Netgsm SDKs): 20 text, 30 credentials/API access/IP, 40 sender name, 50/51 İYS,
    // 70 parameters — fixing them needs a person, so they are not retried. 80 (sending limit) and 85 (same text to the
    // same number too often) and anything else may pass later.
    private static readonly Dictionary<string, string> Errors = new()
    {
        ["20"] = "Mesaj metni hatalı ya da çok uzun.",
        ["30"] = "Netgsm kullanıcı adı/şifresi hatalı, API yetkisi yok ya da IP kısıtı var.",
        ["40"] = "Gönderici adı (başlık) Netgsm hesabında tanımlı değil.",
        ["50"] = "Hesap İYS kontrollü gönderime uygun değil.",
        ["51"] = "Hesabın İYS marka bilgisi yok.",
        ["70"] = "Netgsm'e eksik ya da hatalı parametre gitti.",
        ["80"] = "Netgsm gönderim sınırı aşıldı.",
        ["85"] = "Aynı numaraya aynı mesaj kısa sürede çok kez gönderildi.",
    };
    private static readonly HashSet<string> Permanent = ["20", "30", "40", "50", "51", "70"];

    /// <summary>Netgsm wants Turkish mobile numbers as 5XXXXXXXXX; anything else is not a mobile number we can text.</summary>
    public static string? NormalizePhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0090")) digits = digits[4..];
        else if (digits.StartsWith("90") && digits.Length == 12) digits = digits[2..];
        else if (digits.StartsWith('0') && digits.Length == 11) digits = digits[1..];
        return digits.Length == 10 && digits[0] == '5' ? digits : null;
    }

    public async Task<TextSendResult> SendAsync(TextProviderAccount account, string recipient, string body, CancellationToken ct)
    {
        var number = NormalizePhone(recipient);
        if (number is null) return TextSendResult.Fail("Geçerli bir cep telefonu numarası değil.", permanent: true);
        var turkish = body.Any(c => "çğıöşüÇĞİÖŞÜ".Contains(c));
        using var request = new HttpRequestMessage(HttpMethod.Post, "sms/rest/v2/send")
        {
            Content = JsonContent.Create(new SendBody(account.SenderName, turkish ? "TR" : null, "0", [new SendMessage(body, number)]))
        };
        Authorize(request, account);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var reply = await ReadAsync(response, ct);
            if (reply?.Code == "00" && !string.IsNullOrWhiteSpace(reply.JobId)) return TextSendResult.Ok(reply.JobId);
            if (reply?.Code is { } code)
                return TextSendResult.Fail($"Netgsm {code}: {Errors.GetValueOrDefault(code, reply.Description ?? "bilinmeyen hata")}", Permanent.Contains(code));
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return TextSendResult.Fail($"Netgsm 30: {Errors["30"]}", permanent: true);
            return TextSendResult.Fail($"Netgsm beklenmeyen yanıt (HTTP {(int)response.StatusCode}).", permanent: false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return TextSendResult.Fail($"Netgsm'e ulaşılamadı: {ex.GetType().Name}", permanent: false);
        }
    }

    public async Task<TextSenderNamesResult> SenderNamesAsync(TextProviderAccount account, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "sms/rest/v2/msgheader");
        Authorize(request, account);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var reply = await ReadAsync(response, ct);
            if (reply?.Code == "00") return new TextSenderNamesResult(true, reply.MsgHeaders ?? [], null);
            var code = reply?.Code ?? (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden ? "30" : null);
            return new TextSenderNamesResult(false, [], code is null ? $"Netgsm beklenmeyen yanıt (HTTP {(int)response.StatusCode})."
                : $"Netgsm {code}: {Errors.GetValueOrDefault(code, reply?.Description ?? "bilinmeyen hata")}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new TextSenderNamesResult(false, [], $"Netgsm'e ulaşılamadı: {ex.GetType().Name}");
        }
    }

    private static void Authorize(HttpRequestMessage request, TextProviderAccount account) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{account.UserCode}:{account.Password}")));

    private static async Task<Reply?> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text) || text.TrimStart()[0] != '{') return null;
        try { return JsonSerializer.Deserialize<Reply>(text, Json); } catch (JsonException) { return null; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private sealed record SendBody(
        [property: JsonPropertyName("msgheader")] string MsgHeader,
        [property: JsonPropertyName("encoding"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Encoding,
        [property: JsonPropertyName("iysfilter")] string IysFilter,
        [property: JsonPropertyName("messages")] IReadOnlyList<SendMessage> Messages);

    private sealed record SendMessage([property: JsonPropertyName("msg")] string Msg, [property: JsonPropertyName("no")] string No);

    private sealed class Reply
    {
        [JsonConverter(typeof(StringOrNumber))] public string? Code { get; set; }
        [JsonConverter(typeof(StringOrNumber))] public string? JobId { get; set; }
        public string? Description { get; set; }
        public List<string>? MsgHeaders { get; set; }
    }

    /// <summary>Netgsm returns codes and job ids as strings; a number (or a job id too long for a long) is read as text.</summary>
    private sealed class StringOrNumber : JsonConverter<string?>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan.ToArray()),
            JsonTokenType.Null => null,
            _ => throw new JsonException()
        };
        public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }
}
