# Site Takip — Genel Kurul Modülü Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let a Site Takip manager create a general assembly, produce its five documents, send the call, and run attendance and voting. The meeting's decisions are then published to residents, on web and mobile.

**Architecture:**
- New tables and one `GeneralMeetingOperations` class in `site-management-service`, exposed by `GeneralMeetingEndpoints.cs`.
- Pure maths (roster, quorum, vote result) live in `SiteManagement.Application/GeneralMeetings/MeetingMath.cs`, so they can be unit tested.
- PDFs are rendered by `GeneralMeetingPdf.cs` (QuestPDF, same style as `AuditReportPdf`) from records that the operations build.
- Web (Angular) and mobile (Flutter) call the same endpoints.

**Tech Stack:** .NET 10 Minimal API, EF Core + Npgsql, QuestPDF, xUnit + Testcontainers; Angular 21 standalone + signals; Flutter + Riverpod + dio.

**Spec:** `docs/superpowers/specs/2026-12-19-site-takip-genel-kurul-design.md` (approved 19.12.2026). Read it before any task; section numbers below (§) refer to it.

## Global Constraints

- **Text and comments:** All user-visible text is Turkish. Code comments are short and in English.
- **File style:**
  - Keep each file's existing line endings. Some `.cs` files are CRLF; edit those with a tool that keeps CRLF.
  - Use file-scoped namespaces and `record` for Application contracts.
- **Database:** One additive EF migration only, named `GeneralMeetings`.
- **Files not to touch:**
  - `content-packs/`, `.env`, `docker-compose.*.production.yml`.
  - The root `.uitest-*` files.
  - The working tree has `content-packs/` line-ending changes; never stage them. Commit by path.
- **Commits:** End every commit with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Common areas:** Units with `UnitType.CommonArea` never appear in owner lists, quorum or votes.
- **Land share:** If no active non-common unit has `LandShareRatio > 0`, every land-share column, total and percentage is omitted from screens and PDFs (`ShowLandShare == false`).
- **Nothing blocks:**
  - Every step is optional. No endpoint may refuse because an earlier step (sending, attendance, voting) was skipped.
  - The only refusals are invalid input and wrong role.
- **Roles:**
  - Writes use `PropertyRoleSets.Manager`.
  - Manager reads use `PropertyRoleSets.Oversight`.
  - Resident reads use `PropertyRoleSets.AnyMember` and only see meetings with `Status >= Called`.
- **Personal data in resident output:** The resident view and published announcements never contain phone numbers or e-mail addresses.
- **Error format:** Errors are `{ code, message }` with a Turkish message. Use the existing `FinanceRuleException` filter pattern from `PayLinkEndpoints.cs`.
- **Tests:**
  - Server: `dotnet test tests/Integration/SiteManagement.IntegrationTests --filter "FullyQualifiedName~GeneralMeeting"` (needs Docker) and `dotnet test tests/Unit/SiteManagement.Application.UnitTests --filter "FullyQualifiedName~GeneralMeeting"`.
  - Web: `npm run build` in `clients/site-management`.
  - Mobile: `flutter analyze` and `flutter test` in `clients/site-management-mobile`.

## Review Focus

1. **A co-owned unit** (two active owner occupancies on one unit) is one roster row with the names joined by " / ". It counts as one person per distinct owner in quorum, and its land share is counted once. → Task 2 test `Roster_CoOwnedUnit_IsOneRowTwoPeople`.
2. **An owner changes between the call and the meeting** (a "Sakin değişikliği" after sending). The attendance roster is created from owners on the day attendance is first opened, while recipients keep the old owner. Resending must reach the new owner only. → Task 6 test `Resend_AfterOwnerChange_ReachesOnlyTheNewOwner`.
3. **Attendance marked for only some units.** Unmarked rows are `Absent`, voting is per person over the present rows only, and minutes list only present and proxy rows. → Task 4 test `Minutes_WithPartialAttendance_SignsOnlyPresent`.
4. **A unit with an expired or reused token link.** An expired token returns 404 with a Turkish message and no meeting data. A token never reveals another meeting. → Task 6 test `PublicCall_ExpiredToken_IsNotFound`.
5. **Switching vote mode after votes exist.** Marking attendance after totals were typed switches the item to per-person; the typed totals are kept only until the first per-person vote is saved. Clearing attendance (all `Absent`) falls back to totals. → Task 4 test `VoteMode_FollowsAttendance`.

---

## File Structure

