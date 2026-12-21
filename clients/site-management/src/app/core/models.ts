// OnAl Site Takip — API shapes (site-management-service). Money is always kuruş (minor units); enums are numbers.

export enum PropertyRole { Manager = 1, Board = 2, Auditor = 3, Owner = 4, Tenant = 5, Staff = 6 }
export enum OccupancyRole { Owner = 1, Tenant = 2 }
export enum ChargeStatus { Open = 1, PartiallyPaid = 2, Paid = 3, Cancelled = 4 }
export enum ChargeBatchStatus { Draft = 1, Published = 2, Cancelled = 3 }
export enum ChargeBatchKind { Single = 1, Bulk = 2, Recurring = 3, LateFee = 4 }
export enum ChargeAssignment { TenantFirst = 1, OwnerAlways = 2, Split = 3 }
export enum DistributionMethod { FixedPerUnit = 1, Equal = 2, LandShare = 3, SquareMeters = 4, Coefficient = 5 }
export enum PaymentMethod { Cash = 1, BankTransfer = 2, BankStatement = 3, Card = 4 }
export enum PaymentNoticeStatus { Pending = 1, Approved = 2, Rejected = 3 }
export enum AccountType { Cash = 1, Bank = 2 }
export enum AllocationOrder { LateFeeFirst = 1, PrincipalFirst = 2 }
export enum MidMonthMoveRule { PeriodStart = 1, ProratedByDays = 2 }
export enum BankLineDirection { In = 1, Out = 2 }
export enum BankLineMatchStatus { Unmatched = 1, Suggested = 2, Applied = 3, Ignored = 4, AlreadyRecorded = 5 }
export enum BroadcastTarget { Everyone = 1, Blocks = 2, Units = 3, Debtors = 4, Owners = 5, Tenants = 6, Staff = 7 }
export enum BudgetLineKind { Income = 1, Expense = 2 }
export enum PaymentIntentStatus { Pending = 1, Succeeded = 2, Failed = 3, Cancelled = 4, Refunded = 5 }
export enum TicketStatus { Open = 1, InProgress = 2, Resolved = 3, Closed = 4 }
export enum UnitType { Residential = 1, Commercial = 2, Office = 3, CommonArea = 4 }
export enum PropertyType { Apartment = 1, Complex = 2, Residence = 3, BusinessCenter = 4 }
export enum PlanStatus { Open = 0, Trial = 1, Active = 2, Expired = 3 }
export enum JoinRequestStatus { Pending = 1, Approved = 2, Rejected = 3, Cancelled = 4 }

export const ROLE_LABEL: Record<number, string> = {
  1: 'Site yöneticisi', 2: 'Yönetim kurulu', 3: 'Denetçi', 4: 'Kat maliki', 5: 'Kiracı', 6: 'Personel'
};
export const CHARGE_STATUS_LABEL: Record<number, string> = { 1: 'Ödenmedi', 2: 'Kısmen ödendi', 3: 'Ödendi', 4: 'İptal' };
export const METHOD_LABEL: Record<number, string> = { 1: 'Nakit', 2: 'Havale/EFT', 3: 'Banka ekstresi', 4: 'Kredi kartı' };
export const DISTRIBUTION_LABEL: Record<number, string> = {
  1: 'Her daireye aynı tutar', 2: 'Toplamı eşit böl', 3: 'Arsa payına göre', 4: 'Metrekareye göre', 5: 'Daire katsayısına göre'
};
export const ASSIGNMENT_LABEL: Record<number, string> = { 1: 'Kiracı varsa kiracı', 2: 'Her zaman malik', 3: 'Yüzdeyle böl' };
export const TICKET_STATUS_LABEL: Record<number, string> = { 1: 'Açık', 2: 'İşlemde', 3: 'Çözüldü', 4: 'Kapandı' };
export const TARGET_LABEL: Record<number, string> = {
  1: 'Herkes', 2: 'Seçili bloklar', 3: 'Seçili daireler', 4: 'Borcu gecikenler', 5: 'Kat malikleri', 6: 'Kiracılar', 7: 'Personel'
};

