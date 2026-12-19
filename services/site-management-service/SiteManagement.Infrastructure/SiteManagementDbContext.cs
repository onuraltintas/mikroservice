using MassTransit;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public sealed class SiteManagementDbContext(DbContextOptions<SiteManagementDbContext> options) : DbContext(options)
{
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Block> Blocks => Set<Block>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<UnitOccupancy> UnitOccupancies => Set<UnitOccupancy>();
    public DbSet<PropertyMembership> PropertyMemberships => Set<PropertyMembership>();
    public DbSet<FinancialAccount> FinancialAccounts => Set<FinancialAccount>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<ExpenseRecord> ExpenseRecords => Set<ExpenseRecord>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Payable> Payables => Set<Payable>();
    public DbSet<PayablePayment> PayablePayments => Set<PayablePayment>();
    public DbSet<RecurringPayable> RecurringPayables => Set<RecurringPayable>();
    public DbSet<PayableFile> PayableFiles => Set<PayableFile>();
    public DbSet<PayableVendor> PayableVendors => Set<PayableVendor>();
    public DbSet<BankStatementImport> BankStatementImports => Set<BankStatementImport>();
    public DbSet<BankStatementLine> BankStatementLines => Set<BankStatementLine>();
    public DbSet<BankMatchRule> BankMatchRules => Set<BankMatchRule>();
    public DbSet<PaymentIntent> PaymentIntents => Set<PaymentIntent>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<CmsPageContent> CmsPageContents => Set<CmsPageContent>();
    public DbSet<ContactInquiry> ContactInquiries => Set<ContactInquiry>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<GeneralMeeting> GeneralMeetings => Set<GeneralMeeting>();
    public DbSet<MeetingAgendaItem> MeetingAgendaItems => Set<MeetingAgendaItem>();
    public DbSet<MeetingAttendee> MeetingAttendees => Set<MeetingAttendee>();
    public DbSet<MeetingVote> MeetingVotes => Set<MeetingVote>();
    public DbSet<MeetingDelivery> MeetingDeliveries => Set<MeetingDelivery>();
    public DbSet<MeetingRecipient> MeetingRecipients => Set<MeetingRecipient>();
    public DbSet<MaintenanceTicket> MaintenanceTickets => Set<MaintenanceTicket>();
    public DbSet<PaymentWebhookLog> PaymentWebhookLogs => Set<PaymentWebhookLog>();
    public DbSet<ReminderDispatchLog> ReminderDispatchLogs => Set<ReminderDispatchLog>();
    public DbSet<UtilityMeterReading> UtilityMeterReadings => Set<UtilityMeterReading>();
    public DbSet<VisitorPass> VisitorPasses => Set<VisitorPass>();
    public DbSet<ParcelRecord> ParcelRecords => Set<ParcelRecord>();
    public DbSet<AmenityFacility> AmenityFacilities => Set<AmenityFacility>();
    public DbSet<AmenityReservation> AmenityReservations => Set<AmenityReservation>();
    public DbSet<MaintenanceSchedule> MaintenanceSchedules => Set<MaintenanceSchedule>();
    public DbSet<SiteUserProfile> UserProfiles => Set<SiteUserProfile>();
    public DbSet<PropertyInvitation> PropertyInvitations => Set<PropertyInvitation>();
    public DbSet<PropertyJoinRequest> PropertyJoinRequests => Set<PropertyJoinRequest>();
    public DbSet<ExpenseAttachment> ExpenseAttachments => Set<ExpenseAttachment>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketPhoto> TicketPhotos => Set<TicketPhoto>();
    public DbSet<PaymentReceiptFile> PaymentReceiptFiles => Set<PaymentReceiptFile>();
    public DbSet<ChargeType> ChargeTypes => Set<ChargeType>();
    public DbSet<UnitChargeCoefficient> UnitChargeCoefficients => Set<UnitChargeCoefficient>();
    public DbSet<UnitExemption> UnitExemptions => Set<UnitExemption>();
    public DbSet<ChargeBatch> ChargeBatches => Set<ChargeBatch>();
    public DbSet<Charge> Charges => Set<Charge>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<RecurringChargePlan> RecurringChargePlans => Set<RecurringChargePlan>();
    public DbSet<PeriodLock> PeriodLocks => Set<PeriodLock>();
    public DbSet<PaymentNotice> PaymentNotices => Set<PaymentNotice>();
    public DbSet<PropertyCardSettings> PropertyCardSettings => Set<PropertyCardSettings>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<SmsDispatch> SmsDispatches => Set<SmsDispatch>();
    public DbSet<MessageLog> MessageLogs => Set<MessageLog>();
    public DbSet<PaymentLink> PaymentLinks => Set<PaymentLink>();
    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();
    public DbSet<NotificationOutboxItem> NotificationOutbox => Set<NotificationOutboxItem>();
    public DbSet<BudgetLine> BudgetLines => Set<BudgetLine>();
    public DbSet<CompanyProfile> CompanyProfiles => Set<CompanyProfile>();
    public DbSet<ContactInquiryReply> ContactInquiryReplies => Set<ContactInquiryReply>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();

        modelBuilder.Entity<Property>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.City).HasMaxLength(80);
            entity.Property(x => x.District).HasMaxLength(80);
            entity.Property(x => x.Address).HasMaxLength(400);
            entity.Property(x => x.TaxNumber).HasMaxLength(32);
            entity.Property(x => x.PlanName).HasMaxLength(80);
            entity.Property(x => x.JoinCode).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => x.JoinCode).IsUnique();
            entity.Property(x => x.MonthlyLateFeePercent).HasPrecision(5, 2);
            entity.Property(x => x.AllocationOrder).HasDefaultValue(AllocationOrder.LateFeeFirst);
            entity.Property(x => x.MidMonthMoveRule).HasDefaultValue(MidMonthMoveRule.PeriodStart);
        });

        modelBuilder.Entity<Block>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Name }).IsUnique();
            entity.HasOne(x => x.Property)
                .WithMany(p => p.Blocks)
                .HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Unit>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UnitNumber).HasMaxLength(32).IsRequired();
            entity.Property(x => x.AreaSquareMeters).HasPrecision(10, 2);
            entity.Property(x => x.LandShareRatio).HasPrecision(10, 6);
            entity.HasIndex(x => new { x.BlockId, x.UnitNumber }).IsUnique();
            entity.HasIndex(x => x.PropertyId);
            entity.HasOne(x => x.Block)
                .WithMany(b => b.Units)
                .HasForeignKey(x => x.BlockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UnitOccupancy>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.Email).HasMaxLength(160);
            entity.HasIndex(x => new { x.PropertyId, x.UnitId, x.IsActive });
            entity.HasIndex(x => x.IdentityUserId);
            entity.HasOne(x => x.Unit)
                .WithMany(u => u.Occupancies)
                .HasForeignKey(x => x.UnitId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PropertyMembership>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.PropertyId, x.IdentityUserId, x.Role }).IsUnique();
            entity.HasOne(x => x.Property)
                .WithMany(p => p.Memberships)
                .HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FinancialAccount>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.BankName).HasMaxLength(120);
            entity.Property(x => x.Iban).HasMaxLength(40);
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.HasIndex(x => x.PropertyId);
            entity.HasOne(x => x.Property)
                .WithMany(p => p.Accounts)
                .HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LedgerEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(320).IsRequired();
            entity.Property(x => x.ReceiptNumber).HasMaxLength(16);
            entity.HasIndex(x => x.ReversalOfEntryId);
            entity.HasIndex(x => new { x.PropertyId, x.EntryDate });
            entity.HasIndex(x => new { x.PropertyId, x.UnitId });
        });

        modelBuilder.Entity<ExpenseRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.VendorName).HasMaxLength(160);
            entity.Property(x => x.NoDocumentReason).HasMaxLength(240);
            entity.HasIndex(x => new { x.PropertyId, x.ExpenseDate });
            entity.HasIndex(x => new { x.PropertyId, x.HasDocument });
            entity.HasIndex(x => new { x.PropertyId, x.SharedWithResidents });
        });

        modelBuilder.Entity<BankStatementImport>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceFileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.UploadedAtUtc });
        });

        modelBuilder.Entity<BankStatementLine>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Description).HasMaxLength(400).IsRequired();
            entity.Property(x => x.CounterpartyName).HasMaxLength(180);
            entity.Property(x => x.CounterpartyIban).HasMaxLength(40);
            entity.Property(x => x.ExternalTransactionHash).HasMaxLength(128).IsRequired();
            entity.Property(x => x.MatchedExpenseCategory).HasMaxLength(80);
            entity.HasIndex(x => new { x.PropertyId, x.ExternalTransactionHash }).IsUnique();
        });

        modelBuilder.Entity<Payable>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PayeeName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.InvoiceNumber).HasMaxLength(60);
            entity.Property(x => x.Note).HasMaxLength(400);
            entity.Property(x => x.CancelReason).HasMaxLength(240);
            entity.Property(x => x.Period).HasMaxLength(7);
            entity.HasIndex(x => new { x.PropertyId, x.DueDate });
            entity.HasIndex(x => new { x.RecurringPayableId, x.Period }).IsUnique().HasFilter("\"RecurringPayableId\" IS NOT NULL");
        });

        modelBuilder.Entity<PayablePayment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.PayableId);
            entity.HasIndex(x => new { x.PropertyId, x.ExpenseRecordId });
        });

        modelBuilder.Entity<PayableFile>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OriginalFileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.StorageRelativePath).HasMaxLength(400).IsRequired();
            entity.Property(x => x.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.Property(x => x.TaxNumber).HasMaxLength(11);
            entity.Property(x => x.SubscriberNo).HasMaxLength(40);
            entity.Property(x => x.InvoiceNumber).HasMaxLength(40);
            entity.HasIndex(x => new { x.PropertyId, x.PayableId });
        });

        modelBuilder.Entity<PayableVendor>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Key).HasMaxLength(60).IsRequired();
            entity.Property(x => x.PayeeName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Key }).IsUnique();
        });

        modelBuilder.Entity<RecurringPayable>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PayeeName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.StartPeriod).HasMaxLength(7).IsRequired();
            entity.Property(x => x.LastPeriod).HasMaxLength(7);
            entity.HasIndex(x => x.PropertyId);
        });

        modelBuilder.Entity<ExpenseCategory>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Name }).IsUnique();
        });

        modelBuilder.Entity<BankMatchRule>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.MatchPattern).HasMaxLength(200).IsRequired();
            entity.Property(x => x.TargetExpenseCategory).HasMaxLength(80);
            entity.HasIndex(x => new { x.PropertyId, x.Direction });
        });

        modelBuilder.Entity<PaymentIntent>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ExternalReference).HasMaxLength(160);
            entity.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Status });
        });

        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Action).HasMaxLength(100).IsRequired();
            entity.Property(x => x.EntityType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.EntityId).HasMaxLength(80);
            entity.HasIndex(x => new { x.PropertyId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<CmsPageContent>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SectionKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Subtitle).HasMaxLength(400);
            entity.HasIndex(x => x.SectionKey).IsUnique();
        });

        modelBuilder.Entity<ContactInquiry>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(140).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(160).IsRequired();
            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.PropertyName).HasMaxLength(160);
            entity.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => x.CreatedAtUtc);
            entity.HasMany(x => x.Replies).WithOne().HasForeignKey(x => x.InquiryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ContactInquiryReply>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Subject).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Body).HasMaxLength(5000).IsRequired();
            entity.Property(x => x.RecipientEmail).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.InquiryId, x.SentAtUtc });
        });

        modelBuilder.Entity<Announcement>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.Content).HasMaxLength(4000).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.CreatedAtUtc });
        });

        modelBuilder.Entity<Announcement>().HasIndex(x => x.GeneralMeetingId);

        modelBuilder.Entity<GeneralMeeting>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.FirstPlace).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SecondPlace).HasMaxLength(200);
            entity.Property(x => x.CallText).HasMaxLength(4000);
            entity.Property(x => x.ChairName).HasMaxLength(300);
            entity.Property(x => x.SecretaryNames).HasMaxLength(300);
            entity.HasIndex(x => new { x.PropertyId, x.FirstAt });
        });

        modelBuilder.Entity<MeetingAgendaItem>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(300).IsRequired();
            entity.Property(x => x.DecisionText).HasMaxLength(4000);
            entity.HasIndex(x => new { x.MeetingId, x.Order });
            entity.HasOne<GeneralMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeetingAttendee>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OccupancyIdsJson).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.PersonKeysJson).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.Block).HasMaxLength(120).IsRequired();
            entity.Property(x => x.UnitNumber).HasMaxLength(60).IsRequired();
            entity.Property(x => x.OwnerNames).HasMaxLength(300).IsRequired();
            entity.Property(x => x.LandShare).HasPrecision(18, 6);
            entity.Property(x => x.ProxyName).HasMaxLength(300);
            entity.HasIndex(x => new { x.MeetingId, x.UnitId }).IsUnique();
            entity.HasOne<GeneralMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeetingVote>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.AgendaItemId, x.AttendeeId }).IsUnique();
            entity.HasOne<GeneralMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeetingDelivery>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Channel).HasMaxLength(20).IsRequired();
            entity.Property(x => x.ReceivedBy).HasMaxLength(300);
            entity.HasIndex(x => new { x.MeetingId, x.UnitId }).IsUnique();
            entity.HasOne<GeneralMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MeetingRecipient>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Channels).HasMaxLength(40).IsRequired();
            entity.Property(x => x.SkipReason).HasMaxLength(40);
            entity.Property(x => x.TokenHash).HasMaxLength(64);
            entity.HasIndex(x => x.TokenHash).IsUnique().HasFilter("\"TokenHash\" IS NOT NULL");
            entity.HasIndex(x => new { x.MeetingId, x.OccupancyId });
            entity.HasOne<GeneralMeeting>().WithMany().HasForeignKey(x => x.MeetingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MaintenanceTicket>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(180).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.ManagerNote).HasMaxLength(1000);
            entity.HasIndex(x => new { x.PropertyId, x.Status });
        });

        modelBuilder.Entity<PaymentWebhookLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProviderKey).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ExternalEventId).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => new { x.ProviderKey, x.ExternalEventId }).IsUnique();
        });

        modelBuilder.Entity<MessageLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Channel).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Recipient).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.UnitId, x.CreatedAtUtc });
            entity.HasIndex(x => new { x.PropertyId, x.OccupancyId });
            entity.HasIndex(x => new { x.PropertyId, x.UserId });
        });

        modelBuilder.Entity<PaymentLink>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.TokenHash).IsUnique();
            entity.HasIndex(x => new { x.PropertyId, x.OccupancyId });
        });

        modelBuilder.Entity<ReminderDispatchLog>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ReminderKind).HasMaxLength(40).IsRequired();
            entity.HasIndex(x => new { x.LedgerEntryId, x.ReminderKind }).IsUnique();
        });

        modelBuilder.Entity<UtilityMeterReading>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BillingPeriod).HasMaxLength(16).IsRequired();
            entity.Property(x => x.PreviousIndex).HasPrecision(12, 3);
            entity.Property(x => x.CurrentIndex).HasPrecision(12, 3);
            entity.Property(x => x.Consumption).HasPrecision(12, 3);
            entity.HasIndex(x => new { x.PropertyId, x.MeterType, x.BillingPeriod });
        });

        modelBuilder.Entity<VisitorPass>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.VisitorName).HasMaxLength(140).IsRequired();
            entity.Property(x => x.VehiclePlate).HasMaxLength(24);
            entity.Property(x => x.QrToken).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.QrToken).IsUnique();
            entity.HasIndex(x => new { x.PropertyId, x.Status });
        });

        modelBuilder.Entity<ParcelRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CarrierName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.TrackingCode).HasMaxLength(80);
            entity.HasIndex(x => new { x.PropertyId, x.Status });
        });

        modelBuilder.Entity<AmenityFacility>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => x.PropertyId);
        });

        modelBuilder.Entity<AmenityReservation>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.FacilityId, x.StartsAtUtc, x.EndsAtUtc });
        });

        modelBuilder.Entity<MaintenanceSchedule>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AssetName).HasMaxLength(140).IsRequired();
            entity.Property(x => x.VendorName).HasMaxLength(140);
            entity.HasIndex(x => new { x.PropertyId, x.NextDueDate });
        });

        modelBuilder.Entity<SiteUserProfile>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(160);
            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.PreferredTheme).HasMaxLength(16).IsRequired();
            entity.HasIndex(x => x.IdentityUserId).IsUnique();
        });

        modelBuilder.Entity<PropertyInvitation>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Email).HasMaxLength(160).IsRequired();
            entity.Property(x => x.InviteToken).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.InviteToken).IsUnique();
            entity.HasIndex(x => new { x.PropertyId, x.Email });
        });

        modelBuilder.Entity<PropertyJoinRequest>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Email).HasMaxLength(160);
            entity.Property(x => x.PhoneNumber).HasMaxLength(32);
            entity.Property(x => x.BlockName).HasMaxLength(80);
            entity.Property(x => x.UnitNumber).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(400);
            entity.Property(x => x.RejectionReason).HasMaxLength(320);
            entity.HasIndex(x => new { x.PropertyId, x.Status });
            entity.HasIndex(x => new { x.RequesterIdentityUserId, x.Status });
        });

        // 15.12.2026: a request's messages and photos.
        modelBuilder.Entity<TicketComment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.AuthorName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Body).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.TicketId, x.CreatedAtUtc });
        });
        modelBuilder.Entity<PaymentReceiptFile>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OriginalFileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.StorageRelativePath).HasMaxLength(400).IsRequired();
            entity.HasIndex(x => x.LedgerEntryId).IsUnique();
            entity.HasIndex(x => x.UploadedAtUtc);
        });
        modelBuilder.Entity<TicketPhoto>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.StorageRelativePath).HasMaxLength(400).IsRequired();
            entity.Property(x => x.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.TicketId);
        });

        modelBuilder.Entity<ExpenseAttachment>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OriginalFileName).HasMaxLength(260).IsRequired();
            entity.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
            entity.Property(x => x.StorageRelativePath).HasMaxLength(400).IsRequired();
            entity.Property(x => x.Sha256Hex).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.ExpenseRecordId });
        });

        // ---- Finance core (plan section 2) ----
        modelBuilder.Entity<ChargeType>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Color).HasMaxLength(16).IsRequired();
            entity.Property(x => x.TenantSharePercent).HasPrecision(5, 2);
            entity.HasIndex(x => new { x.PropertyId, x.Code }).IsUnique();
        });

        modelBuilder.Entity<UnitChargeCoefficient>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Coefficient).HasPrecision(9, 4);
            entity.HasIndex(x => new { x.PropertyId, x.UnitId, x.ChargeTypeId }).IsUnique();
        });

        modelBuilder.Entity<UnitExemption>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Note).HasMaxLength(200);
            entity.Property(x => x.ChargeTypeIdsJson).HasMaxLength(4000).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.UnitId });
        });

        modelBuilder.Entity<ChargeBatch>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Period).HasMaxLength(7).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(320).IsRequired();
            entity.Property(x => x.CancelReason).HasMaxLength(320);
            entity.HasIndex(x => new { x.PropertyId, x.CreatedAtUtc });
            // One batch per recurring plan and period: a second run or server creates nothing.
            entity.HasIndex(x => new { x.RecurringPlanId, x.Period }).IsUnique().HasFilter("\"RecurringPlanId\" IS NOT NULL");
        });

        modelBuilder.Entity<Charge>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Period).HasMaxLength(7).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(320).IsRequired();
            entity.Property(x => x.DebtorName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Version).IsRowVersion();
            entity.Ignore(x => x.RemainingMinorUnits);
            entity.HasIndex(x => new { x.PropertyId, x.UnitId, x.Status });
            entity.HasIndex(x => new { x.PropertyId, x.DueDate });
            entity.HasIndex(x => x.BatchId);
            entity.HasIndex(x => x.UnitOccupancyId);
            entity.HasIndex(x => x.LateFeeSourceChargeId);
        });

        modelBuilder.Entity<PaymentAllocation>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.PaymentLedgerEntryId);
            entity.HasIndex(x => x.ChargeId);
        });

        modelBuilder.Entity<RecurringChargePlan>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.ExcludedUnitIdsJson).HasMaxLength(8000).IsRequired();
            entity.Property(x => x.LastGeneratedPeriod).HasMaxLength(7);
            entity.HasIndex(x => new { x.PropertyId, x.IsActive });
        });

        modelBuilder.Entity<PaymentNotice>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SenderName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Note).HasMaxLength(500);
            entity.Property(x => x.ChargeIdsJson).HasMaxLength(8000).IsRequired();
            entity.Property(x => x.ReceiptPath).HasMaxLength(400);
            entity.Property(x => x.ReceiptContentType).HasMaxLength(80);
            entity.Property(x => x.ReceiptFileName).HasMaxLength(200);
            entity.Property(x => x.RejectionReason).HasMaxLength(320);
            entity.HasIndex(x => new { x.PropertyId, x.Status });
            entity.HasIndex(x => new { x.PropertyId, x.UnitId });
        });

        modelBuilder.Entity<PropertyCardSettings>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CommissionPercent).HasPrecision(5, 2);
            entity.HasIndex(x => x.PropertyId).IsUnique();
        });
        modelBuilder.Entity<NotificationPreference>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PushOffJson).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.EmailOffJson).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.SmsOffJson).HasMaxLength(1000).IsRequired().HasDefaultValue("[]");
            entity.HasIndex(x => x.UserId).IsUnique();
        });
        modelBuilder.Entity<SmsDispatch>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Month });
        });
        modelBuilder.Entity<Broadcast>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Body).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.TargetIdsJson).HasMaxLength(8000).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.SentAtUtc, x.ScheduledAtUtc });
        });
        modelBuilder.Entity<Property>().Property(x => x.OverdueReminderDays).HasMaxLength(40);
        modelBuilder.Entity<CompanyProfile>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.BrandName).HasMaxLength(80).IsRequired();
            entity.Property(x => x.LegalName).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Domain).HasMaxLength(120).IsRequired();
            foreach (var name in new[] { nameof(CompanyProfile.CompanyWebsite), nameof(CompanyProfile.LogoUrl), nameof(CompanyProfile.LogoDarkUrl),
                         nameof(CompanyProfile.FaviconUrl), nameof(CompanyProfile.Instagram), nameof(CompanyProfile.LinkedIn), nameof(CompanyProfile.X),
                         nameof(CompanyProfile.YouTube), nameof(CompanyProfile.Facebook), nameof(CompanyProfile.Address) })
                entity.Property(name).HasMaxLength(400);
            foreach (var name in new[] { nameof(CompanyProfile.Phone), nameof(CompanyProfile.SecondaryPhone), nameof(CompanyProfile.WhatsApp),
                         nameof(CompanyProfile.Email), nameof(CompanyProfile.SupportEmail), nameof(CompanyProfile.City), nameof(CompanyProfile.TaxOffice),
                         nameof(CompanyProfile.TaxNumber), nameof(CompanyProfile.MersisNumber), nameof(CompanyProfile.KepAddress), nameof(CompanyProfile.WorkingHours) })
                entity.Property(name).HasMaxLength(160);
            // From onalotomasyon.com (28.11.2026); the admin edits it.
            entity.HasData(new CompanyProfile
            {
                Id = CompanyProfile.SingletonId, BrandName = "OnAl Site Takip",
                LegalName = "OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.", Domain = "onalsitetakip.com",
                CompanyWebsite = "https://onalotomasyon.com", Phone = "0505 707 20 05", SecondaryPhone = "0541 876 11 61", WhatsApp = "905057072005",
                Email = "info@onalotomasyon.com", SupportEmail = "info@onalotomasyon.com", Address = "Karatepe Mahallesi, Merkez", City = "Yozgat",
                LogoUrl = "https://onalotomasyon.com/logo-compact-dark.svg", WorkingHours = "Hafta içi 09:00–18:00",
                UpdatedAtUtc = new DateTimeOffset(2026, 11, 28, 0, 0, 0, TimeSpan.Zero)
            });
        });
        modelBuilder.Entity<BudgetLine>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Year, x.Kind, x.Category }).IsUnique();
        });
        modelBuilder.Entity<NotificationOutboxItem>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.CreatedAtUtc);
        });

        modelBuilder.Entity<PaymentIntent>().Property(x => x.ChargeIdsJson).HasMaxLength(8000);
        modelBuilder.Entity<PaymentIntent>().Property(x => x.ProviderToken).HasMaxLength(200);
        modelBuilder.Entity<PaymentIntent>().Property(x => x.FailureReason).HasMaxLength(320);

        modelBuilder.Entity<Unit>().Property(x => x.PaymentReference).HasMaxLength(24);
        modelBuilder.Entity<Unit>().HasIndex(x => new { x.PropertyId, x.PaymentReference }).IsUnique().HasFilter("\"PaymentReference\" IS NOT NULL");
        modelBuilder.Entity<FinancialAccount>().Property(x => x.AccountHolderName).HasMaxLength(160);

        modelBuilder.Entity<PeriodLock>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Period).HasMaxLength(7).IsRequired();
            entity.HasIndex(x => new { x.PropertyId, x.Period }).IsUnique();
        });
    }
}