**Server** (`services/site-management-service/`):
- Create `SiteManagement.Domain/GeneralMeetingEntities.cs`: entities and enums (§7.1).
- Modify `SiteManagement.Domain/CommunityEntities.cs`: `Announcement.GeneralMeetingId` (Guid?).
- Modify `SiteManagement.Infrastructure/SiteManagementDbContext.cs`: DbSets and configuration.
- Create `SiteManagement.Infrastructure/Migrations/<ts>_GeneralMeetings.cs`, generated.
- Create `SiteManagement.Application/GeneralMeetings/MeetingMath.cs`: pure roster, quorum and vote maths.
- Create `SiteManagement.Application/GeneralMeetings/GeneralMeetingContracts.cs`: DTOs and requests.
- Create `SiteManagement.Infrastructure/GeneralMeetings/GeneralMeetingOperations.cs`: CRUD, roster, attendance, votes, send, publish, public token.
- Create `SiteManagement.Infrastructure/GeneralMeetings/GeneralMeetingPdf.cs`: five PDFs.
- Create `SiteManagement.Infrastructure/GeneralMeetings/MeetingTexts.cs`: default agenda, legal wording constants (§7.2 "metinler tek bir yerde").
- Modify `SiteManagement.Infrastructure/Notifications/NotificationOperations.cs`: per-contact link override.
- Create `SiteManagement.API/GeneralMeetingEndpoints.cs`; modify `SiteManagement.API/Program.cs` (register operations and map endpoints).
- Modify `SiteManagement.Application/Phase3Contracts.cs` and `SiteManagement.Infrastructure/SiteManagementPhase3Operations.cs`: `AnnouncementDto.GeneralMeetingId`.

**Tests:**
- Create `tests/Unit/SiteManagement.Application.UnitTests/GeneralMeetingMathTests.cs`.
- Create `tests/Integration/SiteManagement.IntegrationTests/GeneralMeetingTests.cs`.

**Web** (`clients/site-management/src/app/`):
- Modify `core/api.service.ts`, `core/models.ts` (or the models file `api.service.ts` imports as `M`), `app.routes.ts`, `layout/nav.ts`.
- Create `features/meetings/meetings.page.ts` (list), `features/meetings/meeting.page.ts` (tabs), `features/meetings/meeting-resident.page.ts`, `features/public/meeting-call.page.ts`.
- Modify `features/community/` announcements list: link to the meeting when `generalMeetingId` is set.

**Mobile** (`clients/site-management-mobile/lib/`):
- Create `features/meetings/meeting_screens.dart` and `features/meetings/meeting_logic.dart` (pure helpers).
- Modify `app/router.dart`, `app/shell.dart`, `features/resident/resident_screens.dart` (announcement link).
- Test: create `test/meetings_test.dart`.

---

### Task 1: Data model and migration

**Files:**
- Create: `services/site-management-service/SiteManagement.Domain/GeneralMeetingEntities.cs`
- Modify: `SiteManagement.Domain/CommunityEntities.cs`, `SiteManagement.Infrastructure/SiteManagementDbContext.cs`
- Create: migration `GeneralMeetings`

**Interfaces:**
- Produces:
  - Enums:
    - `MeetingKind { Ordinary = 1, Extraordinary = 2 }`
    - `MeetingSession { First = 1, Second = 2 }`
    - `MeetingStatus { Draft = 1, Called = 2, Held = 3, Closed = 4 }`
    - `VoteMode { None = 0, PerPerson = 1, Totals = 2 }`
    - `Presence { Absent = 0, InPerson = 1, ByProxy = 2 }`
    - `VoteChoice { Yes = 1, No = 2, Abstain = 3 }`
  - Entities with exactly the fields of spec §7.1: `GeneralMeeting`, `MeetingAgendaItem`, `MeetingAttendee`, `MeetingVote`, `MeetingDelivery`, `MeetingRecipient`.
    - `FirstAt` and `SecondAt` are `DateTimeOffset`; `DeliveredOn` is `DateOnly?`.
    - `MeetingAttendee` has `OwnerNames` (string, names joined by " / ") and `OccupancyIdsJson` (string, JSON array), because a co-owned unit is one row.
    - `MeetingRecipient` keeps `Channels` as a comma-joined string (`app`, `email`, `sms`) and `SkipReason?` as a string (`no-contact`, `no-address`). It stores `TokenHash` (64 hex, unique index), never the raw token, and has `TokenExpiresAtUtc`.
  - DbSets: `GeneralMeetings`, `MeetingAgendaItems`, `MeetingAttendees`, `MeetingVotes`, `MeetingDeliveries`, `MeetingRecipients`.
  - Indexes:
    - `(PropertyId, FirstAt)` on meetings.
    - `(MeetingId, Order)` on agenda items.
    - Unique `(MeetingId, UnitId)` on attendees and on deliveries.
    - Unique `(AgendaItemId, AttendeeId)` on votes.
    - `(MeetingId, OccupancyId)` on recipients.
  - Cascade delete from meeting to all children.

- [ ] **Step 1:** Add the entities, the `Announcement.GeneralMeetingId` property and the DbContext configuration. String lengths: `Title` 200, places 200, `CallText` 4000, names 300, `DecisionText` 4000.
- [ ] **Step 2:** Generate the migration:
  `dotnet ef migrations add GeneralMeetings -p SiteManagement.Infrastructure -s SiteManagement.API`.
  Expected: only `CreateTable` and `AddColumn` operations (no drops or alters of existing columns).
- [ ] **Step 3:** `dotnet build services/site-management-service/SiteManagement.API`. Expected: 0 errors.
- [ ] **Step 4:** Commit by path: `feat(site-takip): genel kurul tabloları`.

### Task 2: Roster and quorum maths (pure)

**Files:**
- Create: `SiteManagement.Application/GeneralMeetings/MeetingMath.cs`
- Test: `tests/Unit/SiteManagement.Application.UnitTests/GeneralMeetingMathTests.cs`