export interface UserProfile {
  identityUserId: string; fullName: string; email?: string | null; phoneNumber?: string | null; preferredTheme: string;
  isProfileCompleted: boolean; kvkkAcceptedAtUtc?: string | null; pendingInvitationCount: number;
}
export interface PropertySummary {
  id: string; name: string; propertyType: PropertyType; status: number; city?: string | null; district?: string | null;
  blockCount: number; unitCount: number; monthlyLateFeePercent: number; userRoles: PropertyRole[];
}
export interface PlanInfo {
  status: PlanStatus; source: string; planName?: string | null; endsAtUtc?: string | null; unitLimit?: number | null; unitCount: number;
  canWrite: boolean; unitsLeft?: number | null;
}
export interface CompanyProfile {
  brandName: string; legalName: string; domain: string; companyWebsite?: string | null; phone?: string | null; secondaryPhone?: string | null;
  whatsApp?: string | null; email?: string | null; supportEmail?: string | null; address?: string | null; city?: string | null;
  taxOffice?: string | null; taxNumber?: string | null; mersisNumber?: string | null; kepAddress?: string | null; logoUrl?: string | null;
  logoDarkUrl?: string | null; faviconUrl?: string | null; instagram?: string | null; linkedIn?: string | null; x?: string | null;
  youTube?: string | null; facebook?: string | null; workingHours?: string | null; updatedAtUtc: string;
}

// ---- Structure ----
export interface Occupancy { id: string; role: OccupancyRole; fullName: string; phoneNumber?: string | null; email?: string | null; startDate: string; endDate?: string | null; isActive: boolean; }
/** 14.12.2026: everyone who has lived in or owned a unit, with their own charges. */
export interface Resident extends Occupancy { hasAccount: boolean; chargedMinorUnits: number; paidMinorUnits: number; openMinorUnits: number; overdueMinorUnits: number; noContact: boolean; }
export interface Unit { id: string; blockId: string; blockName: string; unitNumber: string; floorNumber: number; unitType: UnitType; areaSquareMeters: number; landShareRatio: number; isActive: boolean; activeOccupancies: Occupancy[]; }
export interface Block { id: string; name: string; floorCount: number; isDefault: boolean; units: Unit[]; }
export interface Structure { propertyId: string; propertyName: string; propertyType: PropertyType; monthlyLateFeePercent: number; unitCapacityLimit: number; blocks: Block[]; }

// ---- Charges ----
export interface ChargeType { id: string; code: string; name: string; color: string; assignment: ChargeAssignment; tenantSharePercent: number; lateFeeApplies: boolean; cardPayable: boolean; isSystem: boolean; isActive: boolean; sortOrder: number; }
export interface Charge {
  id: string; batchId: string; unitId: string; blockName: string; unitNumber: string; occupancyId?: string | null; debtorRole?: OccupancyRole | null;
  debtorName: string; chargeTypeId: string; chargeTypeName: string; chargeTypeColor: string; period: string; description: string;
  amountMinorUnits: number; paidMinorUnits: number; remainingMinorUnits: number; dueDate: string; status: ChargeStatus; isLateFee: boolean;
}
export interface ChargeBatch { id: string; kind: ChargeBatchKind; status: ChargeBatchStatus; chargeTypeId: string; period: string; description: string; totalMinorUnits: number; lineCount: number; dueDate: string; createdAtUtc: string; publishedAtUtc?: string | null; creditAppliedMinorUnits?: number; creditAppliedUnitCount?: number; }
export interface ChargeScopeInput { blockIds?: string[] | null; unitIds?: string[] | null; unitTypes?: UnitType[] | null; includeVacant: boolean; excludedUnitIds?: string[] | null; }
export interface ChargeRequest { chargeTypeId: string; method: DistributionMethod; amountMinorUnits: number; period: string; dueDate: string; description: string; scope?: ChargeScopeInput | null; customAmounts?: { unitId: string; amountMinorUnits: number; note?: string | null }[] | null; publish: boolean; }
export interface ChargePreviewLine { unitId: string; blockName: string; unitNumber: string; occupancyId?: string | null; debtorRole?: OccupancyRole | null; debtorName: string; amountMinorUnits: number; note?: string | null; }
/** 14.12.2026: per-unit amounts read from an Excel list (a heat cost company's, say). */
export interface AmountFileRow { line: number; label: string; unitId?: string | null; unitName?: string | null; amountMinorUnits: number; note?: string | null; }
export interface AmountFileResult { title?: string | null; period?: string | null; dueDate?: string | null; billMinorUnits?: number | null; totalMinorUnits: number;
  fileTotalMinorUnits?: number | null; rows: AmountFileRow[]; warnings: string[]; }
