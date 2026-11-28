using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Payment.Infrastructure;

public sealed record CardCredentials(string MerchantIdOrApiKey, string Secret, string? Salt, bool TestMode);

public sealed record CardCheckoutRequest(
    Guid IntentId, long TotalMinorUnits, string Description, Guid BuyerId, string BuyerName, string BuyerSurname, string BuyerEmail,
    string BuyerPhone, string BuyerIp, string City, string Address, string CallbackUrl, string OkUrl, string FailUrl, string Category = "Hizmet");

public sealed record CardCheckoutResult(bool Ok, string? Token, string? CheckoutUrl, string? Error);

public sealed record CardVerification(bool Valid, bool Paid, long PaidMinorUnits, string? ExternalReference, string? Error);

/// <summary>The owner's own card acquirer (moved from Site Takip, 28.11.2026). Card data never reaches OnAl; the provider's hosted page takes it.</summary>
public interface ICardGateway
{
    string Key { get; }
    Task<CardCheckoutResult> StartAsync(CardCredentials credentials, CardCheckoutRequest request, CancellationToken ct);
    Task<CardVerification> VerifyAsync(CardCredentials credentials, Guid intentId, IReadOnlyDictionary<string, string> form, CancellationToken ct);
}

/// <summary>iyzico Checkout Form with IYZWSv2 (HMAC-SHA256) authorisation; the result is confirmed by a server-side retrieve.</summary>
public sealed class IyzicoCardGateway(HttpClient http) : ICardGateway
{
    public string Key => "iyzico";

    private static string BaseUrl(bool test) => test ? "https://sandbox-api.iyzipay.com" : "https://api.iyzipay.com";

    public static string Authorization(string apiKey, string secretKey, string randomKey, string uriPath, string body)
    {
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secretKey), Encoding.UTF8.GetBytes(randomKey + uriPath + body))).ToLowerInvariant();
        return "IYZWSv2 " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"apiKey:{apiKey}&randomKey:{randomKey}&signature:{signature}"));
    }

    private async Task<JsonObject?> PostAsync(CardCredentials c, string path, object payload, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(payload);
        var random = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) + RandomNumberGenerator.GetInt32(100000, 999999);
        using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl(c.TestMode) + path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.TryAddWithoutValidation("Authorization", Authorization(c.MerchantIdOrApiKey, c.Secret, random, path, body));
        request.Headers.TryAddWithoutValidation("x-iyzi-rnd", random);
        using var response = await http.SendAsync(request, ct);
        return await response.Content.ReadFromJsonAsync<JsonObject>(ct);
    }

    private static string Price(long minor) => (minor / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    public async Task<CardCheckoutResult> StartAsync(CardCredentials c, CardCheckoutRequest r, CancellationToken ct)
    {
        var address = new { contactName = $"{r.BuyerName} {r.BuyerSurname}", city = r.City, country = "Turkey", address = r.Address };
        var result = await PostAsync(c, "/payment/iyzipos/checkoutform/initialize/auth/ecom", new
        {
            locale = "tr", conversationId = r.IntentId.ToString("N"), price = Price(r.TotalMinorUnits), paidPrice = Price(r.TotalMinorUnits),
            currency = "TRY", basketId = r.IntentId.ToString("N"), paymentGroup = "PRODUCT", callbackUrl = r.CallbackUrl, enabledInstallments = new[] { 1 },
            buyer = new
            {
                id = r.BuyerId.ToString("N"), name = r.BuyerName, surname = r.BuyerSurname, gsmNumber = r.BuyerPhone, email = r.BuyerEmail,
                identityNumber = "11111111111", registrationAddress = r.Address, ip = r.BuyerIp, city = r.City, country = "Turkey"
            },
            shippingAddress = address, billingAddress = address,
            basketItems = new[] { new { id = r.IntentId.ToString("N"), name = r.Description, category1 = r.Category, itemType = "VIRTUAL", price = Price(r.TotalMinorUnits) } }
        }, ct);
        return result?["status"]?.GetValue<string>() == "success"
            ? new CardCheckoutResult(true, result["token"]?.GetValue<string>(), result["paymentPageUrl"]?.GetValue<string>(), null)
            : new CardCheckoutResult(false, null, null, result?["errorMessage"]?.GetValue<string>() ?? "iyzico ödeme oturumu açılamadı.");
    }

    public async Task<CardVerification> VerifyAsync(CardCredentials c, Guid intentId, IReadOnlyDictionary<string, string> form, CancellationToken ct)
    {
        if (!form.TryGetValue("token", out var token) || string.IsNullOrWhiteSpace(token))
            return new CardVerification(false, false, 0, null, "token yok");
        var result = await PostAsync(c, "/payment/iyzipos/checkoutform/auth/ecom/detail", new { locale = "tr", conversationId = intentId.ToString("N"), token }, ct);
        if (result?["status"]?.GetValue<string>() != "success" || result["conversationId"]?.GetValue<string>() != intentId.ToString("N"))
            return new CardVerification(true, false, 0, token, result?["errorMessage"]?.GetValue<string>() ?? "Ödeme doğrulanamadı.");
        var paid = result["paymentStatus"]?.GetValue<string>() == "SUCCESS";
        var paidPrice = decimal.Parse(result["paidPrice"]?.ToString() ?? "0", CultureInfo.InvariantCulture);
        return new CardVerification(true, paid, (long)Math.Round(paidPrice * 100m), result["paymentId"]?.ToString() ?? token, paid ? null : "Ödeme başarısız.");
    }
}