**Interfaces:**
- Produces:
  - `record OwnerInput(Guid UnitId, string Block, string UnitNumber, UnitType Type, decimal LandShare, Guid OccupancyId, string FullName, string? Phone, Guid? UserId)`
  - `record RosterRow(Guid UnitId, string Block, string UnitNumber, decimal LandShare, IReadOnlyList<Guid> OccupancyIds, string OwnerNames, IReadOnlyList<string> PersonKeys)`
  - `static IReadOnlyList<RosterRow> MeetingMath.Roster(IEnumerable<OwnerInput> owners)`:
    - Drops `CommonArea` units and units with no owner.
    - Groups by unit and joins names with " / " in `StartDate` input order.
    - Sorts by block, then by unit number using the existing `NaturalComparer` (G-2 before G-10).
  - `static string MeetingMath.PersonKey(Guid? userId, string fullName, string? phone)`:
    - `"u:" + userId` when present.
    - Otherwise `"p:" + lower-invariant trimmed name + "|" + digits of phone`.
  - `static bool MeetingMath.ShowLandShare(IEnumerable<RosterRow> rows)`: true if any `LandShare > 0`.
  - `record Quorum(int People, int PeopleTotal, decimal? Share, decimal? ShareTotal, bool PeopleMet, bool? ShareMet, int UnitsMissingShare)`
  - `static Quorum MeetingMath.Quorum(IReadOnlyList<RosterRow> rows, IReadOnlySet<Guid> presentUnitIds)`:
    - Each count is over distinct person keys.
    - "Met" means more than half.
    - Share fields are null when `ShowLandShare` is false.
  - `record ItemResult(int Yes, int No, int Abstain, bool Accepted, decimal? YesSharePercent)`
  - `static ItemResult MeetingMath.Result(int yes, int no, int abstain, decimal? yesShare, decimal? shareTotal)`: `Accepted = yes > no`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public void Roster_DropsCommonAreaAndSortsNaturally()   // G-0 CommonArea gone; order G-1, G-2, G-10
[Fact] public void Roster_CoOwnedUnit_IsOneRowTwoPeople()       // one row, OwnerNames "Ali Öz / Ayşe Öz", PersonKeys.Count == 2
[Fact] public void PersonKey_SameNameAndPhone_IsSamePerson()    // "Fatma İçen","0532 111 22 33" == "fatma içen ","05321112233"
[Fact] public void Quorum_OwnerOfTwoUnits_CountsOnce()          // 3 units, 2 people; both of A's units present -> People 1 of 2, PeopleMet false
[Fact] public void Quorum_NoLandShares_HidesShare()             // Share, ShareTotal, ShareMet all null
[Fact] public void Quorum_SomeSharesMissing_ReportsCount()      // shares 10, 0, 20 -> UnitsMissingShare 1, ShareTotal 30
[Fact] public void Result_YesMustExceedNo()                     // (5,5,1) Accepted false; (6,5,0) true
```

- [ ] **Step 2:** Run `dotnet test tests/Unit/SiteManagement.Application.UnitTests --filter "FullyQualifiedName~GeneralMeetingMath"`. Expected: FAIL (types not defined).
- [ ] **Step 3:** Implement `MeetingMath` as specified above.
- [ ] **Step 4:** Run the same command. Expected: 7 passed.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul yeter sayı hesapları`.

### Task 3: Meeting CRUD, agenda defaults and endpoints

**Files:**
- Create: `SiteManagement.Application/GeneralMeetings/GeneralMeetingContracts.cs`, `SiteManagement.Infrastructure/GeneralMeetings/GeneralMeetingOperations.cs`, `SiteManagement.Infrastructure/GeneralMeetings/MeetingTexts.cs`, `SiteManagement.API/GeneralMeetingEndpoints.cs`
- Modify: `SiteManagement.API/Program.cs`
- Test: `tests/Integration/SiteManagement.IntegrationTests/GeneralMeetingTests.cs`

**Interfaces:**
- Consumes: Task 1 entities.
- Produces:
  - Route prefix `/api/site-management/v1/properties/{propertyId}/general-meetings`.
  - Contracts:
    - `record SaveMeetingRequest(MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt, string? SecondPlace, string? CallText, IReadOnlyList<string> Agenda)`
    - `record MeetingSummaryDto(Guid Id, MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, MeetingStatus Status, DateTimeOffset? CalledAtUtc)`
    - `record AgendaItemDto(Guid Id, int Order, string Title, string? DecisionText, VoteMode VoteMode, int Yes, int No, int Abstain)`
    - `record MeetingDto(...summary fields..., DateTimeOffset? SecondAt, string? SecondPlace, string? CallText, MeetingSession? HeldSession, string? ChairName, string? SecretaryNames, IReadOnlyList<AgendaItemDto> Agenda, bool ShowLandShare, int DaysUntilFirst)`
  - Operations:
    - `ListAsync(Guid propertyId, CancellationToken)`
    - `GetAsync(Guid propertyId, Guid id, CancellationToken)`
    - `CreateAsync(Guid propertyId, Guid userId, SaveMeetingRequest, CancellationToken)`
    - `UpdateAsync(Guid propertyId, Guid id, SaveMeetingRequest, CancellationToken)`: agenda items are matched by order. Removing an item with votes deletes its votes.
    - `DeleteAsync(...)`: only when `Status == Draft`.
    - `SetHeldAsync(Guid propertyId, Guid id, MeetingSession session, string? chair, string? secretaries, CancellationToken)`
  - Endpoints:
    - `GET ""` and `GET "/{id}"`: Oversight.
    - `POST ""`, `PUT "/{id}"`, `DELETE "/{id}"`, `POST "/{id}/held"`: Manager.
    - `GET "/agenda-defaults"`: returns `MeetingTexts.DefaultAgenda`.
  - `MeetingTexts.DefaultAgenda` (ordinary meeting):
    1. Açılış ve yoklama
    2. Toplantı başkanlık divanının seçimi
    3. Yönetici faaliyet raporunun okunması ve görüşülmesi
    4. Denetim raporunun okunması ve görüşülmesi
    5. Yöneticinin ibrası
    6. Denetçinin ibrası
    7. Yeni dönem işletme projesinin görüşülmesi ve karara bağlanması
    8. Yönetici ve denetçi seçimi
    9. Dilek ve temenniler
    10. Kapanış

