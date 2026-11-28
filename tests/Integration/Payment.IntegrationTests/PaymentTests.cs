using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payment.Domain;
using Payment.Infrastructure;

namespace Payment.IntegrationTests;

// 28.11.2026: the shared payment service. A product keeps its owners' card accounts here, starts payments with its own
// reference and hears the verified result as PaymentCheckoutCompletedV1.
[Collection(PaymentCollection.Name)]
public sealed class PaymentTests(PaymentHost host)
{
    private const string PaytrKey = "paytr-merchant-key";
    private const string PaytrSalt = "paytr-merchant-salt";

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<string> PaytrOwnerAsync()
    {
        var owner = Guid.NewGuid().ToString();
        await Json(await host.Internal().PutAsJsonAsync($"/api/internal/payments/accounts/site-takip/{owner}",
            new { provider = "paytr", enabled = true, testMode = true, merchantIdOrApiKey = "123456", secret = PaytrKey, salt = PaytrSalt }));
        return owner;
    }

    private static object Start(string owner, string reference, long amount) => new
    {
        app = "site-takip", ownerId = owner, reference, amountMinorUnits = amount, description = "Çınar Park aidat ödemesi",
        buyer = new { name = "Ayşe", surname = "Yılmaz", email = "ayse@example.com", phone = "+905321112233", ip = "10.0.0.1", city = "İstanbul", address = "A-1" },
        returnUrl = "https://onalsitetakip.com/panel/odeme-sonuc?odeme=" + reference
    };

