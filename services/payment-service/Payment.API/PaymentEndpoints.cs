using EduPlatform.Shared.Security.Services;
using Payment.Domain;
using Payment.Infrastructure;

namespace Payment.API;

public static class PaymentEndpoints
{
    public sealed record ParseStatementRequest(string? FileName, string? ContentBase64, string? CodePrefix);
    public sealed record ParsedLine(int Index, DateOnly Date, bool IsIncoming, long AmountMinorUnits, string Description, string? Counterparty,
        string? Iban, long? BalanceMinorUnits, string? Reference, string Key, string? PaymentCode);
    public sealed record PreviewStatementRequest(string? FileName, string? ContentBase64);
    public sealed record ReadStatementRequest(string? FileName, string? ContentBase64, StatementMapping? Mapping, string? CodePrefix, string? CodeAlphabet);
    public sealed record ReadLine(DateTime BookedAt, decimal Amount, string Description, string? Sender, string? Reference, string? PaymentCode);
    public const int MaxStatementBytes = 5 * 1024 * 1024;
    public const int MaxStatementLines = 5_000;

    public static void MapPaymentEndpoints(this WebApplication app)
    {
        var internalApi = app.MapGroup("/api/internal/payments")
            .AddEndpointFilter(async (context, next) =>
            {
                var http = context.HttpContext;
                if (!InternalServiceAuthentication.IsValid(http.Request, http.RequestServices.GetRequiredService<IConfiguration>())) return Results.Unauthorized();
                try { return await next(context); }
                catch (PaymentRuleException ex) { return Results.BadRequest(new { code = ex.Code, message = ex.Message }); }
            });

        internalApi.MapGet("/accounts/{app}/{ownerId}", async (string app, string ownerId, PaymentOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.GetAccountAsync(app, ownerId, ct)));
        internalApi.MapPut("/accounts/{app}/{ownerId}", async (string app, string ownerId, AccountUpdate update, PaymentOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.SaveAccountAsync(app, ownerId, update, ct)));

        internalApi.MapPost("/checkouts", async (StartCheckout request, PaymentOperations ops, CancellationToken ct) =>
            Results.Ok(await ops.StartAsync(request, ct)));
        internalApi.MapGet("/checkouts/{app}/{id:guid}", async (string app, Guid id, PaymentOperations ops, CancellationToken ct) =>
            await ops.GetAsync(app, id, ct) is { } view ? Results.Ok(view) : Results.NotFound());

        // Bank transfer helpers: read a statement file (Excel, CSV, MT940) and check an IBAN. Matching to debts is the product's.
        internalApi.MapPost("/statements/parse", (ParseStatementRequest request) =>
        {
            byte[] content;
            try { content = Convert.FromBase64String(request.ContentBase64 ?? ""); }
            catch (FormatException) { return Results.BadRequest(new { code = "Statement.File", message = "Dosya okunamadı." }); }
            if (content.Length is 0 or > MaxStatementBytes) return Results.BadRequest(new { code = "Statement.File", message = "Dosya boş ya da 5 MB'tan büyük." });
            if (request.CodePrefix is { } p && !PaymentCodes.IsValidPrefix(p)) return Results.BadRequest(new { code = "Statement.Prefix", message = "Kod öneki 2-5 büyük harf olmalı." });
            IReadOnlyList<StatementLine> lines;
            try { lines = StatementParser.Parse(request.FileName ?? "ekstre.csv", content); }
            catch (Exception ex) when (ex is InvalidDataException or FormatException or System.IO.FileFormatException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException)
            {
                return Results.BadRequest(new { code = "Statement.Format", message = "Ekstre dosyası okunamadı. Excel, CSV ya da MT940 yükleyin." });
            }
            if (lines.Count > MaxStatementLines) return Results.BadRequest(new { code = "Statement.TooLong", message = $"Bir dosyada en çok {MaxStatementLines} satır olabilir." });
            return Results.Ok(new
            {
                lines = lines.Select(l => new ParsedLine(l.Index, l.Date, l.IsIncoming, l.AmountMinorUnits, l.Description, l.Counterparty, l.Iban,
                    l.BalanceMinorUnits, l.Reference, l.Key, request.CodePrefix is { } prefix ? PaymentCodes.Find($"{l.Description} {l.Reference}", prefix) : null))
            });
        });
        // The table reader (Billing): a preview with guessed columns, then the incoming lines under the confirmed columns.
        internalApi.MapPost("/statements/preview", (PreviewStatementRequest request) =>
        {
            if (Decode(request.ContentBase64) is not { } content) return FileProblem();
            try
            {
                var rows = StatementTable.ReadRows(content);
                return Results.Ok(new { rows = rows.Take(StatementTable.PreviewRows), totalRows = rows.Count, suggested = StatementTable.SuggestMapping(rows) });
            }
            catch (StatementException ex) { return Results.BadRequest(new { code = "Statement.Format", message = ex.Message }); }
        });
        internalApi.MapPost("/statements/read", (ReadStatementRequest request) =>
        {
            if (Decode(request.ContentBase64) is not { } content) return FileProblem();
            if (request.CodePrefix is { } prefix && !PaymentCodes.IsValidPrefix(prefix) || request.CodeAlphabet is { } alphabet && !PaymentCodes.IsValidAlphabet(alphabet))
                return Results.BadRequest(new { code = "Statement.Prefix", message = "Kod öneki ya da alfabesi geçersiz." });
            IReadOnlyList<IReadOnlyList<string>> rows;
            try { rows = StatementTable.ReadRows(content); }
            catch (StatementException ex) { return Results.BadRequest(new { code = "Statement.Format", message = ex.Message }); }
            var m = request.Mapping;
            if (m is null || m.HeaderRow < 0 || m.HeaderRow >= rows.Count || new[] { m.DateColumn, m.DescriptionColumn, m.AmountColumn }.Any(column => column is < 0 or > 200)
                || m.DirectionColumn is not null && string.IsNullOrWhiteSpace(m.IncomingValue))
                return Results.BadRequest(new { code = "Statement.Mapping", message = "Sütun eşleştirmesi geçersiz; tarih, açıklama ve tutar sütunlarını seçin." });
            var lines = StatementTable.ReadLines(rows, m).Select(l => new ReadLine(l.BookedAt, l.Amount, l.Description, l.Sender, l.Reference,
                request.CodePrefix is { } code ? PaymentCodes.Find(l.Description, code, request.CodeAlphabet) : null)).ToList();
            return Results.Ok(new { iban = StatementTable.StatementIban(rows, m.HeaderRow), lines });
        });

        internalApi.MapGet("/iban/{iban}", (string iban) =>
        {
            var normalized = Iban.Normalize(iban);
            var valid = Iban.IsValidTurkish(normalized);
            return Results.Ok(new { iban = normalized, valid, bank = valid ? Iban.Bank(normalized) : null });
        });
        internalApi.MapPost("/payment-codes/{prefix}", (string prefix) =>
            PaymentCodes.IsValidPrefix(prefix) ? Results.Ok(new { code = PaymentCodes.New(prefix) }) : Results.BadRequest(new { code = "Code.Prefix", message = "Kod öneki 2-5 büyük harf olmalı." }));

        // ---- Provider callbacks (public through the gateway; authenticity comes from the provider check) ----
        app.MapPost("/api/payments/callbacks/iyzico/{checkoutId:guid}", async (Guid checkoutId, HttpRequest request, PaymentOperations ops, CancellationToken ct) =>
        {
            var form = request.HasFormContentType ? (await request.ReadFormAsync(ct)).ToDictionary(k => k.Key, v => v.Value.ToString()) : [];
            var checkout = await ops.CompleteAsync("iyzico", checkoutId, form, ct);
            // iyzico posts the payer's browser here: send it back to the product's result page.
            return checkout is null ? Results.BadRequest() : Results.Redirect(checkout.ReturnUrl + (checkout.ReturnUrl.Contains('?') ? "&" : "?") + "checkout=" + checkout.Id.ToString("D"));
        }).DisableAntiforgery();

        // PayTR calls one notification address per merchant account: /api/payments/callbacks/paytr (set in the PayTR panel).
        app.MapPost("/api/payments/callbacks/paytr", async (HttpRequest request, PaymentOperations ops, CancellationToken ct) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest();
            var form = (await request.ReadFormAsync(ct)).ToDictionary(k => k.Key, v => v.Value.ToString());
            if (!Guid.TryParseExact(form.GetValueOrDefault("merchant_oid") ?? "", "N", out var checkoutId)) return Results.BadRequest();
            var checkout = await ops.CompleteAsync("paytr", checkoutId, form, ct);
            // PayTR expects the plain text "OK" once the notification is accepted.
            return checkout is null ? Results.BadRequest("PAYTR notification failed: bad hash") : Results.Text("OK");
        }).DisableAntiforgery();
    }

    private static byte[]? Decode(string? base64)
    {
        try { return Convert.FromBase64String(base64 ?? "") is { Length: > 0 and <= MaxStatementBytes } content ? content : null; }
        catch (FormatException) { return null; }
    }

    private static IResult FileProblem() => Results.BadRequest(new { code = "Statement.File", message = "Ekstre dosyasını seçin (CSV ya da .xlsx, en çok 5 MB)." });
}