- [ ] **Step 1: Write the failing integration tests.** Use the `DebtorFilesTests` helper style (`host.SetupAsync`, a `Site` record, a `Json` helper).

```csharp
[Fact] public async Task Create_ThenGet_ReturnsAgendaInOrder()      // 3 items posted -> Agenda orders 1,2,3; Status Draft; ShowLandShare false
[Fact] public async Task Board_CanRead_ButNotCreate()                // BoardMember client: GET 200, POST 403
[Fact] public async Task Resident_CannotListManagerEndpoints()       // ResidentOwner client: GET list 403
[Fact] public async Task Delete_OnlyWhileDraft()                     // after status Called -> 400 code "Meeting.NotDraft"
```

- [ ] **Step 2:** Run `dotnet test tests/Integration/SiteManagement.IntegrationTests --filter "FullyQualifiedName~GeneralMeeting"`. Expected: FAIL (404 or compile error).
- [ ] **Step 3:**
  - Implement the contracts, the operations and the endpoints.
  - Register with `builder.Services.AddScoped<SiteManagement.Infrastructure.GeneralMeetings.GeneralMeetingOperations>();` and `app.MapGeneralMeetingEndpoints();` in `Program.cs`.
  - To give a test client a role, add a `PropertyMembership` row directly through `host.NewDb()`.
- [ ] **Step 4:** Run the same command. Expected: 4 passed.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul kaydı ve gündem`.

### Task 4: Attendance, votes and decisions

**Files:**
- Modify: `GeneralMeetingContracts.cs`, `GeneralMeetingOperations.cs`, `GeneralMeetingEndpoints.cs`
- Test: `GeneralMeetingTests.cs`

**Interfaces:**
- Consumes: `MeetingMath.Roster`, `MeetingMath.Quorum`, `MeetingMath.Result`.
- Produces:
  - Contracts:
    - `record AttendeeDto(Guid Id, Guid UnitId, string Block, string UnitNumber, string OwnerNames, decimal? LandShare, Presence Presence, string? ProxyName)`
    - `record AttendanceDto(IReadOnlyList<AttendeeDto> Rows, Quorum Quorum, bool ShowLandShare, bool Marked)`
    - `record SetPresenceRequest(IReadOnlyList<PresenceItem> Items)` with `record PresenceItem(Guid AttendeeId, Presence Presence, string? ProxyName)`
    - `record SaveDecisionRequest(string? DecisionText, int? Yes, int? No, int? Abstain, IReadOnlyList<VoteItem>? Votes)` with `record VoteItem(Guid AttendeeId, VoteChoice Choice)`
    - `record DecisionDto(AgendaItemDto Item, ItemResult Result, IReadOnlyList<string> NoNames, IReadOnlyList<string> AbstainNames)`
  - Operations and endpoints:
    - `GetAttendanceAsync`, `GET "/{id}/attendance"`: creates attendee rows from `Roster` on the first call and snapshots names and shares (Oversight).
    - `SetPresenceAsync`, `PUT "/{id}/attendance"` (Manager).
    - `GetDecisionsAsync`, `GET "/{id}/decisions"` (Oversight).
    - `SaveDecisionAsync(Guid propertyId, Guid id, Guid itemId, SaveDecisionRequest, CancellationToken)`, `PUT "/{id}/decisions/{itemId}"` (Manager).
  - `Marked` is true when any row is not `Absent`.
  - Vote mode rule (Review Focus 5):
    - When `Marked`, the item is `PerPerson`. Present rows default to `Yes`; stored votes override the default.
    - When not marked, the item is `Totals` and the typed totals are used.
  - `PerPerson` saves the computed counts back into `YesCount`, `NoCount` and `AbstainCount`.
  - `NoNames` and `AbstainNames` are the attendees' `OwnerNames`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Attendance_FirstOpen_SnapshotsOwnersWithoutCommonArea() // 3 units, one CommonArea -> 2 rows, all Absent, Marked false
[Fact] public async Task VoteMode_FollowsAttendance()                 // totals 4/1/0 saved; mark 2 present -> item PerPerson, Yes 2 No 0; clear -> Totals 4/1/0
[Fact] public async Task PerPerson_NoVote_IsNamed()                   // 2 present, one No -> Result Yes1 No1 Accepted false, NoNames ["…"]
[Fact] public async Task Decisions_WorkWithoutAttendance()            // never open attendance; save totals 7/2/1 -> Accepted true
```