    private static FormUrlEncodedContent PaytrNotice(Guid checkout, string status, long total, string? hash = null)
    {
        var oid = checkout.ToString("N");
        var amount = total.ToString(CultureInfo.InvariantCulture);
        return new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["merchant_oid"] = oid, ["status"] = status, ["total_amount"] = amount,
            ["hash"] = hash ?? PaytrCardGateway.CallbackHash(oid, PaytrSalt, status, amount, PaytrKey)
        });
    }

    private async Task<List<JsonElement>> CompletedEventsAsync(Guid checkout)
    {
        await using var db = host.NewDb();
        var bodies = await db.Set<MassTransit.EntityFrameworkCoreIntegration.OutboxMessage>().AsNoTracking()
            .Where(m => m.MessageType.Contains("PaymentCheckoutCompletedV1")).Select(m => m.Body).ToListAsync();
        return bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("message").Clone())
            .Where(m => m.GetProperty("checkoutId").GetGuid() == checkout).ToList();
    }

    [Fact]
    public async Task Only_services_with_the_internal_key_get_in_and_callbacks_are_the_only_public_paths()
    {
        var anonymous = host.Public();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/internal/payments/accounts/site-takip/x")).StatusCode);
        anonymous.DefaultRequestHeaders.Add("X-Internal-Service-Key", "wrong-key-0123456789-0123456789-0123456789");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/internal/payments/checkouts", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(Guid.NewGuid(), "success", 100))).StatusCode);
    }

    [Fact]
    public async Task An_account_is_kept_per_product_and_owner_and_its_secrets_never_come_back()
    {
        var owner = Guid.NewGuid().ToString();
        var url = $"/api/internal/payments/accounts/site-takip/{owner}";
        var incomplete = await host.Internal().PutAsJsonAsync(url, new { provider = "paytr", enabled = true, testMode = true, merchantIdOrApiKey = "1", secret = "k" });
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);
        Assert.Contains("Payment.Incomplete", await incomplete.Content.ReadAsStringAsync());
        Assert.False((await Json(await host.Internal().GetAsync(url))).GetProperty("enabled").GetBoolean());

        var saved = await Json(await host.Internal().PutAsJsonAsync(url, new { provider = "paytr", enabled = true, testMode = true, merchantIdOrApiKey = "1", secret = "k", salt = "s" }));
        Assert.True(saved.GetProperty("hasSecret").GetBoolean());
        Assert.True(saved.GetProperty("hasSalt").GetBoolean());
        Assert.DoesNotContain("\"k\"", saved.GetRawText());
        Assert.False((await Json(await host.Internal().GetAsync($"/api/internal/payments/accounts/kurs/{owner}"))).GetProperty("enabled").GetBoolean(), "another product's owner is another account");

        // Switching provider forgets the old keys, so a PayTR key can never be sent to iyzico.
        var switched = await Json(await host.Internal().PutAsJsonAsync(url, new { provider = "iyzico", enabled = false, testMode = true }));
        Assert.False(switched.GetProperty("hasSecret").GetBoolean());
        await using var db = host.NewDb();
        Assert.DoesNotContain("k", (await db.MerchantAccounts.SingleAsync(a => a.OwnerId == owner)).ProtectedSecret ?? "");
    }

    [Fact]
    public async Task A_paytr_payment_completes_once_with_a_valid_hash_and_its_result_is_published()
    {
        var owner = await PaytrOwnerAsync();
        var reference = Guid.NewGuid().ToString();
        var started = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, reference, 153_831)));
        var id = started.GetProperty("id").GetGuid();
        Assert.Equal("https://www.paytr.com/odeme/guvenli/paytr-token", started.GetProperty("checkoutUrl").GetString());
        // A retried start with the same reference gives the same payment.
        Assert.Equal(id, (await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, reference, 153_831)))).GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, reference, 999))).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(id, "success", 153_831, hash: "forged"))).StatusCode);
        Assert.Empty(await CompletedEventsAsync(id));

        var ok = await host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(id, "success", 153_831));
        Assert.Equal("OK", await ok.Content.ReadAsStringAsync());
        Assert.Equal("OK", await (await host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(id, "success", 153_831))).Content.ReadAsStringAsync());

        var status = await Json(await host.Internal().GetAsync($"/api/internal/payments/checkouts/site-takip/{id}"));
        Assert.Equal((int)CheckoutStatus.Succeeded, status.GetProperty("status").GetInt32());
        var published = Assert.Single(await CompletedEventsAsync(id));
        Assert.True(published.GetProperty("succeeded").GetBoolean());
        Assert.Equal(reference, published.GetProperty("reference").GetString());
        Assert.Equal(owner, published.GetProperty("ownerId").GetString());
        Assert.Equal(153_831, published.GetProperty("paidMinorUnits").GetInt64());
        Assert.Equal(HttpStatusCode.NotFound, (await host.Internal().GetAsync($"/api/internal/payments/checkouts/kurs/{id}")).StatusCode);
    }

    [Fact]
    public async Task Two_notifications_at_once_complete_a_payment_once()
    {
        var owner = await PaytrOwnerAsync();
        var id = (await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, Guid.NewGuid().ToString(), 50_000)))).GetProperty("id").GetGuid();
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(id, "success", 50_000))));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Single(await CompletedEventsAsync(id));
    }

    [Fact]
    public async Task A_wrong_amount_or_a_failed_payment_is_published_as_failed()
    {
        var owner = await PaytrOwnerAsync();
        var id = (await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, Guid.NewGuid().ToString(), 50_000)))).GetProperty("id").GetGuid();
        await host.Public().PostAsync("/api/payments/callbacks/paytr", PaytrNotice(id, "success", 40_000));
        var published = Assert.Single(await CompletedEventsAsync(id));
        Assert.False(published.GetProperty("succeeded").GetBoolean());
        Assert.Contains("eşleşmiyor", published.GetProperty("failureReason").GetString());
    }

    [Fact]
    public async Task An_iyzico_payment_is_confirmed_by_a_server_side_retrieve_and_the_payer_goes_back_to_the_product()
    {
        var owner = Guid.NewGuid().ToString();
        await Json(await host.Internal().PutAsJsonAsync($"/api/internal/payments/accounts/site-takip/{owner}",
            new { provider = "iyzico", enabled = true, testMode = true, merchantIdOrApiKey = "sandbox-api", secret = "sandbox-secret" }));
        var reference = Guid.NewGuid().ToString();
        var started = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(owner, reference, 120_000)));
        var id = started.GetProperty("id").GetGuid();
        host.Providers.IyzicoDetails["iyz-token"] = $$"""{"status":"success","conversationId":"{{id:N}}","paymentStatus":"SUCCESS","paidPrice":"1200.00","paymentId":"987"}""";

        var callback = await host.Public().PostAsync($"/api/payments/callbacks/iyzico/{id}", new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "iyz-token" }));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal($"https://onalsitetakip.com/panel/odeme-sonuc?odeme={reference}&checkout={id}", callback.Headers.Location!.ToString());
        var published = Assert.Single(await CompletedEventsAsync(id));
        Assert.True(published.GetProperty("succeeded").GetBoolean());
        Assert.Equal("987", published.GetProperty("externalReference").GetString());

        // A token the provider does not confirm changes nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Public().PostAsync($"/api/payments/callbacks/iyzico/{Guid.NewGuid()}",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "iyz-token" }))).StatusCode);
    }

    [Fact]
    public async Task A_disabled_account_starts_nothing()
    {
        var response = await host.Internal().PostAsJsonAsync("/api/internal/payments/checkouts", Start(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), 10_000));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Payment.Disabled", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_statement_is_read_with_its_payment_codes_and_an_iban_is_checked()
    {
        var csv = "Tarih;Açıklama;Tutar;Bakiye\n27.11.2026;FAST ost 7k4q2m aidat;1.250,00;5.000,00\n27.11.2026;ELEKTRİK FATURASI;-300,50;4.699,50\n";
        var parsed = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/parse",
            new { fileName = "ekstre.csv", contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(csv)), codePrefix = "OST" }));
        var lines = parsed.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(2, lines.Count);
        Assert.True(lines[0].GetProperty("isIncoming").GetBoolean());
        Assert.Equal(125_000, lines[0].GetProperty("amountMinorUnits").GetInt64());
        Assert.Equal("OST-7K4Q2M", lines[0].GetProperty("paymentCode").GetString());
        Assert.False(lines[1].GetProperty("isIncoming").GetBoolean());
        Assert.Equal(JsonValueKind.Null, lines[1].GetProperty("paymentCode").ValueKind);

        var mt940 = ":20:STMT\n:61:2611271127C1450,00NTRFNONREF\n:86:OST-ABCDEF AIDAT\n";
        var fromMt940 = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/parse",
            new { fileName = "ekstre.sta", contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(mt940)), codePrefix = "OST" }));
        Assert.Equal("OST-ABCDEF", fromMt940.GetProperty("lines")[0].GetProperty("paymentCode").GetString());

        var iban = await Json(await host.Internal().GetAsync("/api/internal/payments/iban/TR33%200006%201005%201978%206457%208413%2026"));
        Assert.True(iban.GetProperty("valid").GetBoolean());
        Assert.Equal("TR330006100519786457841326", iban.GetProperty("iban").GetString());
        Assert.False((await Json(await host.Internal().GetAsync("/api/internal/payments/iban/TR330006100519786457841327"))).GetProperty("valid").GetBoolean());
        Assert.Matches("^EDU-[A-HJ-NP-Z2-9]{6}$", (await Json(await host.Internal().PostAsync("/api/internal/payments/payment-codes/EDU", null))).GetProperty("code").GetString()!);
    }

    [Fact]
    public void The_iyzico_authorisation_header_has_the_documented_shape()
    {
        var header = IyzicoCardGateway.Authorization("api", "secret", "123", "/payment/bin/check", "{}");
        Assert.StartsWith("IYZWSv2 ", header);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header["IYZWSv2 ".Length..]));
        Assert.Matches("^apiKey:api&randomKey:123&signature:[0-9a-f]{64}$", decoded);
    }

    [Fact]
    public async Task A_table_statement_is_previewed_with_guessed_columns_and_read_with_the_confirmed_ones()
    {
        var content = Convert.ToBase64String(HalkbankSample.File(HalkbankSample.Iban,
            ("08.09.2026", "2026-09-08-10.46.56.075171", "200,00", "A", "HAVALE,EDU-7K4Q2M,TR33"),
            ("08.09.2026", "2026-09-08-12.18.42.776000", "801,74", "B", "VERGİ TAHSİLATI")));
        var preview = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/preview", new { fileName = "halkbank.csv", contentBase64 = content }));
        var suggested = preview.GetProperty("suggested");
        Assert.Equal(6, suggested.GetProperty("headerRow").GetInt32());
        Assert.Equal("A", suggested.GetProperty("incomingValue").GetString());
        Assert.True(preview.GetProperty("rows").GetArrayLength() > 6);

        var read = await Json(await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/read", new
        {
            fileName = "halkbank.csv", contentBase64 = content, mapping = JsonSerializer.Deserialize<object>(suggested.GetRawText()),
            codePrefix = "EDU", codeAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ"
        }));
        Assert.Equal(HalkbankSample.Iban, read.GetProperty("iban").GetString());
        var line = Assert.Single(read.GetProperty("lines").EnumerateArray());
        Assert.Equal(200m, line.GetProperty("amount").GetDecimal());
        Assert.Equal("EDU-7K4Q2M", line.GetProperty("paymentCode").GetString());

        var bad = await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/read", new { fileName = "x.csv", contentBase64 = content, mapping = new { headerRow = 999, dateColumn = 0, descriptionColumn = 1, amountColumn = 2 } });
        Assert.Contains("Statement.Mapping", await bad.Content.ReadAsStringAsync());
        var xls = await host.Internal().PostAsJsonAsync("/api/internal/payments/statements/preview", new { fileName = "x.xls", contentBase64 = Convert.ToBase64String([0xD0, 0xCF, 0x11, 0xE0, 1, 2]) });
        Assert.Contains(".xls", await xls.Content.ReadAsStringAsync());
    }
}