/// <summary>PayTR iFrame API: a token from get-token; the result arrives at the merchant callback with a signed hash.</summary>
public sealed class PaytrCardGateway(HttpClient http) : ICardGateway
{
    public string Key => "paytr";

    public static string Token(string merchantId, string ip, string oid, string email, string amount, string basket, string noInstallment,
        string maxInstallment, string currency, string testMode, string merchantKey, string merchantSalt) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(merchantKey),
            Encoding.UTF8.GetBytes(merchantId + ip + oid + email + amount + basket + noInstallment + maxInstallment + currency + testMode + merchantSalt)));

    public static string CallbackHash(string oid, string salt, string status, string totalAmount, string merchantKey) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(merchantKey), Encoding.UTF8.GetBytes(oid + salt + status + totalAmount)));

    public async Task<CardCheckoutResult> StartAsync(CardCredentials c, CardCheckoutRequest r, CancellationToken ct)
    {
        var oid = r.IntentId.ToString("N");
        var amount = r.TotalMinorUnits.ToString(CultureInfo.InvariantCulture);
        var basket = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { new object[] { r.Description, (r.TotalMinorUnits / 100m).ToString("0.00", CultureInfo.InvariantCulture), 1 } })));
        var test = c.TestMode ? "1" : "0";
        var fields = new Dictionary<string, string>
        {
            ["merchant_id"] = c.MerchantIdOrApiKey, ["user_ip"] = r.BuyerIp, ["merchant_oid"] = oid, ["email"] = r.BuyerEmail, ["payment_amount"] = amount,
            ["paytr_token"] = Token(c.MerchantIdOrApiKey, r.BuyerIp, oid, r.BuyerEmail, amount, basket, "1", "0", "TL", test, c.Secret, c.Salt ?? ""),
            ["user_basket"] = basket, ["debug_on"] = "0", ["no_installment"] = "1", ["max_installment"] = "0", ["user_name"] = $"{r.BuyerName} {r.BuyerSurname}",
            ["user_address"] = r.Address, ["user_phone"] = r.BuyerPhone, ["merchant_ok_url"] = r.OkUrl, ["merchant_fail_url"] = r.FailUrl,
            ["timeout_limit"] = "30", ["currency"] = "TL", ["test_mode"] = test, ["lang"] = "tr"
        };
        using var response = await http.PostAsync("https://www.paytr.com/odeme/api/get-token", new FormUrlEncodedContent(fields), ct);
        var result = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        return result?["status"]?.GetValue<string>() == "success" && result["token"]?.GetValue<string>() is { } token
            ? new CardCheckoutResult(true, token, $"https://www.paytr.com/odeme/guvenli/{token}", null)
            : new CardCheckoutResult(false, null, null, result?["reason"]?.GetValue<string>() ?? "PayTR ödeme oturumu açılamadı.");
    }

    public Task<CardVerification> VerifyAsync(CardCredentials c, Guid intentId, IReadOnlyDictionary<string, string> form, CancellationToken ct)
    {
        string F(string key) => form.TryGetValue(key, out var v) ? v : "";
        var expected = CallbackHash(F("merchant_oid"), c.Salt ?? "", F("status"), F("total_amount"), c.Secret);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(F("hash"))) || F("merchant_oid") != intentId.ToString("N"))
            return Task.FromResult(new CardVerification(false, false, 0, null, "bad hash"));
        var paid = F("status") == "success";
        long.TryParse(F("total_amount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var total);
        return Task.FromResult(new CardVerification(true, paid, total, F("merchant_oid"), paid ? null : F("failed_reason_msg")));
    }
}