- [ ] **Step 2:** Run the filtered integration tests. Expected: 4 new tests fail.
- [ ] **Step 3:** Implement as specified above.
- [ ] **Step 4:** Run the same command. Expected: all GeneralMeeting tests pass.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul katılım ve oylama`.

### Task 5: The five PDFs

**Files:**
- Create: `SiteManagement.Infrastructure/GeneralMeetings/GeneralMeetingPdf.cs`
- Modify: `GeneralMeetingOperations.cs`, `GeneralMeetingEndpoints.cs`
- Test: `GeneralMeetingTests.cs`

**Interfaces:**
- Consumes: Task 3 and 4 data; `MeetingRecipient` and `MeetingDelivery` (Task 6 fills them; the PDFs must work when they are empty).
- Produces:
  - Pack records, built by the operations, so tests can check content without parsing a PDF:
    - `record CallPack(string SiteName, string? Address, MeetingDto Meeting, string ManagerName)`
    - `record DeliveryRow(int No, string Block, string UnitNumber, string OwnerNames, string Platform, string? DeliveredOn, string? ReceivedBy)`, where `Platform` is "✓ dd.MM" or "Ulaşılamadı" or "—".
    - `record HazirunRow(int No, string Block, string UnitNumber, string OwnerNames, decimal? LandShare, string? ProxyName)`
    - `record MinutesPack(string SiteName, MeetingDto Meeting, AttendanceDto Attendance, IReadOnlyList<DecisionDto> Decisions, IReadOnlyList<HazirunRow> Signers)`
  - Static builders: `GeneralMeetingPdf.Call(CallPack)`, `.DeliveryList(string siteName, MeetingDto, IReadOnlyList<DeliveryRow>)`, `.Hazirun(string siteName, MeetingDto, IReadOnlyList<HazirunRow>, bool showLandShare)`, `.Proxy(string siteName, MeetingDto, HazirunRow? unit)`, `.Minutes(MinutesPack)`. Each returns `byte[]`.
  - Pack methods in operations: `DeliveryRowsAsync`, `HazirunRowsAsync`, `MinutesPackAsync`. The `Signers` rule:
    - When attendance is marked: present and proxy rows only.
    - When not marked: every roster row.
  - Endpoints (Oversight): `GET "/{id}/pdf/call"`, `"/{id}/pdf/delivery"`, `"/{id}/pdf/hazirun"`, `"/{id}/pdf/proxy?unitId="`, `"/{id}/pdf/minutes"`. Each returns `application/pdf` with Turkish file names such as `genel-kurul-cagri.pdf`.
  - Layout:
    - Delivery list: copy `yerel-belgeler/Bulvar1071-genel-kurul-cagri-teslim-listesi.pdf` (header, statement sentence, 11 mm rows, repeating table header, "Tebliğ eden (Yönetici)" block) and add the "Platformdan" column.
    - Legal sentences come from `MeetingTexts`.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Minutes_WithPartialAttendance_SignsOnlyPresent() // 3 owners, 1 present 1 proxy -> Signers.Count 2
[Fact] public async Task Minutes_WithoutAttendance_SignsEveryOwner()    // Signers.Count == roster count
[Fact] public async Task Hazirun_NoLandShares_HasNoShareValues()       // all HazirunRow.LandShare null
[Fact] public async Task AllPdfs_ReturnPdfBytes()                       // each endpoint 200, content-type application/pdf, body starts "%PDF"
```