/** 14.12.2026: a message the site sent to someone of a unit (address masked). */
export interface UnitMessage { sentAtUtc: string; channel: 'push' | 'email' | 'sms'; recipient: string; category: string; title: string; personName?: string | null; }
/** 14.12.2026: the public page of a resident's personal payment link. */
export interface PayLinkCharge { id: string; description: string; dueDate: string; remainingMinorUnits: number; overdue: boolean; cardPayable: boolean; }
export interface PayLink { siteName: string; unitLabel: string; personName: string; charges: PayLinkCharge[]; totalMinorUnits: number; cardPayableMinorUnits: number;
  cardEnabled: boolean; commissionPercent: number; commissionPassedToResident: boolean;
  accounts: { name: string; bankName?: string | null; iban?: string | null; accountHolderName?: string | null }[]; contactStopped: boolean; }
export interface ChargePreview { totalMinorUnits: number; lines: ChargePreviewLine[]; warnings: string[]; }
export interface RecurringPlan {
  id: string; chargeTypeId: string; name: string; method: DistributionMethod; amountMinorUnits: number; frequencyMonths: number; createDayOfMonth: number;
  dueDayOfMonth: number; startPeriod: string; endPeriod?: string | null; includeVacantUnits: boolean; excludedUnitIds: string[]; autoPublish: boolean;
  isActive: boolean; lastGeneratedPeriod?: string | null; nextPeriods: string[];
}
export interface UnitAccount { unitId: string; charges: Charge[]; openMinorUnits: number; overdueMinorUnits: number; creditMinorUnits: number; }
export interface PaymentResult { ledgerEntryId: string; receiptNumber: string; allocations: { chargeId: string; amountMinorUnits: number }[]; creditMinorUnits: number; }
export interface FinanceSettings {
  lateFeeEnabled: boolean; monthlyLateFeePercent: number; lateFeeGraceDays: number; lateFeeFromDueDate: boolean; lateFeeMinimumMinorUnits: number;
  allocationOrder: AllocationOrder; midMonthMoveRule: MidMonthMoveRule; ownerSeesTenantBalance: boolean; statementAutoApplyThreshold: number;
}
export interface PeriodLock { period: string; lockedAtUtc: string; }

// ---- Payment channels ----
export interface Account { id: string; name: string; accountType: AccountType; bankName?: string | null; iban?: string | null; accountHolderName?: string | null; openingBalanceMinorUnits: number; showToResidents: boolean; isActive: boolean; }
export interface PaymentInfo {
  accounts: { id: string; name: string; bankName?: string | null; iban: string; accountHolderName?: string | null }[];
  units: { unitId: string; blockName: string; unitNumber: string; paymentReference: string }[];
  cardPaymentEnabled: boolean;
}
export interface PaymentNotice {
  id: string; unitId: string; blockName: string; unitNumber: string; financialAccountId: string; amountMinorUnits: number; transferDate: string;
  senderName: string; note?: string | null; hasReceipt: boolean; status: PaymentNoticeStatus; rejectionReason?: string | null;
  paymentLedgerEntryId?: string | null; receiptNumber?: string | null; createdAtUtc: string; reviewedAtUtc?: string | null;
}
export interface StatementLine {
  lineId: string; lineIndex: number; transactionDate: string; direction: BankLineDirection; amountMinorUnits: number; description: string;
  counterpartyName?: string | null; counterpartyIban?: string | null; matchStatus: BankLineMatchStatus; matchScore: number; suggestedUnitId?: string | null;
  suggestedUnitLabel?: string | null; matchedNoticeId?: string | null; suggestedExpenseCategory?: string | null; appliedLedgerEntryId?: string | null;
}
export interface StatementImport {
  importId: string; newLines: number; skippedDuplicates: number; autoApplied: number; lines: StatementLine[];
  skippedBeforeCutoff: number; cutoff?: string | null; gapWarning?: string | null; alreadyRecorded: number;
}
export interface StatementImportSummary {
  importId: string; financialAccountId: string; sourceFileName: string; uploadedAtUtc: string; firstDate?: string | null; lastDate?: string | null;
  lines: number; applied: number; alreadyRecorded: number; ignored: number; waiting: number;
}
export interface ExpenseCategory { name: string; expenseCount: number; totalMinorUnits: number; isHidden: boolean; isDefined: boolean; }
export interface StatementStatus { financialAccountId: string; lastStatementDate?: string | null; }
export interface StatementDecision { lineId: string; targetUnitId?: string | null; expenseCategory?: string | null; ignore: boolean; saveAsRule: boolean; force?: boolean; }
export interface CardSettings {
  providerKey: string; isEnabled: boolean; testMode: boolean; merchantIdOrApiKey?: string | null; hasSecret: boolean; hasSalt: boolean;
  commissionPercent: number; passCommissionToResident: boolean; minAmountMinorUnits: number; settlementAccountId?: string | null; updatedAtUtc?: string | null;
}
export interface CardStart { intentId: string; providerKey: string; principalMinorUnits: number; commissionMinorUnits: number; totalMinorUnits: number; checkoutUrl: string; }
export interface CardStatus { intentId: string; status: PaymentIntentStatus; totalMinorUnits: number; receiptNumber?: string | null; failureReason?: string | null; }

