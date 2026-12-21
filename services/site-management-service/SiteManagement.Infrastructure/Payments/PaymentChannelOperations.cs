using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Application.Charges;
using SiteManagement.Application.Payments;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Charges;

namespace SiteManagement.Infrastructure.Payments;

public sealed record SiteFileStorageOptions(string RootPath);

/// <summary>Plan 2.6: the site's accounts, bank transfer notices with receipts, and statement import with automatic matching.</summary>
public sealed class PaymentChannelOperations(
    SiteManagementDbContext db,
    ChargeOperations charges,
    ISiteAttachmentScanner scanner,
    SiteFileStorageOptions storage,
    IPaymentService payments,
    TimeProvider timeProvider)
{
    private DateTimeOffset Now => timeProvider.GetUtcNow();

    // ---------------- Accounts ----------------

    public async Task<IReadOnlyList<AccountDto>> GetAccountsAsync(Guid propertyId, CancellationToken ct) =>
        await db.FinancialAccounts.AsNoTracking().Where(a => a.PropertyId == propertyId).OrderBy(a => a.Name)
            .Select(a => new AccountDto(a.Id, a.Name, a.AccountType, a.BankName, a.Iban, a.AccountHolderName, a.OpeningBalanceMinorUnits,
                a.ShowToResidents, a.IsActive)).ToListAsync(ct);

    public async Task<AccountDto> UpsertAccountAsync(Guid propertyId, Guid? id, UpsertAccountRequest req, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new FinanceRuleException("Account.Name", "Hesap adı zorunludur.");
        var iban = NormalizeIban(req.Iban);
        if (req.AccountType == AccountType.Bank && (iban is null || !IsValidTurkishIban(iban)))
            throw new FinanceRuleException("Account.Iban", "Geçerli bir TR IBAN girin (26 karakter).");
        if (req.ShowToResidents && req.AccountType != AccountType.Bank)
            throw new FinanceRuleException("Account.ShowCash", "Sakinlere yalnız banka hesabı gösterilebilir.");

        FinancialAccount account;
        if (id is null)
        {
            account = new FinancialAccount { Id = Guid.NewGuid(), PropertyId = propertyId, Currency = "TRY", CreatedAtUtc = Now };
            db.FinancialAccounts.Add(account);
        }
        else
        {
            account = await db.FinancialAccounts.FirstOrDefaultAsync(a => a.Id == id && a.PropertyId == propertyId, ct)
                ?? throw new FinanceRuleException("Account.NotFound", "Hesap bulunamadı.");
            if (account.OpeningBalanceMinorUnits != req.OpeningBalanceMinorUnits
                && await db.LedgerEntries.AnyAsync(e => e.FinancialAccountId == account.Id, ct))
                throw new FinanceRuleException("Account.OpeningLocked", "Hareket gören hesabın açılış bakiyesi değiştirilemez.");
        }

        account.Name = req.Name.Trim();
        account.AccountType = req.AccountType;
        account.BankName = string.IsNullOrWhiteSpace(req.BankName) ? BankFromIban(iban) : req.BankName.Trim();
        account.Iban = req.AccountType == AccountType.Bank ? iban : null;
        account.AccountHolderName = req.AccountHolderName?.Trim();
        account.OpeningBalanceMinorUnits = req.OpeningBalanceMinorUnits;
        account.ShowToResidents = req.ShowToResidents;
        account.IsActive = req.IsActive;
        Audit(propertyId, actor, id is null ? "AccountCreated" : "AccountUpdated", nameof(FinancialAccount), account.Id.ToString(),
            new { account.Name, account.AccountType, account.BankName, Iban = Mask(account.Iban), account.ShowToResidents, account.IsActive });
        await db.SaveChangesAsync(ct);
        return new AccountDto(account.Id, account.Name, account.AccountType, account.BankName, account.Iban, account.AccountHolderName,
            account.OpeningBalanceMinorUnits, account.ShowToResidents, account.IsActive);
    }

    public static string? NormalizeIban(string? iban) =>
        string.IsNullOrWhiteSpace(iban) ? null : new string(iban.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>TR + 24 digits with a valid ISO 13616 (mod 97) check.</summary>
    public static bool IsValidTurkishIban(string iban)
    {
        if (iban.Length != 26 || !iban.StartsWith("TR", StringComparison.Ordinal) || !iban[2..].All(char.IsDigit)) return false;
        var rearranged = iban[4..] + "2927" + iban[2..4]; // T=29, R=27
        return BigInteger.Parse(rearranged) % 97 == 1;
    }

    private static readonly Dictionary<string, string> Banks = new()
    {
        ["00010"] = "Ziraat Bankası", ["00012"] = "Halkbank", ["00015"] = "VakıfBank", ["00032"] = "TEB", ["00046"] = "Akbank",
        ["00059"] = "Şekerbank", ["00062"] = "Garanti BBVA", ["00064"] = "İş Bankası", ["00067"] = "Yapı Kredi", ["00111"] = "QNB",
        ["00134"] = "DenizBank", ["00205"] = "Kuveyt Türk", ["00206"] = "Türkiye Finans", ["00209"] = "Ziraat Katılım", ["00210"] = "Vakıf Katılım",
        ["00203"] = "Albaraka Türk", ["00123"] = "HSBC", ["00099"] = "ING", ["00146"] = "Odeabank", ["00143"] = "Aktif Bank"
    };

    public static string? BankFromIban(string? iban) =>
        iban is { Length: 26 } && Banks.TryGetValue(iban[4..9], out var bank) ? bank : null;

    private static string? Mask(string? iban) => iban is { Length: > 8 } ? $"{iban[..4]}…{iban[^4..]}" : iban;

    // ---------------- Payment info and reference codes ----------------

    private Task<List<ResidentPaymentAccountDto>> ResidentAccountsAsync(Guid propertyId, CancellationToken ct) =>
        db.FinancialAccounts.AsNoTracking()
            .Where(a => a.PropertyId == propertyId && a.IsActive && a.ShowToResidents && a.Iban != null)
            .Select(a => new ResidentPaymentAccountDto(a.Id, a.Name, a.BankName, a.Iban!, a.AccountHolderName)).ToListAsync(ct);

    /// <summary>21.12.2026: what residents see, for one flat; null when the flat is not in this site.</summary>
    public async Task<ResidentPaymentInfoDto?> GetUnitPaymentInfoAsync(Guid propertyId, Guid unitId, bool cardEnabled, CancellationToken ct)
    {
        var unit = await db.Units.Include(u => u.Block).FirstOrDefaultAsync(u => u.Id == unitId && u.PropertyId == propertyId, ct);
        if (unit is null) return null;
        return new ResidentPaymentInfoDto(await ResidentAccountsAsync(propertyId, ct),
            [new ResidentUnitReferenceDto(unit.Id, unit.Block?.Name ?? "", unit.UnitNumber, await EnsureReferenceAsync(unit, ct))], cardEnabled);
    }

    public async Task<ResidentPaymentInfoDto> GetResidentPaymentInfoAsync(Guid propertyId, Guid userId, bool cardEnabled, CancellationToken ct)
    {
        var accounts = await ResidentAccountsAsync(propertyId, ct);
        var unitIds = await db.UnitOccupancies.AsNoTracking()
            .Where(o => o.PropertyId == propertyId && o.IdentityUserId == userId && o.IsActive).Select(o => o.UnitId).Distinct().ToListAsync(ct);
        var units = new List<ResidentUnitReferenceDto>();
        foreach (var unitId in unitIds)
        {
            var unit = await db.Units.Include(u => u.Block).FirstAsync(u => u.Id == unitId, ct);
            units.Add(new ResidentUnitReferenceDto(unit.Id, unit.Block?.Name ?? "", unit.UnitNumber, await EnsureReferenceAsync(unit, ct)));
        }
        return new ResidentPaymentInfoDto(accounts, units, cardEnabled);
    }

    private const string ReferenceAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<string> EnsureReferenceAsync(Unit unit, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(unit.PaymentReference)) return unit.PaymentReference;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = "OST-" + RandomNumberGenerator.GetString(ReferenceAlphabet, 6);
            if (await db.Units.AnyAsync(u => u.PropertyId == unit.PropertyId && u.PaymentReference == code, ct)) continue;
            unit.PaymentReference = code;
            await db.SaveChangesAsync(ct);
            return code;
        }
        throw new InvalidOperationException("A unique payment reference could not be generated.");
    }

    // ---------------- Payment notices (havale bildirimi) ----------------

    public async Task<PaymentNoticeDto> CreateNoticeAsync(Guid propertyId, Guid userId, CreatePaymentNoticeRequest req, CancellationToken ct)
    {
        if (req.AmountMinorUnits <= 0) throw new FinanceRuleException("Notice.Amount", "Tutar sıfırdan büyük olmalıdır.");
        if (string.IsNullOrWhiteSpace(req.SenderName)) throw new FinanceRuleException("Notice.Sender", "Gönderen adı zorunludur.");
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        if (req.TransferDate > today.AddDays(1) || req.TransferDate < today.AddDays(-90))
            throw new FinanceRuleException("Notice.Date", "Havale tarihi son 90 gün içinde olmalıdır.");
        if (!await db.FinancialAccounts.AnyAsync(a => a.Id == req.FinancialAccountId && a.PropertyId == propertyId && a.ShowToResidents && a.IsActive, ct))
            throw new FinanceRuleException("Notice.Account", "Seçilen hesap sitenin ödeme hesabı değil.");
        if (await db.PaymentNotices.CountAsync(n => n.PropertyId == propertyId && n.SubmittedByUserId == userId && n.Status == PaymentNoticeStatus.Pending, ct) >= 10)
            throw new FinanceRuleException("Notice.TooMany", "Onay bekleyen çok fazla bildiriminiz var.");

        var notice = new PaymentNotice
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, UnitId = req.UnitId, SubmittedByUserId = userId, FinancialAccountId = req.FinancialAccountId,
            AmountMinorUnits = req.AmountMinorUnits, TransferDate = req.TransferDate, SenderName = req.SenderName.Trim(), Note = req.Note?.Trim(),
            ChargeIdsJson = JsonSerializer.Serialize(req.ChargeIds ?? []), CreatedAtUtc = Now
        };
        db.PaymentNotices.Add(notice);
        db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = propertyId, Kind = NotificationEventKind.NoticeCreated, RefId = notice.Id, CreatedAtUtc = Now });
        Audit(propertyId, userId, "PaymentNoticeCreated", nameof(PaymentNotice), notice.Id.ToString(), new { notice.AmountMinorUnits, notice.TransferDate });
        await db.SaveChangesAsync(ct);
        return (await GetNoticesAsync(propertyId, null, null, notice.Id, ct)).Single();
    }

    public async Task<(bool Ok, string? Error)> AttachReceiptAsync(Guid propertyId, Guid noticeId, Guid userId, string fileName, byte[] content, CancellationToken ct)
    {
        var notice = await db.PaymentNotices.FirstOrDefaultAsync(n => n.Id == noticeId && n.PropertyId == propertyId && n.SubmittedByUserId == userId, ct);
        if (notice is null) return (false, "Bildirim bulunamadı.");
        if (notice.Status != PaymentNoticeStatus.Pending) return (false, "Sonuçlanmış bildirime dekont eklenemez.");
        if (content.Length == 0 || content.Length > 5 * 1024 * 1024) return (false, "Dekont 5 MB'tan küçük olmalıdır.");
        var (valid, contentType, error) = LocalSiteAttachmentService.ValidateMagicBytes(content, fileName);
        if (!valid) return (false, error);
        var (clean, reason) = await scanner.ScanAsync(content, fileName, ct);
        if (!clean) return (false, reason ?? "Dosya güvenlik taramasından geçemedi.");

        var relative = Path.Combine(propertyId.ToString("N"), "notices", $"{notice.Id:N}{Path.GetExtension(fileName).ToLowerInvariant()}");
        var full = Path.Combine(storage.RootPath, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        notice.ReceiptPath = relative;
        notice.ReceiptContentType = contentType;
        notice.ReceiptFileName = Path.GetFileName(fileName);
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(byte[] Bytes, string ContentType, string FileName)?> GetReceiptAsync(Guid propertyId, Guid noticeId, Guid? onlySubmitter, CancellationToken ct)
    {
        var notice = await db.PaymentNotices.AsNoTracking().FirstOrDefaultAsync(n => n.Id == noticeId && n.PropertyId == propertyId
            && (onlySubmitter == null || n.SubmittedByUserId == onlySubmitter), ct);
        if (notice?.ReceiptPath is null) return null;
        var full = Path.Combine(storage.RootPath, notice.ReceiptPath);
        if (!File.Exists(full)) return null;
        return (await File.ReadAllBytesAsync(full, ct), notice.ReceiptContentType ?? "application/octet-stream", notice.ReceiptFileName ?? "dekont");
    }

    public async Task<IReadOnlyList<PaymentNoticeDto>> GetNoticesAsync(Guid propertyId, Guid? submitter, PaymentNoticeStatus? status, Guid? id, CancellationToken ct,
        int skip = 0, int take = 500) =>
        await (from n in db.PaymentNotices.AsNoTracking()
               join u in db.Units on n.UnitId equals u.Id
               join b in db.Blocks on u.BlockId equals b.Id
               where n.PropertyId == propertyId && (submitter == null || n.SubmittedByUserId == submitter)
                     && (status == null || n.Status == status) && (id == null || n.Id == id)
               orderby n.CreatedAtUtc descending
               select new PaymentNoticeDto(n.Id, n.UnitId, b.Name, u.UnitNumber, n.FinancialAccountId, n.AmountMinorUnits, n.TransferDate,
                   n.SenderName, n.Note, n.ReceiptPath != null, n.Status, n.RejectionReason, n.PaymentLedgerEntryId,
                   db.LedgerEntries.Where(e => e.Id == n.PaymentLedgerEntryId).Select(e => e.ReceiptNumber).FirstOrDefault(),
                   n.CreatedAtUtc, n.ReviewedAtUtc))
            .Skip(skip).Take(take).ToListAsync(ct);

    /// <summary>The manager confirms the money arrived: a payment is recorded and allocated; the resident gets a receipt.</summary>
    public async Task<PaymentNoticeDto> ApproveNoticeAsync(Guid propertyId, Guid noticeId, Guid actor, CancellationToken ct, Guid? statementLineId = null)
    {
        var notice = await db.PaymentNotices.FirstOrDefaultAsync(n => n.Id == noticeId && n.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Notice.NotFound", "Bildirim bulunamadı.");
        if (notice.Status != PaymentNoticeStatus.Pending) throw new FinanceRuleException("Notice.Done", "Bu bildirim zaten sonuçlanmış.");
        var result = await charges.RecordPaymentAsync(propertyId, new RecordPaymentRequest(notice.UnitId, notice.FinancialAccountId,
                statementLineId is null ? PaymentMethod.ManualBankTransfer : PaymentMethod.BankStatementAuto, notice.AmountMinorUnits,
                notice.TransferDate, $"Havale bildirimi: {notice.SenderName}", JsonSerializer.Deserialize<List<Guid>>(notice.ChargeIdsJson)),
            actor, ct);
        notice.Status = PaymentNoticeStatus.Approved;
        notice.PaymentLedgerEntryId = result.LedgerEntryId;
        notice.StatementLineId = statementLineId;
        notice.ReviewedByUserId = actor;
        notice.ReviewedAtUtc = Now;
        Audit(propertyId, actor, "PaymentNoticeApproved", nameof(PaymentNotice), notice.Id.ToString(), new { result.ReceiptNumber });
        await db.SaveChangesAsync(ct);
        return (await GetNoticesAsync(propertyId, null, null, notice.Id, ct)).Single();
    }

    public async Task<PaymentNoticeDto> RejectNoticeAsync(Guid propertyId, Guid noticeId, string reason, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new FinanceRuleException("Notice.Reason", "Red gerekçesi zorunludur.");
        var notice = await db.PaymentNotices.FirstOrDefaultAsync(n => n.Id == noticeId && n.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Notice.NotFound", "Bildirim bulunamadı.");
        if (notice.Status != PaymentNoticeStatus.Pending) throw new FinanceRuleException("Notice.Done", "Bu bildirim zaten sonuçlanmış.");
        notice.Status = PaymentNoticeStatus.Rejected;
        notice.RejectionReason = reason.Trim();
        db.NotificationOutbox.Add(new NotificationOutboxItem { Id = Guid.NewGuid(), PropertyId = propertyId, Kind = NotificationEventKind.NoticeRejected, RefId = notice.Id, CreatedAtUtc = Now });
        notice.ReviewedByUserId = actor;
        notice.ReviewedAtUtc = Now;
        Audit(propertyId, actor, "PaymentNoticeRejected", nameof(PaymentNotice), notice.Id.ToString(), new { reason });
        await db.SaveChangesAsync(ct);
        return (await GetNoticesAsync(propertyId, null, null, notice.Id, ct)).Single();
    }

    // ---------------- Statements ----------------

    /// <summary>Days between a bank line and a payment or expense already in the books for them to be the same money.</summary>
    private const int RecordedWindowDays = 3;

    public async Task<StatementStatusDto> GetStatementStatusAsync(Guid propertyId, Guid accountId, CancellationToken ct) =>
        new(accountId, await LastStatementDateAsync(propertyId, accountId, ct));

    private Task<DateOnly?> LastStatementDateAsync(Guid propertyId, Guid accountId, CancellationToken ct) =>
        (from l in db.BankStatementLines.AsNoTracking()
         join i in db.BankStatementImports.AsNoTracking() on l.ImportId equals i.Id
         where l.PropertyId == propertyId && i.FinancialAccountId == accountId
         select (DateOnly?)l.TransactionDate).MaxAsync(ct);

    /// <summary>
    /// Reads a statement. Lines before <paramref name="notBefore"/> (by default the last day already read from this account)
    /// are not taken; the last day itself is, and its lines already read are skipped by their key. A gap between the last
    /// statement and this file is reported.
    /// </summary>
    public async Task<StatementImportResultDto> ImportStatementAsync(Guid propertyId, Guid accountId, string fileName, byte[] content, Guid actor, CancellationToken ct,
        DateOnly? notBefore = null)
    {
        if (!await db.FinancialAccounts.AnyAsync(a => a.Id == accountId && a.PropertyId == propertyId && a.AccountType == AccountType.Bank, ct))
            throw new FinanceRuleException("Statement.Account", "Ekstre yalnız sitenin banka hesabına yüklenebilir.");
        // The shared payment service reads the file (Excel, CSV or MT940) and finds the OST- codes; matching stays here.
        IReadOnlyList<StatementFileLine> parsed;
        try { parsed = await payments.ParseStatementAsync(fileName, content, "OST", ct); }
        catch (FinanceRuleException ex) when (ex.Code is "Statement.Format" or "Statement.File")
        { throw new FinanceRuleException("Statement.Unreadable", "Ekstre dosyası okunamadı. Excel, CSV ya da MT940 yükleyin."); }
        if (parsed.Count == 0) throw new FinanceRuleException("Statement.Empty", "Dosyada işlem satırı bulunamadı.");

        var lastDate = await LastStatementDateAsync(propertyId, accountId, ct);
        var cutoff = notBefore ?? lastDate;
        var firstDay = parsed.Min(p => p.Date);
        var gap = lastDate is { } last && firstDay > last.AddDays(1)
            ? $"Son yüklenen ekstre {last:dd.MM.yyyy} tarihinde bitiyordu; bu dosya {firstDay:dd.MM.yyyy} ile başlıyor. Aradaki günlerin ekstresini de yükleyin."
            : null;
        var skippedBeforeCutoff = cutoff is { } from ? parsed.Count(p => p.Date < from) : 0;
        parsed = cutoff is { } since ? parsed.Where(p => p.Date >= since).ToList() : parsed;

        var keys = parsed.Select(p => p.Key).ToList();
        var existing = (await db.BankStatementLines.AsNoTracking().Where(l => l.PropertyId == propertyId && keys.Contains(l.ExternalTransactionHash))
            .Select(l => l.ExternalTransactionHash).ToListAsync(ct)).ToHashSet();

        var import = new BankStatementImport
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, FinancialAccountId = accountId, SourceFileName = Path.GetFileName(fileName),
            ProviderKey = "statement-file", UploadedByUserId = actor, UploadedAtUtc = Now
        };
        db.BankStatementImports.Add(import);

        var context = await MatchContextAsync(propertyId, ct);
        var created = new List<BankStatementLine>();
        foreach (var line in parsed.Where(p => !existing.Contains(p.Key)))
        {
            var entity = new BankStatementLine
            {
                Id = Guid.NewGuid(), ImportId = import.Id, PropertyId = propertyId, TransactionDate = line.Date, LineIndex = line.Index,
                Direction = line.IsIncoming ? BankLineDirection.IncomingCredit : BankLineDirection.OutgoingDebit, AmountMinorUnits = line.AmountMinorUnits,
                Description = line.Description.Length > 400 ? line.Description[..400] : line.Description,
                CounterpartyName = line.Counterparty ?? StatementText.Counterparty(line.Description, line.IsIncoming),
                CounterpartyIban = line.Iban, ExternalTransactionHash = line.Key
            };
            Score(entity, context);
            db.BankStatementLines.Add(entity);
            created.Add(entity);
        }
        await MarkAlreadyRecordedAsync(propertyId, created, ct);
        import.TotalLineCount = created.Count;
        await db.SaveChangesAsync(ct);

        var threshold = (await db.Properties.AsNoTracking().FirstAsync(p => p.Id == propertyId, ct)).StatementAutoApplyThreshold;
        var auto = threshold > 0
            ? created.Where(l => l.MatchStatus == BankLineMatchStatus.Suggested && l.MatchScore >= threshold
                && (l.MatchedUnitId != null || l.MatchedNoticeId != null || l.Direction == BankLineDirection.OutgoingDebit && l.MatchScore >= 85)).ToList()
            : [];
        var autoApplied = 0;
        if (auto.Count > 0)
        {
            var applied = await ApplyAsync(propertyId, import.Id,
                auto.Select(l => new StatementLineDecision(l.Id, l.MatchedUnitId, l.MatchedExpenseCategory, false, false)).ToList(), actor, ct);
            autoApplied = applied.Payments + applied.Expenses + applied.LinkedToNotices;
        }

        return new StatementImportResultDto(import.Id, created.Count, parsed.Count - created.Count, autoApplied, await GetLinesAsync(propertyId, import.Id, ct),
            skippedBeforeCutoff, cutoff, gap, created.Count(l => l.MatchStatus == BankLineMatchStatus.AlreadyRecorded));
    }

    /// <summary>
    /// A bank line whose money is already in the books — a payment entered by hand or imported from the old program, an expense
    /// entered by hand — is not recorded again: same amount, at most <see cref="RecordedWindowDays"/> days apart, the same unit
    /// when the line names one (a line naming no unit needs a single such payment). Cash and card payments never come through
    /// the bank account this way; entries already tied to a bank line or reversed are not used again.
    /// </summary>
    private async Task MarkAlreadyRecordedAsync(Guid propertyId, List<BankStatementLine> lines, CancellationToken ct)
    {
        var candidates = lines.Where(l => l.MatchStatus is BankLineMatchStatus.Unmatched or BankLineMatchStatus.Suggested && l.MatchedNoticeId == null).ToList();
        if (candidates.Count == 0) return;
        var from = candidates.Min(l => l.TransactionDate).AddDays(-RecordedWindowDays);
        var to = candidates.Max(l => l.TransactionDate).AddDays(RecordedWindowDays);
        var used = (await db.BankStatementLines.AsNoTracking().Where(l => l.PropertyId == propertyId && l.AppliedLedgerEntryId != null)
            .Select(l => l.AppliedLedgerEntryId!.Value).ToListAsync(ct)).ToHashSet();
        used.UnionWith(await db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == propertyId && e.ReversalOfEntryId != null)
            .Select(e => e.ReversalOfEntryId!.Value).ToListAsync(ct));
        var payments = await db.LedgerEntries.AsNoTracking().Where(e => e.PropertyId == propertyId && e.EntryType == LedgerEntryType.PaymentCredit
                && e.EntryDate >= from && e.EntryDate <= to && e.PaymentMethod != PaymentMethod.ManualCash && e.PaymentMethod != PaymentMethod.OnlineCard)
            .Select(e => new { e.Id, e.UnitId, e.AmountMinorUnits, Date = e.EntryDate }).ToListAsync(ct);
        var expenses = await db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId && x.ExpenseDate >= from && x.ExpenseDate <= to)
            .Select(x => new { Id = x.LedgerEntryId ?? x.Id, x.LedgerEntryId, x.AmountMinorUnits, Date = x.ExpenseDate }).ToListAsync(ct);

        static int Apart(DateOnly a, DateOnly b) => Math.Abs(a.DayNumber - b.DayNumber);
        foreach (var line in candidates.OrderBy(l => l.TransactionDate).ThenBy(l => l.LineIndex))
        {
            if (line.Direction == BankLineDirection.IncomingCredit)
            {
                var same = payments.Where(p => !used.Contains(p.Id) && p.AmountMinorUnits == line.AmountMinorUnits && Apart(p.Date, line.TransactionDate) <= RecordedWindowDays
                        && (line.MatchedUnitId == null || p.UnitId == line.MatchedUnitId))
                    .OrderBy(p => Apart(p.Date, line.TransactionDate)).ToList();
                if (same.Count == 0 || (line.MatchedUnitId == null && same.Count > 1)) continue;
                used.Add(same[0].Id);
                line.MatchedUnitId = same[0].UnitId;
                line.AppliedLedgerEntryId = same[0].Id;
            }
            else
            {
                var same = expenses.Where(x => !used.Contains(x.Id) && x.AmountMinorUnits == line.AmountMinorUnits && Apart(x.Date, line.TransactionDate) <= RecordedWindowDays)
                    .OrderBy(x => Apart(x.Date, line.TransactionDate)).FirstOrDefault();
                if (same is null) continue;
                used.Add(same.Id);
                line.AppliedLedgerEntryId = same.LedgerEntryId;
            }
            line.MatchStatus = BankLineMatchStatus.AlreadyRecorded;
        }
    }

    private sealed record MatchContext(
        List<(Guid UnitId, string Reference)> References,
        List<BankMatchRule> Rules,
        List<PaymentNotice> Notices,
        List<(Guid UnitId, string Name)> Residents,
        Dictionary<Guid, long> OpenByUnit,
        List<(Guid UnitId, char Block, int Number)> UnitKeys,
        List<string> ExpenseCategories);

    private async Task<MatchContext> MatchContextAsync(Guid propertyId, CancellationToken ct)
    {
        var references = (await db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId && u.PaymentReference != null)
            .Select(u => new { u.Id, u.PaymentReference }).ToListAsync(ct)).Select(u => (u.Id, u.PaymentReference!)).ToList();
        var rules = await db.BankMatchRules.AsNoTracking().Where(r => r.PropertyId == propertyId).ToListAsync(ct);
        var notices = await db.PaymentNotices.AsNoTracking().Where(n => n.PropertyId == propertyId
            && (n.Status == PaymentNoticeStatus.Pending || (n.Status == PaymentNoticeStatus.Approved && n.StatementLineId == null))).ToListAsync(ct);
        var residents = (await db.UnitOccupancies.AsNoTracking().Where(o => o.PropertyId == propertyId && o.IsActive)
            .Select(o => new { o.UnitId, o.FullName }).ToListAsync(ct)).Select(o => (o.UnitId, Normalize(o.FullName))).ToList();
        var open = await db.Charges.AsNoTracking().Where(c => c.PropertyId == propertyId && (c.Status == ChargeStatus.Open || c.Status == ChargeStatus.PartiallyPaid))
            .GroupBy(c => c.UnitId).Select(g => new { g.Key, Sum = g.Sum(c => c.AmountMinorUnits - c.PaidMinorUnits) }).ToListAsync(ct);
        var unitKeys = (await db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId && u.IsActive)
                .Join(db.Blocks.AsNoTracking(), u => u.BlockId, b => b.Id, (u, b) => new { u.Id, u.UnitNumber, Block = b.Name }).ToListAsync(ct))
            .Select(u => (u.Id, Key: StatementText.Key(u.Block, u.UnitNumber, Normalize))).Where(u => u.Key != null)
            .Select(u => (u.Id, u.Key!.Value.Block, u.Key.Value.Number)).ToList();
        var defined = await db.ExpenseCategories.AsNoTracking().Where(c => c.PropertyId == propertyId).ToListAsync(ct);
        var hidden = defined.Where(c => c.IsHidden).Select(c => c.Name).ToHashSet();
        var categories = (await db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId).Select(x => x.Category).Distinct().ToListAsync(ct))
            .Concat(defined.Select(c => c.Name)).Distinct().Where(c => !hidden.Contains(c)).ToList();
        return new MatchContext(references, rules, notices, residents, open.ToDictionary(o => o.Key, o => o.Sum), unitKeys, categories);
    }

    /// <summary>Plan 2.6c scores: reference 100, transfer notice 95, known IBAN 90, learned rule 85, name + open amount 70, name 50.</summary>
    private static void Score(BankStatementLine line, MatchContext context)
    {
        var text = Normalize($"{line.Description} {line.CounterpartyName}");
        if (line.Direction == BankLineDirection.OutgoingDebit)
        {
            // A rule on the bill's subscriber number wins over one on the biller's name.
            var rule = context.Rules.Where(r => r.Direction == BankLineDirection.OutgoingDebit && text.Contains(Normalize(r.MatchPattern)))
                .OrderByDescending(r => r.MatchPattern.All(char.IsDigit)).ThenByDescending(r => r.MatchPattern.Length).FirstOrDefault();
            line.MatchedExpenseCategory = rule?.TargetExpenseCategory
                ?? StatementText.SiteCategory(BankStatementCsvParser.SuggestExpenseCategory(line.Description, line.CounterpartyName), context.ExpenseCategories, Normalize);
            line.MatchScore = rule is not null ? 85 : 50;
            line.MatchStatus = BankLineMatchStatus.Suggested;
            return;
        }

        void Set(Guid? unit, int score, Guid? notice = null)
        {
            if (score <= line.MatchScore) return;
            line.MatchedUnitId = unit;
            line.MatchScore = score;
            line.MatchedNoticeId = notice;
            line.MatchStatus = BankLineMatchStatus.Suggested;
        }

        var compact = text.Replace(" ", "").Replace("-", "");
        foreach (var (unitId, reference) in context.References)
            if (compact.Contains(reference.Replace("-", ""), StringComparison.Ordinal)) Set(unitId, 100);

        foreach (var notice in context.Notices.Where(n => n.AmountMinorUnits == line.AmountMinorUnits
                     && Math.Abs(n.TransferDate.DayNumber - line.TransactionDate.DayNumber) <= 2))
        {
            var sameName = NameMatches(text, Normalize(notice.SenderName));
            Set(notice.UnitId, sameName ? 95 : 80, notice.Id);
        }

        var iban = line.CounterpartyIban;
        if (!string.IsNullOrEmpty(iban))
        {
            var ibanRule = context.Rules.FirstOrDefault(r => r.Direction == BankLineDirection.IncomingCredit && r.MatchPattern == iban && r.TargetUnitId != null);
            if (ibanRule is not null) Set(ibanRule.TargetUnitId, 90);
        }

        var learned = context.Rules.FirstOrDefault(r => r.Direction == BankLineDirection.IncomingCredit && r.TargetUnitId != null
            && r.MatchPattern.Length >= 4 && text.Contains(Normalize(r.MatchPattern)));
        if (learned is not null) Set(learned.TargetUnitId, 85);

        foreach (var (unitId, name) in context.Residents)
        {
            if (!NameMatches(text, name)) continue;
            Set(unitId, context.OpenByUnit.GetValueOrDefault(unitId) == line.AmountMinorUnits ? 70 : 50);
        }

        // The unit the resident wrote ("G-14", "H blok daire 12"): with the same resident's name 90, with the unit's whole open
        // debt 85, alone 75; when the name points at another unit the manager decides.
        if (StatementText.Unit(text, context.UnitKeys) is { } written)
        {
            var named = context.Residents.Where(r => NameMatches(text, r.Name)).Select(r => r.UnitId).Distinct().ToList();
            Set(written, named.Count == 1 && named[0] == written ? 90
                : named.Count > 0 ? 60
                : context.OpenByUnit.GetValueOrDefault(written) == line.AmountMinorUnits ? 85 : 75);
        }

        if (line.MatchScore == 0) line.MatchStatus = BankLineMatchStatus.Unmatched;
    }

    private static bool NameMatches(string text, string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length >= 2).ToArray();
        return parts.Length >= 2 && parts.All(p => text.Contains(p, StringComparison.Ordinal));
    }

    public static string Normalize(string? value) => (value ?? "").ToUpperInvariant()
        .Replace('İ', 'I').Replace('Ş', 'S').Replace('Ğ', 'G').Replace('Ü', 'U').Replace('Ö', 'O').Replace('Ç', 'C').Replace('ı', 'I');

    public async Task<IReadOnlyList<StatementLineDto>> GetLinesAsync(Guid propertyId, Guid importId, CancellationToken ct)
    {
        var labels = await db.Units.AsNoTracking().Where(u => u.PropertyId == propertyId).Include(u => u.Block)
            .ToDictionaryAsync(u => u.Id, u => $"{u.Block!.Name} {u.UnitNumber}", ct);
        return (await db.BankStatementLines.AsNoTracking().Where(l => l.ImportId == importId && l.PropertyId == propertyId)
                .OrderBy(l => l.LineIndex).ToListAsync(ct))
            .Select(l => new StatementLineDto(l.Id, l.LineIndex, l.TransactionDate, l.Direction, l.AmountMinorUnits, l.Description, l.CounterpartyName,
                l.CounterpartyIban, l.MatchStatus, l.MatchScore, l.MatchedUnitId, l.MatchedUnitId is { } u ? labels.GetValueOrDefault(u) : null,
                l.MatchedNoticeId, l.MatchedExpenseCategory, l.AppliedLedgerEntryId)).ToList();
    }

    /// <summary>
    /// Applies statement lines: incoming money becomes a payment allocated to the unit's charges (or closes the matching
    /// transfer notice); outgoing money an expense. A notice already approved by hand is only linked — never paid twice.
    /// </summary>
    public async Task<StatementApplyResultDto> ApplyAsync(Guid propertyId, Guid importId, IReadOnlyList<StatementLineDecision> decisions, Guid actor, CancellationToken ct)
    {
        var import = await db.BankStatementImports.FirstOrDefaultAsync(i => i.Id == importId && i.PropertyId == propertyId, ct)
            ?? throw new FinanceRuleException("Statement.NotFound", "Ekstre bulunamadı.");
        var ids = decisions.Select(d => d.LineId).ToList();
        var lines = await db.BankStatementLines.Where(l => l.ImportId == importId && ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var targetUnits = decisions.Where(d => d.TargetUnitId.HasValue).Select(d => d.TargetUnitId!.Value).Distinct().ToList();
        if (await db.Units.CountAsync(u => targetUnits.Contains(u.Id) && u.PropertyId == propertyId, ct) != targetUnits.Count)
            throw new FinanceRuleException("Statement.Unit", "Seçilen daire bu siteye ait değil.");

        int payments = 0, expenses = 0, linked = 0, ignored = 0, rules = 0;
        foreach (var decision in decisions)
        {
            if (!lines.TryGetValue(decision.LineId, out var line) || line.MatchStatus is BankLineMatchStatus.Applied or BankLineMatchStatus.Ignored) continue;
            if (line.MatchStatus == BankLineMatchStatus.AlreadyRecorded && !decision.Force && !decision.Ignore) continue;
            if (decision.Ignore) { line.MatchStatus = BankLineMatchStatus.Ignored; ignored++; continue; }

            if (line.Direction == BankLineDirection.IncomingCredit)
            {
                var notice = line.MatchedNoticeId is { } noticeId && (decision.TargetUnitId is null || decision.TargetUnitId == line.MatchedUnitId)
                    ? await db.PaymentNotices.FirstOrDefaultAsync(n => n.Id == noticeId, ct) : null;
                if (notice is { Status: PaymentNoticeStatus.Approved, StatementLineId: null })
                {
                    notice.StatementLineId = line.Id;
                    line.AppliedLedgerEntryId = notice.PaymentLedgerEntryId;
                    line.MatchStatus = BankLineMatchStatus.Applied;
                    linked++;
                }
                else if (notice is { Status: PaymentNoticeStatus.Pending })
                {
                    var approved = await ApproveNoticeAsync(propertyId, notice.Id, actor, ct, line.Id);
                    line.AppliedLedgerEntryId = approved.PaymentLedgerEntryId;
                    line.MatchStatus = BankLineMatchStatus.Applied;
                    linked++;
                }
                else
                {
                    var unitId = decision.TargetUnitId ?? line.MatchedUnitId;
                    if (unitId is null) continue;
                    var result = await charges.RecordPaymentAsync(propertyId, new RecordPaymentRequest(unitId.Value, import.FinancialAccountId,
                        PaymentMethod.BankStatementAuto, line.AmountMinorUnits, line.TransactionDate, $"Ekstre: {line.Description}"), actor, ct);
                    line.MatchedUnitId = unitId;
                    line.AppliedLedgerEntryId = result.LedgerEntryId;
                    line.MatchStatus = BankLineMatchStatus.Applied;
                    payments++;
                }

                // The payer's IBAN is learned for this unit; a name rule only when the manager asks.
                if (line.MatchedUnitId is { } learnedUnit)
                {
                    if (!string.IsNullOrEmpty(line.CounterpartyIban) && !await db.BankMatchRules.AnyAsync(r => r.PropertyId == propertyId && r.MatchPattern == line.CounterpartyIban, ct))
                    { AddRule(propertyId, BankLineDirection.IncomingCredit, line.CounterpartyIban, learnedUnit, null); rules++; }
                    if (decision.SaveAsRule && !string.IsNullOrWhiteSpace(line.CounterpartyName))
                    { AddRule(propertyId, BankLineDirection.IncomingCredit, line.CounterpartyName!, learnedUnit, null); rules++; }
                }
            }
            else
            {
                var category = string.IsNullOrWhiteSpace(decision.ExpenseCategory) ? line.MatchedExpenseCategory ?? "Diğer" : decision.ExpenseCategory.Trim();
                await charges.EnsurePeriodOpenAsync(propertyId, line.TransactionDate, ct);
                var entry = new LedgerEntry
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, FinancialAccountId = import.FinancialAccountId, EntryType = LedgerEntryType.ExpenseDebit,
                    AmountMinorUnits = line.AmountMinorUnits, Currency = "TRY", EntryDate = line.TransactionDate,
                    Description = Trim($"Ekstre gider ({category}): {line.Description}"), CreatedByUserId = actor, CreatedAtUtc = Now
                };
                db.LedgerEntries.Add(entry);
                db.ExpenseRecords.Add(new ExpenseRecord
                {
                    Id = Guid.NewGuid(), PropertyId = propertyId, FinancialAccountId = import.FinancialAccountId, LedgerEntryId = entry.Id, Category = category,
                    // 16.12.2026: the biller or payee is the title ("Sürmeli Gaz Tahsilatı"); the bank's long text stays on the ledger entry.
                    Title = Trim(string.IsNullOrWhiteSpace(line.CounterpartyName) ? line.Description : line.CounterpartyName!, 180), VendorName = line.CounterpartyName,
                    AmountMinorUnits = line.AmountMinorUnits, ExpenseDate = line.TransactionDate, HasDocument = false,
                    NoDocumentReason = "Banka ekstresinden aktarıldı (fatura sonradan eklenebilir).", CreatedByUserId = actor, CreatedAtUtc = Now
                });
                line.MatchedExpenseCategory = category;
                line.AppliedLedgerEntryId = entry.Id;
                line.MatchStatus = BankLineMatchStatus.Applied;
                expenses++;
                if (decision.SaveAsRule && (StatementText.SubscriberKey(line.Description) ?? line.CounterpartyName) is { Length: > 0 } pattern)
                { await RememberExpenseAsync(propertyId, pattern, category, ct); rules++; }
            }
            await db.SaveChangesAsync(ct);
        }

        Audit(propertyId, actor, "BankStatementApplied", nameof(BankStatementImport), import.Id.ToString(), new { payments, expenses, linked, ignored });
        await db.SaveChangesAsync(ct);
        import.AppliedLineCount = await db.BankStatementLines.CountAsync(l => l.ImportId == importId && l.MatchStatus == BankLineMatchStatus.Applied, ct);
        await db.SaveChangesAsync(ct);
        return new StatementApplyResultDto(payments, expenses, linked, ignored, rules);
    }

    // ---------------- Statement history (16.12.2026) ----------------

    public async Task<IReadOnlyList<StatementImportSummaryDto>> GetImportsAsync(Guid propertyId, CancellationToken ct, int skip = 0, int take = 100)
    {
        var imports = await db.BankStatementImports.AsNoTracking().Where(i => i.PropertyId == propertyId)
            .OrderByDescending(i => i.UploadedAtUtc).Skip(skip).Take(take).ToListAsync(ct);
        var ids = imports.Select(i => i.Id).ToList();
        var stats = await db.BankStatementLines.AsNoTracking().Where(l => ids.Contains(l.ImportId))
            .GroupBy(l => l.ImportId)
            .Select(g => new
            {
                g.Key, Lines = g.Count(), First = g.Min(l => l.TransactionDate), Last = g.Max(l => l.TransactionDate),
                Applied = g.Count(l => l.MatchStatus == BankLineMatchStatus.Applied),
                Recorded = g.Count(l => l.MatchStatus == BankLineMatchStatus.AlreadyRecorded),
                Ignored = g.Count(l => l.MatchStatus == BankLineMatchStatus.Ignored)
            }).ToDictionaryAsync(x => x.Key, ct);
        return imports.Select(i =>
        {
            var s = stats.GetValueOrDefault(i.Id);
            return s is null
                ? new StatementImportSummaryDto(i.Id, i.FinancialAccountId, i.SourceFileName, i.UploadedAtUtc, null, null, 0, 0, 0, 0, 0)
                : new StatementImportSummaryDto(i.Id, i.FinancialAccountId, i.SourceFileName, i.UploadedAtUtc, s.First, s.Last, s.Lines, s.Applied, s.Recorded,
                    s.Ignored, s.Lines - s.Applied - s.Recorded - s.Ignored);
        }).ToList();
    }

    /// <summary>
    /// Opening an earlier statement: its waiting lines are checked again against what was entered by hand since, so money
    /// recorded meanwhile shows as already recorded instead of waiting to be recorded twice.
    /// </summary>
    public async Task<IReadOnlyList<StatementLineDto>> RecheckImportAsync(Guid propertyId, Guid importId, CancellationToken ct)
    {
        if (!await db.BankStatementImports.AnyAsync(i => i.Id == importId && i.PropertyId == propertyId, ct))
            throw new FinanceRuleException("Statement.NotFound", "Ekstre bulunamadı.");
        var waiting = await db.BankStatementLines.Where(l => l.ImportId == importId && l.PropertyId == propertyId
            && (l.MatchStatus == BankLineMatchStatus.Unmatched || l.MatchStatus == BankLineMatchStatus.Suggested)).ToListAsync(ct);
        if (waiting.Count > 0)
        {
            await MarkAlreadyRecordedAsync(propertyId, waiting, ct);
            await db.SaveChangesAsync(ct);
        }
        return await GetLinesAsync(propertyId, importId, ct);
    }

    // ---------------- Expense categories (16.12.2026) ----------------

    public async Task<IReadOnlyList<ExpenseCategoryDto>> GetExpenseCategoriesAsync(Guid propertyId, CancellationToken ct)
    {
        var used = await db.ExpenseRecords.AsNoTracking().Where(x => x.PropertyId == propertyId)
            .GroupBy(x => x.Category).Select(g => new { g.Key, Count = g.Count(), Sum = g.Sum(x => x.AmountMinorUnits) }).ToListAsync(ct);
        var defined = await db.ExpenseCategories.AsNoTracking().Where(c => c.PropertyId == propertyId).ToListAsync(ct);
        var names = used.Select(u => u.Key).Concat(defined.Select(d => d.Name)).Distinct();
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
        return names.Select(n =>
            {
                var u = used.FirstOrDefault(x => x.Key == n);
                var d = defined.FirstOrDefault(x => x.Name == n);
                return new ExpenseCategoryDto(n, u?.Count ?? 0, u?.Sum ?? 0, d?.IsHidden ?? false, d is not null);
            })
            .OrderBy(c => c.Name, Comparer<string>.Create((a, b) => tr.Compare(a, b, System.Globalization.CompareOptions.IgnoreCase))).ToList();
    }

    private static string CategoryName(string? name)
    {
        var value = (name ?? "").Trim();
        return value.Length is 0 or > 80 ? throw new FinanceRuleException("ExpenseCategory.Name", "Gider türü adı 1-80 karakter olmalıdır.") : value;
    }

    public async Task<ExpenseCategoryDto> AddExpenseCategoryAsync(Guid propertyId, string? name, Guid actor, CancellationToken ct)
    {
        var value = CategoryName(name);
        var row = await db.ExpenseCategories.FirstOrDefaultAsync(c => c.PropertyId == propertyId && c.Name == value, ct);
        if (row is { IsHidden: false } || (row is null && await db.ExpenseRecords.AnyAsync(x => x.PropertyId == propertyId && x.Category == value, ct)))
            throw new FinanceRuleException("ExpenseCategory.Exists", $"\"{value}\" türü zaten var.");
        if (row is null) db.ExpenseCategories.Add(new ExpenseCategory { Id = Guid.NewGuid(), PropertyId = propertyId, Name = value, CreatedAtUtc = Now });
        else row.IsHidden = false;
        Audit(propertyId, actor, "ExpenseCategoryAdded", nameof(ExpenseCategory), value, null);
        await db.SaveChangesAsync(ct);
        return (await GetExpenseCategoriesAsync(propertyId, ct)).First(c => c.Name == value);
    }

    /// <summary>
    /// Renames a category, or merges it into another when the new name is already used: its expenses, the statement rules and
    /// the bank lines that point at it move along. <paramref name="isHidden"/> hides it from the pickers (expenses keep it).
    /// </summary>
    public async Task<bool> UpdateExpenseCategoryAsync(Guid propertyId, string? name, string? newName, bool? isHidden, Guid actor, CancellationToken ct)
    {
        var from = CategoryName(name);
        var row = await db.ExpenseCategories.FirstOrDefaultAsync(c => c.PropertyId == propertyId && c.Name == from, ct);
        var expenses = await db.ExpenseRecords.Where(x => x.PropertyId == propertyId && x.Category == from).ToListAsync(ct);
        if (row is null && expenses.Count == 0) return false;

        var to = string.IsNullOrWhiteSpace(newName) ? from : CategoryName(newName);
        if (to != from)
        {
            var target = await db.ExpenseCategories.FirstOrDefaultAsync(c => c.PropertyId == propertyId && c.Name == to, ct);
            var merged = target is not null || await db.ExpenseRecords.AnyAsync(x => x.PropertyId == propertyId && x.Category == to, ct);
            foreach (var expense in expenses) expense.Category = to;
            foreach (var rule in await db.BankMatchRules.Where(r => r.PropertyId == propertyId && r.TargetExpenseCategory == from).ToListAsync(ct))
                rule.TargetExpenseCategory = to;
            foreach (var line in await db.BankStatementLines.Where(l => l.PropertyId == propertyId && l.MatchedExpenseCategory == from).ToListAsync(ct))
                line.MatchedExpenseCategory = to;
            if (row is not null)
            {
                if (target is null) row.Name = to; else db.ExpenseCategories.Remove(row);
            }
            row = target ?? row;
            Audit(propertyId, actor, merged ? "ExpenseCategoryMerged" : "ExpenseCategoryRenamed", nameof(ExpenseCategory), from, new { from, to, expenses = expenses.Count });
        }
        if (isHidden is { } hide)
        {
            if (row is null) { row = new ExpenseCategory { Id = Guid.NewGuid(), PropertyId = propertyId, Name = to, CreatedAtUtc = Now }; db.ExpenseCategories.Add(row); }
            row.IsHidden = hide;
            Audit(propertyId, actor, hide ? "ExpenseCategoryHidden" : "ExpenseCategoryShown", nameof(ExpenseCategory), to, null);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Deletes a category no expense uses (with the statement rules that pointed at it); a category in use is merged instead.</summary>
    public async Task<bool> DeleteExpenseCategoryAsync(Guid propertyId, string? name, Guid actor, CancellationToken ct)
    {
        var value = CategoryName(name);
        var count = await db.ExpenseRecords.CountAsync(x => x.PropertyId == propertyId && x.Category == value, ct);
        if (count > 0)
            throw new FinanceRuleException("ExpenseCategory.InUse", $"\"{value}\" türünde {count} gider var. Silmek yerine başka bir türle birleştirin ya da gizleyin.");
        var row = await db.ExpenseCategories.FirstOrDefaultAsync(c => c.PropertyId == propertyId && c.Name == value, ct);
        if (row is null) return false;
        db.ExpenseCategories.Remove(row);
        db.BankMatchRules.RemoveRange(await db.BankMatchRules.Where(r => r.PropertyId == propertyId && r.TargetExpenseCategory == value).ToListAsync(ct));
        Audit(propertyId, actor, "ExpenseCategoryDeleted", nameof(ExpenseCategory), value, null);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>One outgoing rule per pattern: a new category replaces the old one.</summary>
    private async Task RememberExpenseAsync(Guid propertyId, string pattern, string category, CancellationToken ct)
    {
        var existing = await db.BankMatchRules.Where(r => r.PropertyId == propertyId && r.Direction == BankLineDirection.OutgoingDebit && r.MatchPattern == pattern).ToListAsync(ct);
        if (existing.Count > 0) { foreach (var rule in existing) rule.TargetExpenseCategory = category; return; }
        AddRule(propertyId, BankLineDirection.OutgoingDebit, pattern, null, category);
    }

    /// <summary>
    /// 16.12.2026: the manager corrects an expense's category. When the expense came from a bank statement, what was remembered
    /// for that bill follows: a rule on the bill's subscriber number gets the new category, and a rule on the biller's name that
    /// said otherwise is dropped (one biller, e.g. the electricity company, can bill several blocks).
    /// </summary>
    public async Task<bool> ChangeExpenseCategoryAsync(Guid propertyId, Guid expenseId, string category, Guid actor, CancellationToken ct)
    {
        category = category.Trim();
        if (category.Length is 0 or > 80) throw new FinanceRuleException("Expense.Category", "Kategori 1-80 karakter olmalıdır.");
        var expense = await db.ExpenseRecords.FirstOrDefaultAsync(x => x.Id == expenseId && x.PropertyId == propertyId, ct);
        if (expense is null) return false;
        var before = expense.Category;
        expense.Category = category;

        if (expense.LedgerEntryId is { } entryId
            && await db.BankStatementLines.FirstOrDefaultAsync(l => l.PropertyId == propertyId && l.AppliedLedgerEntryId == entryId
                && l.Direction == BankLineDirection.OutgoingDebit, ct) is { } line)
        {
            line.MatchedExpenseCategory = category;
            var key = StatementText.SubscriberKey(line.Description);
            if (key is not null)
            {
                await RememberExpenseAsync(propertyId, key, category, ct);
                if (!string.IsNullOrWhiteSpace(line.CounterpartyName))
                    db.BankMatchRules.RemoveRange(await db.BankMatchRules.Where(r => r.PropertyId == propertyId && r.Direction == BankLineDirection.OutgoingDebit
                        && r.MatchPattern == line.CounterpartyName && r.TargetExpenseCategory != category).ToListAsync(ct));
            }
            else if (!string.IsNullOrWhiteSpace(line.CounterpartyName)
                     && await db.BankMatchRules.AnyAsync(r => r.PropertyId == propertyId && r.Direction == BankLineDirection.OutgoingDebit && r.MatchPattern == line.CounterpartyName, ct))
                await RememberExpenseAsync(propertyId, line.CounterpartyName!, category, ct);
        }
        Audit(propertyId, actor, "ExpenseCategoryChanged", nameof(ExpenseRecord), expense.Id.ToString(), new { before, after = category });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private void AddRule(Guid propertyId, BankLineDirection direction, string pattern, Guid? unitId, string? category) =>
        db.BankMatchRules.Add(new BankMatchRule
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, Direction = direction, MatchPattern = pattern.Trim(), TargetUnitId = unitId,
            TargetExpenseCategory = category, CreatedAtUtc = Now
        });

    private static string Trim(string value) => value.Length <= 320 ? value : value[..320];
    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];

    private void Audit(Guid propertyId, Guid actor, string action, string entity, string? entityId, object? details) =>
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(), PropertyId = propertyId, ActorUserId = actor, Action = action, EntityType = entity, EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details), CreatedAtUtc = Now
        });
}