- [ ] **Step 2:** Run the filtered tests. Expected: the 4 new tests fail.
- [ ] **Step 3:** Implement the packs, the PDFs and the endpoints.
- [ ] **Step 4:** Run the filtered tests. Expected: all pass. Then write the five PDFs from one test site to the scratchpad and look at each page image: Turkish characters render, no clipped columns, the share column is absent when there are no shares.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul belgeleri (PDF)`.

### Task 6: Send the call, hand deliveries and the public link

**Files:**
- Modify: `SiteManagement.Infrastructure/Notifications/NotificationOperations.cs`, `GeneralMeetingOperations.cs`, `GeneralMeetingEndpoints.cs`, `GeneralMeetingContracts.cs`
- Test: `GeneralMeetingTests.cs`, plus the existing `NotificationTests.cs` (must still pass)

**Interfaces:**
- Consumes: `NotificationOperations.NotifyAsync`, `HashToken`, `SmsAllowed`, `SmsKinds.Broadcast`.
- Produces:
  - `NotificationRequest` gains `IReadOnlyDictionary<Guid, string>? ContactLinks = null`, keyed by occupancy id with a web path value. When it is set, `ContactAsync`:
    - uses `WebBase + ContactLinks[person.Id]` instead of `NewPaymentLink`;
    - uses the button text "Çağrıyı gör".
    - Default behaviour is unchanged when it is null.
  - Contracts:
    - `record SendCallRequest(bool IncludeTenants, bool Push, bool Email, bool Sms, bool OnlyNew)`
    - `record SendCallResult(int App, int Email, int Sms, int Skipped)`
    - `record RecipientDto(Guid UnitId, string Block, string UnitNumber, string Name, string Role, string Channels, string? SkipReason, DateTimeOffset SentAtUtc)`
    - `record SaveDeliveryRequest(Guid UnitId, DateOnly? DeliveredOn, string? ReceivedBy)`
  - `SendCallAsync(Guid propertyId, Guid id, Guid userId, SendCallRequest, CancellationToken)`:
    - Recipients are the active owner occupancies of non-common units, plus tenants if `IncludeTenants`.
    - `OnlyNew` skips occupancies that already have a non-skipped recipient row (Review Focus 2).
    - `NoContact` people get a row with `SkipReason = "no-contact"`. Contacts with no e-mail or phone get `"no-address"`.
    - Account holders: `NotifyAsync` with `Mandatory = true`, `Category = NotificationCategories.Announcement`, `Link = "/genel-kurul/{id}"`.
    - Contacts: a 12-character token (same alphabet as `NewPaymentLink`). Store its hash; `TokenExpiresAtUtc = (SecondAt ?? FirstAt) + 3 months`. Link `"/gk/{token}"`. SMS kind `SmsKinds.Broadcast` when `Sms`.
    - Sets `Status = Called` and `CalledAtUtc` on the first send.
    - Message title: `"Genel kurul çağrısı"`. Body: `"{Kind} genel kurul {FirstAt:dd.MM.yyyy HH:mm}, {FirstPlace}."`, plus the second meeting line when it is set.
  - Endpoints:
    - `POST "/{id}/send"` (Manager).
    - `GET "/{id}/recipients"` (Oversight).
    - `PUT "/{id}/deliveries"` (Manager): upsert by unit. Both fields null deletes the row.
    - Public, in a new group `/api/site-management/v1/public/meeting-call`, `AllowAnonymous`:
      - `GET "/{token}"` returns `record PublicCallDto(string SiteName, MeetingKind Kind, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt, string? SecondPlace, IReadOnlyList<string> Agenda)`.
      - `GET "/{token}/pdf"` returns the call PDF.
      - An unknown or expired token gives 404 `{ code: "MeetingCall.NotFound", message: "Bağlantı geçersiz ya da süresi dolmuş. Site yönetimine başvurabilirsiniz." }`.
  - Delivery list `Platform` column: "✓ dd.MM" from the earliest non-skipped recipient row of that unit's owner; "Ulaşılamadı" when only skipped rows exist.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Send_OwnersOnlyByDefault_TenantsWhenAsked()      // 1 owner 1 tenant -> recipients 1; with IncludeTenants -> +1 tenant row
[Fact] public async Task Send_IgnoresMutedAnnouncements()                 // owner with account mutes "duyuru" push -> still notified (FakePublisher captures)
[Fact] public async Task Send_NoContactOwner_IsSkippedAndShownOnList()    // SkipReason "no-contact"; DeliveryRow.Platform "Ulaşılamadı"
[Fact] public async Task Resend_AfterOwnerChange_ReachesOnlyTheNewOwner() // send, change owner via existing resident-change endpoint, send OnlyNew -> 1 new row
[Fact] public async Task PublicCall_TokenOpensCall_NoContactData()       // GET public -> 200, JSON has no "phone"/"email"; /pdf starts %PDF
[Fact] public async Task PublicCall_ExpiredToken_IsNotFound()            // set TokenExpiresAtUtc in the past -> 404 MeetingCall.NotFound
[Fact] public async Task Sending_IsOptional_DeliveryListStillPrints()    // no send -> /pdf/delivery 200, every Platform "—"
```