// ---- Expenses ----
export interface Expense { id: string; financialAccountId: string; category: string; title: string; vendorName?: string | null; amountMinorUnits: number; expenseDate: string; hasDocument: boolean; noDocumentReason?: string | null; createdAtUtc: string; ledgerEntryId?: string | null; isReversed: boolean; sharedWithResidents?: boolean; }
export interface FinanceSummary { totalCashAndBankMinorUnits: number; totalAssessedMinorUnits: number; totalCollectedMinorUnits: number; totalExpenseMinorUnits: number; totalOverdueMinorUnits: number; totalOpenMinorUnits: number; documentedExpenseCount: number; undocumentedExpenseCount: number; collectionRatePercent: number; }

// ---- Notifications ----
/** scope: the site id the message is about (null for platform-wide). */
export interface InboxItem { id: string; scope?: string | null; category: string; title: string; body: string; link?: string | null; createdAtUtc: string; isRead: boolean; }
export interface Inbox { unreadCount: number; items: InboxItem[]; }
export interface NotificationPreferences { pushOff: string[]; emailOff: string[]; quietHours: boolean; categories: string[]; smsOff?: string[]; smsCategories?: string[]; }
export interface NotificationSettings {
  reminderDaysBefore: number; reminderOnDueDate: boolean; overdueReminderDays: string; notifyOwnerOfTenantDebt: boolean; notifyNewCharges: boolean;
  /** SMS (28.11.2026): the manager's switches; the monthly allowance is given by OnAl and read-only here. */
  smsBeforeDue: boolean; smsOverdue: boolean; smsPaymentReceived: boolean; smsBroadcast: boolean; smsMonthlyLimit: number; smsUsedThisMonth: number;
}
export interface RecipientPreview { recipientCount: number; smsAllowed: boolean; smsRecipientCount: number; smsRemaining: number; contactCount?: number; }
export interface Broadcast { id: string; target: BroadcastTarget; title: string; push: boolean; email: boolean; sms?: boolean; scheduledAtUtc: string; sentAtUtc?: string | null; recipientCount: number; readCount: number | null; }
export interface DebtReminderResult { units: number; people: number; unreachable: number; smsAllowed: boolean; }

// ---- Community ----
export interface Announcement { id: string; title: string; content: string; isPinned: boolean; createdAtUtc: string; generalMeetingId?: string | null; }
export interface Ticket { id: string; unitId?: string | null; category: string; title: string; description: string; hasPhotoAttachment: boolean; status: TicketStatus; managerNote?: string | null; createdAtUtc: string; updatedAtUtc: string; }
export interface ExpenseFile { id: string; fileName: string; contentType: string; sizeBytes: number; uploadedAtUtc: string; }
export interface SharedInvoice { id: string; category: string; title: string; vendorName?: string | null; amountMinorUnits: number; expenseDate: string; files: { id: string; fileName: string; contentType: string }[]; }
export interface VisitorPass { id: string; unitId: string; unit: string; visitorName: string; vehiclePlate?: string | null; qrToken: string; validFromUtc: string; validUntilUtc: string; status: number; checkedInAtUtc?: string | null; }
export interface Parcel { id: string; unitId: string; unit: string; carrierName: string; trackingCode?: string | null; status: number; receivedAtUtc: string; deliveredAtUtc?: string | null; }
export interface Facility { id: string; name: string; maxConcurrentCapacity: number; }
export interface Reservation { id: string; facilityId: string; unit?: string | null; startsAtUtc: string; endsAtUtc: string; mine: boolean; }
export interface MaintenanceItem { id: string; assetName: string; vendorName?: string | null; intervalDays: number; lastCompletedDate?: string | null; nextDueDate: string; isOverdue: boolean; }
export interface TicketComment { id: string; authorName: string; fromManagement: boolean; mine: boolean; body: string; createdAtUtc: string; }
export interface TicketThread { ticket: Ticket; unit?: string | null; openedBy: string; comments: TicketComment[]; photos: string[]; canUpdateStatus: boolean; }
export interface MyPaymentLine { description: string; period: string; amountMinorUnits: number; }
export interface MyPayment { id: string; unitId: string; unit: string; date: string; amountMinorUnits: number; method?: number | null; receiptNumber?: string | null; description: string; reversed: boolean; lines: MyPaymentLine[]; hasReceiptFile?: boolean; }

// ---- Members ----
export interface Member { membershipId: string; identityUserId: string; fullName: string; email?: string | null; phoneNumber?: string | null; role: PropertyRole; createdAtUtc: string; }
export interface Invitation { id: string; propertyId: string; email: string; role: PropertyRole; unitId?: string | null; inviteToken: string; expiresAtUtc: string; isAccepted: boolean; isRevoked: boolean; }
export interface JoinRequest {
  id: string; propertyId: string; propertyName: string; requesterIdentityUserId: string; fullName: string; email?: string | null; phoneNumber?: string | null;
  requestedRole: PropertyRole; blockName?: string | null; unitNumber: string; unitId?: string | null; note?: string | null; status: JoinRequestStatus;
  rejectionReason?: string | null; createdAtUtc: string; reviewedAtUtc?: string | null;
}

// ---- Reports ----
export interface AmountLine { key: string; label: string; amountMinorUnits: number; count: number; }
export interface AccountMovement { accountId?: string | null; name: string; iban?: string | null; openingMinorUnits: number; inMinorUnits: number; outMinorUnits: number; closingMinorUnits: number; }
export interface IncomeExpense {
  from: string; to: string; accrued: AmountLine[]; totalAccruedMinorUnits: number; collected: AmountLine[]; totalCollectedMinorUnits: number;
  expenses: AmountLine[]; totalExpenseMinorUnits: number; netCashMinorUnits: number; accounts: AccountMovement[];
}
export interface TrialBalanceRow { unitId: string; blockName: string; unitNumber: string; residents?: string | null; openingMinorUnits: number; debitMinorUnits: number; creditMinorUnits: number; closingMinorUnits: number; }
export interface TrialBalance { from: string; to: string; rows: TrialBalanceRow[]; openingMinorUnits: number; debitMinorUnits: number; creditMinorUnits: number; closingMinorUnits: number; }
export interface BudgetLine { kind: BudgetLineKind; category: string; plannedMinorUnits: number; }
export interface BudgetActualLine { kind: BudgetLineKind; category: string; label: string; plannedMinorUnits: number; actualMinorUnits: number; varianceMinorUnits: number; realizedPercent?: number | null; }
export interface BudgetActual { year: number; asOf: string; lines: BudgetActualLine[]; plannedIncomeMinorUnits: number; actualIncomeMinorUnits: number; plannedExpenseMinorUnits: number; actualExpenseMinorUnits: number; }
export interface AgingRow { unitId: string; blockName: string; unitNumber: string; primaryResidentName?: string | null; totalAssessedMinorUnits: number; totalPaidMinorUnits: number; balanceMinorUnits: number; maxOverdueDays: number; agingBucket: string; }

/** 18.12.2026: ledger filters; every one is applied on the server over every row. */
export interface LedgerQuery { from?: string; to?: string; entryType?: number; unitId?: string; blockId?: string; paymentMethod?: number; q?: string }
export interface LedgerPage { items: LedgerRow[]; totalCount: number; totalMinorUnits: number; }
export interface ChargePage { items: Charge[]; totalCount: number; remainingMinorUnits: number; }
export interface LedgerRow {
  id: string; entryDate: string; dueDate?: string | null; entryType: number; chargeScope?: number | null; paymentMethod?: number | null; blockName?: string | null;
  unitNumber?: string | null; amountMinorUnits: number; description: string; reversalOfEntryId?: string | null; createdAtUtc: string; receiptNumber?: string | null; isReversed: boolean;
}