- [ ] **Step 2:** Run the filtered tests. Expected: the 7 new tests fail.
- [ ] **Step 3:** Implement as specified above. Then run `--filter "FullyQualifiedName~Notification"`. Expected: the existing notification tests still pass.
- [ ] **Step 4:** Run the filtered GeneralMeeting tests. Expected: all pass.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul çağrısının gönderimi ve teslim kaydı`.

### Task 7: Publish decisions and the resident view

**Files:**
- Modify: `SiteManagement.Application/Phase3Contracts.cs` (`AnnouncementDto` gets a trailing `Guid? GeneralMeetingId = null`), `SiteManagement.Infrastructure/SiteManagementPhase3Operations.cs` (both `new AnnouncementDto(...)` sites), `GeneralMeetingOperations.cs`, `GeneralMeetingEndpoints.cs`
- Test: `GeneralMeetingTests.cs`

**Interfaces:**
- Produces:
  - `PublishAsync(Guid propertyId, Guid id, Guid userId, CancellationToken)`, `POST "/{id}/publish"` (Manager):
    - Creates or updates the one `Announcement` with this `GeneralMeetingId` and stores `PublishedAnnouncementId`.
    - Sets `Status = Closed`.
    - Title: `"{FirstAt:dd.MM.yyyy} genel kurul kararları"`.
    - Content: per item, `"{Order}. {Title}: {Kabul edildi|Kabul edilmedi} ({Yes} kabul, {No} ret, {Abstain} çekimser)"` plus the decision text. No names, no contact data.
  - `record ResidentMeetingDto(Guid Id, MeetingKind Kind, string Title, DateTimeOffset FirstAt, string FirstPlace, DateTimeOffset? SecondAt, string? SecondPlace, IReadOnlyList<string> Agenda, bool DecisionsPublished)`
  - Resident endpoints (AnyMember):
    - `GET "/{id}/resident"`: 404 when `Status == Draft`.
    - `GET "/{id}/resident/pdf/call"`.
    - `GET "/{id}/resident/pdf/minutes"`: only when published.

- [ ] **Step 1: Write the failing tests:**

```csharp
[Fact] public async Task Publish_Twice_KeepsOneAnnouncement()          // 2x publish -> announcements with GeneralMeetingId == id count 1
[Fact] public async Task Announcement_CarriesMeetingId()               // resident GET /announcements -> item.generalMeetingId == id
[Fact] public async Task Resident_CannotSeeDraftMeeting()              // Draft -> 404; after send -> 200
[Fact] public async Task Resident_MinutesOnlyAfterPublish()            // before publish 404, after 200 %PDF
[Fact] public async Task PublishedText_HasNoPhoneNumbers()             // owner phone "05321112233" never appears in announcement content
```

- [ ] **Step 2:** Run the filtered tests. Expected: the 5 new tests fail.
- [ ] **Step 3:** Implement as specified above.
- [ ] **Step 4:** Run the whole site-management integration suite (no filter on `GeneralMeeting`) to catch `AnnouncementDto` regressions. Expected: all pass.
- [ ] **Step 5:** Commit: `feat(site-takip): genel kurul kararlarının yayını`.

### Task 8: Web — manager pages

**Files:**
- Modify: `clients/site-management/src/app/core/api.service.ts` and the models it imports, `app.routes.ts`, `layout/nav.ts`
- Create: `features/meetings/meetings.page.ts`, `features/meetings/meeting.page.ts`

**Interfaces:**
- Consumes: the Task 3–7 endpoints.
- Produces:
  - Routes:
    - `panel/yonetim/genel-kurul` → `MeetingsPage`
    - `panel/yonetim/genel-kurul/:id` → `MeetingPage`
    - Both are guarded with `OVERSIGHT`.
  - Nav item `{ label: 'Genel kurul', icon: 'landmark', link: '/panel/yonetim/genel-kurul', roles: OVERSIGHT }`, in the same group as "Giderler". Add the link to the auditor allow-list in `panel-layout.component.ts`.
  - API methods: `meetings()`, `meeting(id)`, `createMeeting(body)`, `updateMeeting(id, body)`, `deleteMeeting(id)`, `meetingAgendaDefaults()`, `sendMeetingCall(id, body)`, `meetingRecipients(id)`, `saveMeetingDelivery(id, body)`, `meetingAttendance(id)`, `setMeetingAttendance(id, body)`, `meetingDecisions(id)`, `saveMeetingDecision(id, itemId, body)`, `setMeetingHeld(id, body)`, `publishMeeting(id)`, `meetingPdfUrl(id, kind: 'call'|'delivery'|'hazirun'|'proxy'|'minutes', unitId?)`.
  - `MeetingPage` tabs use the `.segmented` + `signal<Tab>` pattern from `payables.page.ts`. The tabs are 'Bilgiler ve gündem', 'Çağrı', 'Toplantı', 'Kararlar' and 'Tutanak'. Write controls are hidden unless `session.has(R.Manager)`.
  - Screen rules:
    - **Bilgiler ve gündem:** A yellow notice when `DaysUntilFirst < 15`: "Toplantıya 15 günden az kaldı."
    - **Çağrı:** The send dialog has checkboxes (Kiracılara da gönder, Bildirim, E-posta, SMS). "Yalnızca yeni maliklere" appears after the first send.
    - **Toplantı:**
      - Quorum line: "Toplantı yeter sayısı: kişi ✓/✗" + (share shown) " · arsa payı ✓/✗".
      - When `UnitsMissingShare > 0`: "{n} dairenin arsa payı eksik".
      - When `HeldSession == Second`: "İkinci toplantıda yeter sayı aranmaz."
      - When no shares are entered: "Arsa payları girilmediği için yalnızca kişi sayısı hesaplanıyor."
    - **Kararlar:** per-person rows with Kabul / Ret / Çekimser buttons when marked, otherwise three number inputs.

- [ ] **Step 1:** Add the API methods and models.
- [ ] **Step 2:** Add the routes, the nav item and both pages.
- [ ] **Step 3:** Run `npm run build` in `clients/site-management`. Expected: success, no new warnings.
- [ ] **Step 4:** Start the dev server against a local API with a seeded test site and walk the whole flow in the built-in browser at desktop and 375px width:
  - create a meeting;
  - download each PDF;
  - send with only e-mail;
  - mark two present;
  - vote one "Ret";
  - publish.

  Expected: no console errors, every PDF downloads, and the quorum line updates without a reload.
- [ ] **Step 5:** Commit: `feat(site-takip-web): genel kurul ekranları`.

### Task 9: Web — resident view and public call page

**Files:**
- Create: `features/meetings/meeting-resident.page.ts`, `features/public/meeting-call.page.ts`
- Modify: `app.routes.ts`, the community announcements page (the component behind the "Duyurular" route)

**Interfaces:**
- Produces:
  - Route `panel/genel-kurul/:id` → `MeetingResidentPage` (any member). It shows date, place, agenda, "Çağrı yazısını indir", and "Tutanağı indir" when `decisionsPublished`.
  - Public route `gk/:token` → `MeetingCallPage`, next to `o/:token`. It calls `/public/meeting-call/{token}` and offers the PDF. On 404 it shows the server message.
  - Announcement card: when `generalMeetingId` is set, add a link "Toplantı ayrıntıları" → `/panel/genel-kurul/{id}`.

- [ ] **Step 1:** Implement the pages and the link.
- [ ] **Step 2:** Run `npm run build`. Expected: success.
- [ ] **Step 3:** In the browser, open a resident session and a `/gk/{token}` URL taken from the test database. Expected: the page loads without login, the PDF downloads, and an invalid token shows the Turkish message.
- [ ] **Step 4:** Commit: `feat(site-takip-web): sakinler için genel kurul görünümü`.

### Task 10: Mobile

**Files:**
- Create: `clients/site-management-mobile/lib/features/meetings/meeting_screens.dart`, `lib/features/meetings/meeting_logic.dart`
- Modify: `lib/app/router.dart`, `lib/app/shell.dart`, `lib/features/resident/resident_screens.dart`
- Test: `test/meetings_test.dart`

**Interfaces:**
- Consumes: the same endpoints, through `api.get(api.p(...))` and `api.bytes(...)`; `shareFile(context, bytes, fileName)` from `ui/kit.dart`; `CachedLoader`.
- Produces:
  - Routes:
    - `/genel-kurul` (list) and `/genel-kurul/:id` (manager detail). Add `'/genel-kurul'` to the `board` prefix list in `redirectFor`; write actions check `s.isManager` in the screen.
    - `/genel-kurul-sakin/:id` (resident detail), open to everyone.
  - More menu: `MoreItem('Genel kurul', Icons.account_balance_rounded, '/genel-kurul')` in the `s.isBoard` "Yönetim" group, and `'/genel-kurul'` added to `builtRoutes`.
  - `meeting_logic.dart`:
    - `String quorumLine(Map<String, dynamic> quorum)` returns the same Turkish quorum line as the web.
    - `Map<String, String> defaultVotes(List<dynamic> rows)` maps every present attendee to `'Yes'`.
  - Manager detail sections:
    - **Belgeler:** share buttons for the five PDFs (`genel-kurul-cagri.pdf`, `teslim-listesi.pdf`, `hazirun-cetveli.pdf`, `vekaletname.pdf`, `tutanak.pdf`).
    - **Katılım:** a toggle per unit (Yok / Geldi / Vekil) plus a proxy name field.
    - **Oylama:** per-person choice chips when marked, otherwise three number fields.
  - Creating meetings and editing the agenda stay web-only.
  - Resident announcements card: a "Toplantı ayrıntıları" button when `generalMeetingId` is not null.

- [ ] **Step 1: Write the failing tests** in `test/meetings_test.dart`:

```dart
test('quorum line hides land share when none is entered', () {
  expect(quorumLine({'people': 1, 'peopleTotal': 2, 'peopleMet': false, 'share': null, 'shareMet': null}),
      'Toplantı yeter sayısı: kişi ✗');
});
test('quorum line shows land share when entered', () {
  expect(quorumLine({'people': 2, 'peopleTotal': 3, 'peopleMet': true, 'share': 60, 'shareTotal': 100, 'shareMet': true}),
      'Toplantı yeter sayısı: kişi ✓ · arsa payı ✓');
});
test('only present attendees get a default yes', () {
  expect(defaultVotes([{'id': 'a', 'presence': 1}, {'id': 'b', 'presence': 0}, {'id': 'c', 'presence': 2}]), {'a': 'Yes', 'c': 'Yes'});
});
test('board can open the meeting list, residents cannot', () { /* redirectFor('/genel-kurul', board) == null; resident -> '/' */ });
```

- [ ] **Step 2:** Run `flutter test test/meetings_test.dart`. Expected: FAIL.
- [ ] **Step 3:** Implement the logic, the screens, the routes, the menu item and the announcement button.
- [ ] **Step 4:** Run `flutter analyze` (expected: 0 errors or warnings) and `flutter test` (expected: all pass).
- [ ] **Step 5:** Commit: `feat(site-takip-mobil): genel kurul ekranları`.

### Task 11: Whole-branch verification

- [ ] **Step 1:** Build and test the server:
  - `dotnet build services/site-management-service/SiteManagement.API`
  - the unit suite filtered as in Global Constraints
  - the full site-management integration suite.

  Expected: all green.
- [ ] **Step 2:** Build and check the clients: `npm run build` (web), and `flutter analyze` and `flutter test` (mobile). Expected: green.
- [ ] **Step 3:** Run one end-to-end pass on a local stack with a seeded site of 5 units: 1 common area, 1 co-owned, 1 no-contact owner, no land shares.
  - Create the meeting, download all PDFs, send, mark attendance and vote, publish.
  - Read the resident view and `/gk/{token}`.
  - Check each Review Focus line by hand.
- [ ] **Step 4:** Report to the user:
  - the legal-wording reminder (§9);
  - deployment is a separate step that needs their approval (`site-management-service`, `site-management-web`, then a new APK).