export interface ApiError { code?: string; message?: string; }

/** Result of the unit-and-resident import (07.12.2026). */
export interface UnitImportResult { createdBlocks: number; createdUnits: number; createdOccupancies: number; skippedDuplicates: number; warnings: string[]; }

/** 14.12.2026: Site ayarları → Muafiyetler. */
export enum ExemptionReason { Manager = 1, Caretaker = 2, Other = 3 }
export interface Exemption {
  id: string; unitId: string; blockName: string; unitNumber: string; reason: ExemptionReason; note?: string | null;
  chargeTypeIds: string[]; startDate: string; endDate?: string | null; isActive: boolean;
}
export interface UpsertExemption { unitId: string; reason: ExemptionReason; note?: string | null; chargeTypeIds: string[]; startDate: string; }

// ---- 16.12.2026: unit balances, advances, payments and the site's own bills ----
export interface UnitBalance {
  unitId: string; blockName: string; unitNumber: string; residentName?: string | null; openMinorUnits: number; overdueMinorUnits: number;
  openChargeCount: number; oldestDueDate?: string | null; creditMinorUnits: number; netMinorUnits: number;
}
export interface Debtor {
  key: string; name: string; units: string[]; unitIds: string[]; chargeCount: number; openMinorUnits: number; creditMinorUnits: number; fileName: string;
}
export interface UnitPaymentAllocation { chargeId: string; chargeDescription: string; period: string; chargeTypeName: string; amountMinorUnits: number; }
export interface UnitPayment {
  entryId: string; date: string; amountMinorUnits: number; receiptNumber?: string | null; description: string; method?: number | null;
  allocatedMinorUnits: number; leftMinorUnits: number; allocations: UnitPaymentAllocation[];
}
export type PayableStatus = 'open' | 'partial' | 'paid' | 'cancelled';
export interface PayablePayment { id: string; expenseId: string; amountMinorUnits: number; paidOn: string; expenseTitle: string; }
export interface Payable {
  id: string; payeeName: string; category: string; title: string; invoiceNumber?: string | null; note?: string | null;
  amountMinorUnits: number; paidMinorUnits: number; remainingMinorUnits: number; dueDate: string; status: PayableStatus; isOverdue: boolean;
  daysToDue: number; recurringPayableId?: string | null; period?: string | null; createdAtUtc: string; payments: PayablePayment[]; files?: PayableFile[];
}
export interface PayableFile { id: string; fileName: string; contentType: string; sizeBytes: number; uploadedAtUtc: string; }
/** 16.12.2026: what was read from an uploaded bill; uncertain fields are to be checked against the bill. */
export interface InvoiceScan {
  fileId: string; fileName: string; source: string; payeeName?: string | null; taxNumber?: string | null; subscriberNo?: string | null;
  invoiceNumber?: string | null; invoiceDate?: string | null; dueDate?: string | null; amountMinorUnits?: number | null; category?: string | null;
  title?: string | null; uncertain: string[]; knownVendor: boolean; duplicatePayableId?: string | null; message?: string | null;
}
export interface UpsertPayable { payeeName: string; category: string; title: string; amountMinorUnits: number; dueDate: string; invoiceNumber?: string | null; note?: string | null; fileIds?: string[]; }
export interface PayablesSummary {
  openCount: number; openMinorUnits: number; overdueCount: number; overdueMinorUnits: number; dueThisWeekCount: number; dueThisWeekMinorUnits: number;
  upcoming: Payable[];
}
export interface PayableCandidate { expenseId: string; title: string; vendorName?: string | null; category: string; amountMinorUnits: number; expenseDate: string; likely: boolean; }
export interface RecurringPayable {
  id: string; payeeName: string; category: string; title: string; amountMinorUnits: number; dayOfMonth: number; startPeriod: string; lastPeriod?: string | null; isActive: boolean;
}
export interface UpsertRecurringPayable { payeeName: string; category: string; title: string; amountMinorUnits: number; dayOfMonth: number; startPeriod: string; isActive: boolean; }

// ---- 19.12.2026: general assembly (genel kurul) ----
export enum MeetingKind { Ordinary = 1, Extraordinary = 2 }
export enum MeetingSession { First = 1, Second = 2 }
export enum MeetingStatus { Draft = 1, Called = 2, Held = 3, Closed = 4 }
export enum VoteMode { None = 0, PerPerson = 1, Totals = 2 }
export enum Presence { Absent = 0, InPerson = 1, ByProxy = 2 }
export enum VoteChoice { Yes = 1, No = 2, Abstain = 3 }
export type MeetingPdf = 'call' | 'delivery' | 'hazirun' | 'proxy' | 'minutes';
export interface SaveMeeting { kind: MeetingKind; title: string; firstAt: string; firstPlace: string; secondAt?: string | null; secondPlace?: string | null; callText?: string | null; agenda: string[]; }
export interface MeetingSummary { id: string; kind: MeetingKind; title: string; firstAt: string; firstPlace: string; status: MeetingStatus; calledAtUtc?: string | null; }
export interface AgendaItem { id: string; order: number; title: string; decisionText?: string | null; voteMode: VoteMode; yes: number; no: number; abstain: number; }
export interface Meeting extends MeetingSummary {
  secondAt?: string | null; secondPlace?: string | null; callText?: string | null; heldSession?: MeetingSession | null; chairName?: string | null;
  secretaryNames?: string | null; agenda: AgendaItem[]; showLandShare: boolean; daysUntilFirst: number;
}
export interface MeetingQuorum { people: number; peopleTotal: number; share?: number | null; shareTotal?: number | null; peopleMet: boolean; shareMet?: boolean | null; unitsMissingShare: number; }
export interface MeetingAttendee { id: string; unitId: string; block: string; unitNumber: string; ownerNames: string; landShare?: number | null; presence: Presence; proxyName?: string | null; }
/** 21.12.2026: proxyWarnings: a proxy standing for more owners than KMK md. 31 allows. */
export interface ProxyWarning { name: string; count: number; limit: number }
export interface MeetingAttendance { rows: MeetingAttendee[]; quorum: MeetingQuorum; showLandShare: boolean; marked: boolean; proxyWarnings?: ProxyWarning[] }
export interface ItemResult { yes: number; no: number; abstain: number; accepted: boolean; yesSharePercent?: number | null; }
export interface MeetingDecision { item: AgendaItem; result: ItemResult; noNames: string[]; abstainNames: string[]; votes: Record<string, VoteChoice>; }
export interface SaveDecision { decisionText?: string | null; yes?: number | null; no?: number | null; abstain?: number | null; votes?: { attendeeId: string; choice: VoteChoice }[] | null; }
export interface SendMeetingCall { includeTenants: boolean; push: boolean; email: boolean; sms: boolean; onlyNew: boolean; }
export interface SendMeetingCallResult { app: number; email: number; sms: number; skipped: number; }
export interface MeetingRecipient { unitId: string; block: string; unitNumber: string; name: string; role: string; channels: string; skipReason?: string | null; sentAtUtc: string; }
export interface MeetingDelivery { unitId: string; deliveredOn?: string | null; receivedBy?: string | null; }
export interface ResidentMeeting { id: string; kind: MeetingKind; title: string; firstAt: string; firstPlace: string; secondAt?: string | null; secondPlace?: string | null; agenda: string[]; decisionsPublished: boolean; }
export interface PublicMeetingCall { siteName: string; kind: MeetingKind; firstAt: string; firstPlace: string; secondAt?: string | null; secondPlace?: string | null; agenda: string[]; }
export interface MeetingDeliveryRow { no: number; unitId: string; block: string; unitNumber: string; ownerNames: string; platform: string; deliveredOn?: string | null; receivedBy?: string | null; }

/** 21.12.2026: a law text on the legislation (mevzuat) page. */
export interface LegislationSummary { id: string; kind: string; title: string; number: string | null; retrievedAt: string; articleCount: number }
export interface LegislationArticle { key: string; label: string; heading: string; paragraphs: string[]; notes?: string[] }
export interface LegislationSection { title: string; notes?: string[]; articles: LegislationArticle[] }
export interface LegislationDocument { id: string; kind: string; title: string; number?: string; officialGazette?: string; sourceUrl: string; retrievedAt: string; sections: LegislationSection[] }
