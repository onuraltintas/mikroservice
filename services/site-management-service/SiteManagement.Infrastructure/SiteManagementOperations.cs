using Microsoft.EntityFrameworkCore;
using SiteManagement.Application;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure;

public interface ISiteManagementOperations
{
    Task<IReadOnlyList<AdminCmsSectionDto>> GetAllCmsSectionsAsync(CancellationToken ct);
    Task<AdminCmsSectionDto> UpsertCmsSectionAsync(UpsertCmsSectionRequest req, Guid actorUserId, CancellationToken ct);
    Task<ContactInquiryDto> CreateInquiryAsync(CreateContactInquiryRequest req, CancellationToken ct);
    Task<IReadOnlyList<ContactInquiryDto>> GetInquiriesAsync(CancellationToken ct);
    Task<bool> MarkInquiryReviewedAsync(Guid inquiryId, CancellationToken ct);

    Task<IReadOnlyList<AdminPropertyListItemDto>> GetAllPropertiesForAdminAsync(CancellationToken ct);
    Task<AdminPropertyListItemDto?> UpdateAdminPropertyPlanAsync(Guid propertyId, UpdateAdminPropertyPlanRequest req, Guid adminUserId, CancellationToken ct);

    Task<PropertyStructureDto> SetupPropertyAsync(PropertySetupRequest req, Guid actorUserId, CancellationToken ct);
    Task<IReadOnlyList<PropertySummaryDto>> GetUserPropertiesAsync(Guid userId, bool isSystemAdmin, CancellationToken ct);
    Task<PropertyStructureDto?> GetPropertyStructureAsync(Guid propertyId, CancellationToken ct);
    Task<BlockDto?> AddBlockAsync(Guid propertyId, CreateBlockRequest req, Guid actorUserId, CancellationToken ct);
    Task<UnitDto?> AddUnitAsync(Guid propertyId, CreateUnitRequest req, Guid actorUserId, CancellationToken ct);
    Task<TransferOccupancyResult?> TransferOccupancyAsync(Guid propertyId, Guid unitId, TransferOccupancyRequest req, Guid actorUserId, CancellationToken ct);
    Task<TransferOccupancyResult?> EndOccupancyAsync(Guid propertyId, Guid occupancyId, EndOccupancyRequest req, Guid actorUserId, CancellationToken ct);
    Task<OccupancyUpdateResult> UpdateOccupancyAsync(Guid propertyId, Guid occupancyId, UpdateOccupancyRequest req, Guid actorUserId, CancellationToken ct);
    Task<BulkUnitImportResult> BulkImportUnitsAsync(Guid propertyId, IReadOnlyList<BulkUnitImportRow> rows, Guid actorUserId, CancellationToken ct);
    Task<UnitUpdateResult> UpdateUnitAsync(Guid propertyId, Guid unitId, UpdateUnitRequest req, Guid actorUserId, CancellationToken ct);
    Task<StructureDeleteResult> DeleteUnitAsync(Guid propertyId, Guid unitId, Guid actorUserId, CancellationToken ct);
    Task<StructureDeleteResult> DeleteOccupancyAsync(Guid propertyId, Guid occupancyId, Guid actorUserId, CancellationToken ct);
    Task<StructureDeleteResult> DeleteBlockAsync(Guid propertyId, Guid blockId, Guid actorUserId, CancellationToken ct);
}

public sealed class SiteManagementOperations(SiteManagementDbContext db, TimeProvider timeProvider) : ISiteManagementOperations
{
    private const string InUseMessage =
        "Bu kayda bağlı borç, ödeme, üyelik ya da başka bir işlem var; silinemez. Yalnız yeni eklenmiş ve üzerinde işlem olmayan kayıtlar silinebilir.";

    /// <summary>
    /// 14.12.2026: corrects a unit entered with a wrong number, floor, area or land share. Charges already written keep their
    /// amounts; a new area or land share is used from the next charge run on. The number stays unique within its block.
    /// </summary>
    public async Task<UnitUpdateResult> UpdateUnitAsync(Guid propertyId, Guid unitId, UpdateUnitRequest req, Guid actorUserId, CancellationToken ct)
    {
        var unit = await db.Units.Include(x => x.Block).FirstOrDefaultAsync(x => x.Id == unitId && x.PropertyId == propertyId, ct);
        if (unit is null) return new UnitUpdateResult(null);
        var block = unit.BlockId == req.BlockId ? unit.Block
            : await db.Blocks.FirstOrDefaultAsync(x => x.Id == req.BlockId && x.PropertyId == propertyId, ct);
        if (block is null) return new UnitUpdateResult(null, "Unit.BlockNotFound", "Seçilen blok bu sitede yok.");

        var number = req.UnitNumber.Trim();
        var lowered = number.ToLower();
        if (await db.Units.AnyAsync(x => x.BlockId == block.Id && x.Id != unitId && x.UnitNumber.ToLower() == lowered, ct))
            return new UnitUpdateResult(null, "Unit.Duplicate", $"{block.Name} içinde {number} numaralı başka bir daire var.");

        var before = new { unit.BlockId, unit.UnitNumber, unit.FloorNumber, unit.UnitType, unit.AreaSquareMeters, unit.LandShareRatio };
        unit.BlockId = block.Id;
        unit.UnitNumber = number;
        unit.FloorNumber = req.FloorNumber;
        unit.UnitType = req.UnitType;
        unit.AreaSquareMeters = req.AreaSquareMeters;
        unit.LandShareRatio = req.LandShareRatio;
        var after = new { unit.BlockId, unit.UnitNumber, unit.FloorNumber, unit.UnitType, unit.AreaSquareMeters, unit.LandShareRatio };
        if (!before.Equals(after))
        {
            Audit(propertyId, actorUserId, "UnitUpdated", nameof(Unit), unitId, new { Before = before, After = after });
            await db.SaveChangesAsync(ct);
        }

        var occupancies = await db.UnitOccupancies.AsNoTracking().Where(x => x.UnitId == unitId && x.IsActive)
            .Select(o => new UnitOccupancyDto(o.Id, o.Role, o.FullName, o.PhoneNumber, o.Email, o.StartDate, o.EndDate, o.IsActive))
            .ToListAsync(ct);
        return new UnitUpdateResult(new UnitDto(unit.Id, block.Id, block.Name, unit.UnitNumber, unit.FloorNumber, unit.UnitType,
            unit.AreaSquareMeters, unit.LandShareRatio, unit.IsActive, occupancies));
    }

    public async Task<StructureDeleteResult> DeleteUnitAsync(Guid propertyId, Guid unitId, Guid actorUserId, CancellationToken ct)
    {
        var unit = await db.Units.FirstOrDefaultAsync(x => x.Id == unitId && x.PropertyId == propertyId, ct);
        if (unit is null) return StructureDeleteResult.NotFound;
        var occupancies = await db.UnitOccupancies.Where(x => x.UnitId == unitId).ToListAsync(ct);
        if (occupancies.Any(x => x.IdentityUserId != null))
            return StructureDeleteResult.Blocked("Unit.HasAccount", "Bu dairede uygulama hesabı bağlı bir sakin var; daire silinemez.");
        if (await StructureReferences.AnyAsync(db, [unitId], [.. occupancies.Select(x => x.Id)], ct))
            return StructureDeleteResult.Blocked("Unit.InUse", InUseMessage);

        var occIds = occupancies.Select(o => o.Id).ToList();
        db.MessageLogs.RemoveRange(await db.MessageLogs.Where(m => m.UnitId == unitId || (m.OccupancyId != null && occIds.Contains(m.OccupancyId.Value))).ToListAsync(ct));
        db.PaymentLinks.RemoveRange(await db.PaymentLinks.Where(l => occIds.Contains(l.OccupancyId)).ToListAsync(ct));
        db.UnitOccupancies.RemoveRange(occupancies);
        db.Units.Remove(unit);
        Audit(propertyId, actorUserId, "UnitDeleted", nameof(Unit), unitId, new { unit.BlockId, unit.UnitNumber, Occupancies = occupancies.Count });
        await db.SaveChangesAsync(ct);
        return StructureDeleteResult.Deleted;
    }

    public async Task<StructureDeleteResult> DeleteOccupancyAsync(Guid propertyId, Guid occupancyId, Guid actorUserId, CancellationToken ct)
    {
        var occupancy = await db.UnitOccupancies.FirstOrDefaultAsync(x => x.Id == occupancyId && x.PropertyId == propertyId, ct);
        if (occupancy is null) return StructureDeleteResult.NotFound;
        if (occupancy.IdentityUserId != null)
            return StructureDeleteResult.Blocked("Occupancy.HasAccount", "Bu sakinin uygulama hesabı daireye bağlı; kayıt silinemez. Sakin değiştiyse \"Sakin değişikliği\" ile yeni kişiyi girin.");
        if (await StructureReferences.AnyAsync(db, [], [occupancyId], ct))
            return StructureDeleteResult.Blocked("Occupancy.InUse", InUseMessage);

        db.MessageLogs.RemoveRange(await db.MessageLogs.Where(m => m.OccupancyId == occupancyId).ToListAsync(ct));
        db.PaymentLinks.RemoveRange(await db.PaymentLinks.Where(l => l.OccupancyId == occupancyId).ToListAsync(ct));
        db.UnitOccupancies.Remove(occupancy);
        Audit(propertyId, actorUserId, "UnitOccupancyDeleted", nameof(UnitOccupancy), occupancyId, new { occupancy.UnitId, occupancy.Role });
        await db.SaveChangesAsync(ct);
        return StructureDeleteResult.Deleted;
    }

    public async Task<StructureDeleteResult> DeleteBlockAsync(Guid propertyId, Guid blockId, Guid actorUserId, CancellationToken ct)
    {
        var block = await db.Blocks.FirstOrDefaultAsync(x => x.Id == blockId && x.PropertyId == propertyId, ct);
        if (block is null) return StructureDeleteResult.NotFound;
        if (await db.Units.AnyAsync(x => x.BlockId == blockId, ct))
            return StructureDeleteResult.Blocked("Block.HasUnits", "Blokta daire var; önce daireleri silin.");
        if (!await db.Blocks.AnyAsync(x => x.PropertyId == propertyId && x.Id != blockId, ct))
            return StructureDeleteResult.Blocked("Block.Last", "Sitenin son bloğu silinemez.");

        db.Blocks.Remove(block);
        Audit(propertyId, actorUserId, "BlockDeleted", nameof(Block), blockId, new { block.Name });
        await db.SaveChangesAsync(ct);
        return StructureDeleteResult.Deleted;
    }

    private void Audit(Guid propertyId, Guid actorUserId, string action, string entityType, Guid entityId, object details) =>
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId.ToString(),
            DetailsJson = System.Text.Json.JsonSerializer.Serialize(details),
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

    public async Task<IReadOnlyList<AdminCmsSectionDto>> GetAllCmsSectionsAsync(CancellationToken ct)
    {
        return await db.CmsPageContents
            .AsNoTracking()
            .OrderBy(x => x.DisplayOrder)
            .ThenBy(x => x.SectionKey)
            .Select(x => new AdminCmsSectionDto(
                x.Id, x.SectionKey, x.Title, x.Subtitle, x.PayloadJson, x.IsPublished, x.DisplayOrder, x.UpdatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<AdminCmsSectionDto> UpsertCmsSectionAsync(UpsertCmsSectionRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var key = req.SectionKey.Trim().ToLowerInvariant();
        var existing = await db.CmsPageContents.FirstOrDefaultAsync(x => x.SectionKey == key, ct);
        if (existing is null)
        {
            existing = new CmsPageContent
            {
                Id = Guid.NewGuid(),
                SectionKey = key,
                Title = req.Title.Trim(),
                Subtitle = req.Subtitle?.Trim(),
                PayloadJson = string.IsNullOrWhiteSpace(req.PayloadJson) ? "{}" : req.PayloadJson,
                IsPublished = req.IsPublished,
                DisplayOrder = req.DisplayOrder,
                UpdatedAtUtc = now
            };
            db.CmsPageContents.Add(existing);
        }
        else
        {
            existing.Title = req.Title.Trim();
            existing.Subtitle = req.Subtitle?.Trim();
            existing.PayloadJson = string.IsNullOrWhiteSpace(req.PayloadJson) ? "{}" : req.PayloadJson;
            existing.IsPublished = req.IsPublished;
            existing.DisplayOrder = req.DisplayOrder;
            existing.UpdatedAtUtc = now;
        }

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            ActorUserId = actorUserId,
            Action = "CmsSectionUpserted",
            EntityType = nameof(CmsPageContent),
            EntityId = existing.SectionKey,
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new AdminCmsSectionDto(existing.Id, existing.SectionKey, existing.Title, existing.Subtitle, existing.PayloadJson, existing.IsPublished, existing.DisplayOrder, existing.UpdatedAtUtc);
    }

    public async Task<ContactInquiryDto> CreateInquiryAsync(CreateContactInquiryRequest req, CancellationToken ct)
    {
        var entity = new ContactInquiry
        {
            Id = Guid.NewGuid(),
            FullName = req.FullName.Trim(),
            Email = req.Email.Trim(),
            PhoneNumber = req.PhoneNumber?.Trim(),
            PropertyName = req.PropertyName?.Trim(),
            EstimatedUnitCount = req.EstimatedUnitCount,
            Message = req.Message.Trim(),
            IsReviewed = false,
            CreatedAtUtc = timeProvider.GetUtcNow()
        };
        db.ContactInquiries.Add(entity);
        await db.SaveChangesAsync(ct);

        return new ContactInquiryDto(
            entity.Id, entity.FullName, entity.Email, entity.PhoneNumber,
            entity.PropertyName, entity.EstimatedUnitCount, entity.Message,
            entity.IsReviewed, entity.CreatedAtUtc);
    }

    public async Task<IReadOnlyList<ContactInquiryDto>> GetInquiriesAsync(CancellationToken ct)
    {
        return await db.ContactInquiries
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(200)
            .Select(x => new ContactInquiryDto(
                x.Id, x.FullName, x.Email, x.PhoneNumber, x.PropertyName,
                x.EstimatedUnitCount, x.Message, x.IsReviewed, x.CreatedAtUtc,
                x.Replies.OrderBy(r => r.SentAtUtc).Select(r => new ContactInquiryReplyDto(r.Id, r.Subject, r.Body, r.SentAtUtc)).ToList()))
            .ToListAsync(ct);
    }

    public async Task<bool> MarkInquiryReviewedAsync(Guid inquiryId, CancellationToken ct)
    {
        var item = await db.ContactInquiries.FirstOrDefaultAsync(x => x.Id == inquiryId, ct);
        if (item is null) return false;
        item.IsReviewed = true;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>yyyyMM of the current Istanbul month, the key SMS use is counted under.</summary>
    private int SmsMonth
    {
        get
        {
            var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"));
            return local.Year * 100 + local.Month;
        }
    }

    public async Task<IReadOnlyList<AdminPropertyListItemDto>> GetAllPropertiesForAdminAsync(CancellationToken ct)
    {
        var month = SmsMonth;
        return await db.Properties
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(p => new AdminPropertyListItemDto(
                p.Id,
                p.Name,
                p.PropertyType,
                p.Status,
                p.City,
                p.District,
                p.Blocks.Count,
                db.Units.Count(u => u.PropertyId == p.Id && u.IsActive),
                p.UnitCapacityLimit,
                p.PlanName,
                p.MonthlyLateFeePercent,
                p.CreatedAtUtc,
                p.TrialEndsAtUtc,
                p.PlanEndsAtUtc,
                p.BillingOwnerUserId,
                p.SmsMonthlyLimit,
                db.SmsDispatches.Count(d => d.PropertyId == p.Id && d.Month == month)))
            .ToListAsync(ct);
    }

    public async Task<AdminPropertyListItemDto?> UpdateAdminPropertyPlanAsync(
        Guid propertyId, UpdateAdminPropertyPlanRequest req, Guid adminUserId, CancellationToken ct)
    {
        var property = await db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId, ct);
        if (property is null) return null;

        var now = timeProvider.GetUtcNow();
        property.PlanName = req.PlanName?.Trim();
        property.UnitCapacityLimit = Math.Max(1, req.UnitCapacityLimit);
        property.Status = req.Status;
        property.MonthlyLateFeePercent = Math.Clamp(req.MonthlyLateFeePercent, 0m, 10m);
        property.PlanEndsAtUtc = req.PlanEndsAtUtc;
        property.TrialEndsAtUtc = req.TrialEndsAtUtc;
        property.BillingOwnerUserId = req.BillingOwnerUserId ?? property.BillingOwnerUserId;
        if (req.SmsMonthlyLimit is { } sms) property.SmsMonthlyLimit = Math.Clamp(sms, 0, 100_000);
        property.UpdatedAtUtc = now;

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            ActorUserId = adminUserId,
            Action = "AdminPropertyPlanUpdated",
            EntityType = nameof(Property),
            EntityId = property.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);

        var blockCount = await db.Blocks.CountAsync(x => x.PropertyId == property.Id, ct);
        var unitCount = await db.Units.CountAsync(x => x.PropertyId == property.Id && x.IsActive, ct);
        return new AdminPropertyListItemDto(
            property.Id, property.Name, property.PropertyType, property.Status,
            property.City, property.District, blockCount, unitCount,
            property.UnitCapacityLimit, property.PlanName, property.MonthlyLateFeePercent, property.CreatedAtUtc,
            property.TrialEndsAtUtc, property.PlanEndsAtUtc, property.BillingOwnerUserId, property.SmsMonthlyLimit,
            await db.SmsDispatches.CountAsync(d => d.PropertyId == property.Id && d.Month == SmsMonth, ct));
    }

    public async Task<PropertyStructureDto> SetupPropertyAsync(PropertySetupRequest req, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var property = new Property
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            PropertyType = req.PropertyType,
            Status = PropertyStatus.Active,
            City = req.City?.Trim(),
            District = req.District?.Trim(),
            Address = req.Address?.Trim(),
            MonthlyLateFeePercent = req.MonthlyLateFeePercent <= 0 ? 5.00m : req.MonthlyLateFeePercent,
            UnitCapacityLimit = req.PropertyType == PropertyType.Apartment ? 25 : 150,
            PlanName = req.PropertyType == PropertyType.Apartment ? "Apartman (1-25)" : "Site (26-150)",
            JoinCode = await GenerateUniqueJoinCodeAsync(req.Name, ct),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Properties.Add(property);

        db.PropertyMemberships.Add(new PropertyMembership
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            IdentityUserId = actorUserId,
            Role = PropertyRole.PropertyManager,
            IsActive = true,
            CreatedAtUtc = now
        });

        db.FinancialAccounts.Add(new FinancialAccount
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            Name = string.IsNullOrWhiteSpace(req.OpeningAccountName) ? "Ana Kasa" : req.OpeningAccountName.Trim(),
            AccountType = req.OpeningAccountType,
            BankName = string.IsNullOrWhiteSpace(req.BankName) ? Payments.PaymentChannelOperations.BankFromIban(req.Iban?.Replace(" ", "").ToUpperInvariant()) : req.BankName.Trim(),
            Iban = req.Iban?.Replace(" ", "").Trim().ToUpperInvariant(),
            // A bank account given at setup is where residents pay; the cash box is not shown to them.
            ShowToResidents = req.OpeningAccountType == AccountType.Bank && !string.IsNullOrWhiteSpace(req.Iban),
            AccountHolderName = req.OpeningAccountType == AccountType.Bank ? $"{req.Name.Trim()} Yönetimi" : null,
            Currency = "TRY",
            OpeningBalanceMinorUnits = req.OpeningBalanceMinorUnits,
            IsActive = true,
            CreatedAtUtc = now
        });

        // Tek apartman ise kullanıcı blok girmediyse otomatik varsayılan "Ana Bina" bloğu açılır
        var blockInputs = req.Blocks.Count > 0
            ? req.Blocks
            : [new SetupBlockInput("Ana Bina", 4, 2, null)];

        var isSingleApartment = req.PropertyType == PropertyType.Apartment && blockInputs.Count == 1;
        var createdBlocks = new List<Block>();

        foreach (var b in blockInputs)
        {
            var block = new Block
            {
                Id = Guid.NewGuid(),
                PropertyId = property.Id,
                Name = string.IsNullOrWhiteSpace(b.Name) ? "Ana Bina" : b.Name.Trim(),
                FloorCount = Math.Max(1, b.FloorCount),
                IsDefault = isSingleApartment,
                CreatedAtUtc = now
            };
            db.Blocks.Add(block);
            createdBlocks.Add(block);

            var seq = 1;
            var floors = Math.Max(1, b.FloorCount);
            var perFloor = Math.Clamp(b.UnitsPerFloor, 0, 50);
            for (var floor = 1; floor <= floors; floor++)
            {
                for (var idx = 1; idx <= perFloor; idx++)
                {
                    var prefix = string.IsNullOrWhiteSpace(b.UnitPrefix) ? "" : b.UnitPrefix.Trim() + "-";
                    db.Units.Add(new Unit
                    {
                        Id = Guid.NewGuid(),
                        PropertyId = property.Id,
                        BlockId = block.Id,
                        UnitNumber = $"{prefix}{seq}",
                        FloorNumber = floor,
                        UnitType = UnitType.Residential,
                        AreaSquareMeters = 0,
                        LandShareRatio = 0,
                        IsActive = true,
                        CreatedAtUtc = now
                    });
                    seq++;
                }
            }
        }

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = property.Id,
            ActorUserId = actorUserId,
            Action = "PropertySetupCompleted",
            EntityType = nameof(Property),
            EntityId = property.Id.ToString(),
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return (await GetPropertyStructureAsync(property.Id, ct))!;
    }

    public async Task<IReadOnlyList<PropertySummaryDto>> GetUserPropertiesAsync(Guid userId, bool isSystemAdmin, CancellationToken ct)
    {
        var query = isSystemAdmin
            ? db.Properties.AsNoTracking()
            : db.Properties.AsNoTracking().Where(p => p.Memberships.Any(m => m.IdentityUserId == userId && m.IsActive));

        var properties = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.PropertyType,
                p.Status,
                p.City,
                p.District,
                BlockCount = p.Blocks.Count,
                UnitCount = db.Units.Count(u => u.PropertyId == p.Id && u.IsActive),
                p.MonthlyLateFeePercent,
                Roles = p.Memberships.Where(m => m.IdentityUserId == userId && m.IsActive).Select(m => m.Role).ToList()
            })
            .ToListAsync(ct);

        return properties.Select(p => new PropertySummaryDto(
            p.Id, p.Name, p.PropertyType, p.Status, p.City, p.District,
            p.BlockCount, p.UnitCount, p.MonthlyLateFeePercent,
            p.Roles.Count > 0 ? p.Roles : (isSystemAdmin ? [PropertyRole.PropertyManager] : []))).ToList();
    }

    public async Task<PropertyStructureDto?> GetPropertyStructureAsync(Guid propertyId, CancellationToken ct)
    {
        var property = await db.Properties.AsNoTracking().FirstOrDefaultAsync(x => x.Id == propertyId, ct);
        if (property is null) return null;

        var blocks = await db.Blocks
            .AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .OrderBy(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        // Natural order (07.12.2026): "H-9" before "H-10"; done in memory because the database compares text.
        var units = (await db.Units
            .AsNoTracking()
            .Where(x => x.PropertyId == propertyId)
            .ToListAsync(ct))
            .OrderBy(x => x.FloorNumber)
            .ThenBy(x => x.UnitNumber, NaturalComparer.Instance)
            .ToList();

        var occupancies = await db.UnitOccupancies
            .AsNoTracking()
            .Where(x => x.PropertyId == propertyId && x.IsActive)
            .ToListAsync(ct);

        var occByUnit = occupancies.GroupBy(x => x.UnitId).ToDictionary(g => g.Key, g => g.ToList());
        var unitsByBlock = units.GroupBy(x => x.BlockId).ToDictionary(g => g.Key, g => g.ToList());

        var blockDtos = blocks.Select(b =>
        {
            var bUnits = unitsByBlock.GetValueOrDefault(b.Id) ?? [];
            var unitDtos = bUnits.Select(u =>
            {
                var uOccs = (occByUnit.GetValueOrDefault(u.Id) ?? [])
                    .Select(o => new UnitOccupancyDto(o.Id, o.Role, o.FullName, o.PhoneNumber, o.Email, o.StartDate, o.EndDate, o.IsActive))
                    .ToList();
                return new UnitDto(u.Id, b.Id, b.Name, u.UnitNumber, u.FloorNumber, u.UnitType, u.AreaSquareMeters, u.LandShareRatio, u.IsActive, uOccs);
            }).ToList();

            return new BlockDto(b.Id, b.Name, b.FloorCount, b.IsDefault, unitDtos);
        }).ToList();

        return new PropertyStructureDto(property.Id, property.Name, property.PropertyType, property.MonthlyLateFeePercent, property.UnitCapacityLimit, blockDtos);
    }

    public async Task<BlockDto?> AddBlockAsync(Guid propertyId, CreateBlockRequest req, Guid actorUserId, CancellationToken ct)
    {
        var exists = await db.Properties.AnyAsync(x => x.Id == propertyId, ct);
        if (!exists) return null;

        var now = timeProvider.GetUtcNow();
        var block = new Block
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            Name = req.Name.Trim(),
            FloorCount = Math.Max(1, req.FloorCount),
            IsDefault = false,
            CreatedAtUtc = now
        };
        db.Blocks.Add(block);
        await db.SaveChangesAsync(ct);

        return new BlockDto(block.Id, block.Name, block.FloorCount, block.IsDefault, []);
    }

    public async Task<UnitDto?> AddUnitAsync(Guid propertyId, CreateUnitRequest req, Guid actorUserId, CancellationToken ct)
    {
        var block = await db.Blocks.FirstOrDefaultAsync(x => x.Id == req.BlockId && x.PropertyId == propertyId, ct);
        if (block is null) return null;

        var unit = new Unit
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            BlockId = block.Id,
            UnitNumber = req.UnitNumber.Trim(),
            FloorNumber = req.FloorNumber,
            UnitType = req.UnitType,
            AreaSquareMeters = req.AreaSquareMeters,
            LandShareRatio = req.LandShareRatio,
            IsActive = true,
            CreatedAtUtc = timeProvider.GetUtcNow()
        };
        db.Units.Add(unit);
        await db.SaveChangesAsync(ct);

        return new UnitDto(unit.Id, block.Id, block.Name, unit.UnitNumber, unit.FloorNumber, unit.UnitType, unit.AreaSquareMeters, unit.LandShareRatio, unit.IsActive, []);
    }

    public async Task<TransferOccupancyResult?> TransferOccupancyAsync(
        Guid propertyId, Guid unitId, TransferOccupancyRequest req, Guid actorUserId, CancellationToken ct)
    {
        var unitExists = await db.Units.AnyAsync(x => x.Id == unitId && x.PropertyId == propertyId, ct);
        if (!unitExists) return null;

        var now = timeProvider.GetUtcNow();
        long openOfLeaving = 0;
        var previous = new List<UnitOccupancy>();
        if (req.ClosePreviousActiveOfSameRole)
        {
            previous = await db.UnitOccupancies
                .Where(x => x.PropertyId == propertyId && x.UnitId == unitId && x.Role == req.Role && x.IsActive)
                .ToListAsync(ct);

            // 14.12.2026: the debt of the person leaving stays with them; the manager says so knowingly.
            var ids = previous.Select(p => p.Id).ToList();
            openOfLeaving = ids.Count == 0 ? 0 : await db.Charges
                .Where(c => c.PropertyId == propertyId && c.UnitOccupancyId.HasValue && ids.Contains(c.UnitOccupancyId.Value)
                    && c.Status != ChargeStatus.Cancelled && c.Status != ChargeStatus.Paid)
                .SumAsync(c => c.AmountMinorUnits - c.PaidMinorUnits, ct);
            if (openOfLeaving > 0 && !req.AcknowledgeOpenDebt)
                return new TransferOccupancyResult(null, "Occupancy.OpenDebt",
                    $"{string.Join(", ", previous.Select(p => p.FullName))} adına {openOfLeaving / 100m:N2} TL ödenmemiş borç var. Bu borç onda kalır; yeni kişiye geçmez.",
                    openOfLeaving);

            // 18.12.2026: the person leaving lived there until the day before; the arrival day is the new person's.
            foreach (var oldOcc in previous)
            {
                oldOcc.IsActive = false;
                oldOcc.EndDate = req.EffectiveDate > oldOcc.StartDate ? req.EffectiveDate.AddDays(-1) : oldOcc.StartDate;
            }
        }

        var nextOcc = new UnitOccupancy
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            UnitId = unitId,
            Role = req.Role,
            FullName = req.NewFullName.Trim(),
            PhoneNumber = req.PhoneNumber?.Trim(),
            Email = req.Email?.Trim(),
            StartDate = req.EffectiveDate,
            IsActive = true,
            CreatedAtUtc = now
        };
        db.UnitOccupancies.Add(nextOcc);

        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            PropertyId = propertyId,
            ActorUserId = actorUserId,
            Action = "UnitOccupancyTransferred",
            EntityType = nameof(UnitOccupancy),
            EntityId = nextOcc.Id.ToString(),
            DetailsJson = openOfLeaving > 0
                ? System.Text.Json.JsonSerializer.Serialize(new { LeavingOccupancyIds = previous.Select(p => p.Id), OpenDebtLeftMinorUnits = openOfLeaving })
                : null,
            CreatedAtUtc = now
        });

        await db.SaveChangesAsync(ct);
        return new TransferOccupancyResult(new UnitOccupancyDto(nextOcc.Id, nextOcc.Role, nextOcc.FullName, nextOcc.PhoneNumber, nextOcc.Email,
            nextOcc.StartDate, nextOcc.EndDate, nextOcc.IsActive));
    }

    /// <summary>
    /// 18.12.2026: a tenant moves out and the flat stays empty or the owner moves in. From the next charge run on, the
    /// tenant's share goes to the owner. Their unpaid debt stays with them, which the manager acknowledges as on a change.
    /// An owner is never closed alone: a sold flat gets its new owner through the resident change.
    /// </summary>
    public async Task<TransferOccupancyResult?> EndOccupancyAsync(Guid propertyId, Guid occupancyId, EndOccupancyRequest req, Guid actorUserId, CancellationToken ct)
    {
        var occ = await db.UnitOccupancies.FirstOrDefaultAsync(x => x.Id == occupancyId && x.PropertyId == propertyId, ct);
        if (occ is null) return null;
        if (!occ.IsActive)
            return new TransferOccupancyResult(null, "Occupancy.NotActive", "Bu kişinin kaydı zaten kapalı.");
        if (occ.Role != OccupancyRole.Tenant)
            return new TransferOccupancyResult(null, "Occupancy.OwnerNeedsSuccessor",
                "Malik kaydı tek başına kapatılamaz. Daire satıldıysa \"Sakin değişikliği\" ile yeni maliki girin.");
        if (req.LastDay < occ.StartDate)
            return new TransferOccupancyResult(null, "Occupancy.EndBeforeStart",
                $"Çıkış tarihi, kiracının giriş tarihinden ({occ.StartDate:dd.MM.yyyy}) önce olamaz.");

        var open = await db.Charges
            .Where(c => c.PropertyId == propertyId && c.UnitOccupancyId == occupancyId
                && c.Status != ChargeStatus.Cancelled && c.Status != ChargeStatus.Paid)
            .SumAsync(c => c.AmountMinorUnits - c.PaidMinorUnits, ct);
        if (open > 0 && !req.AcknowledgeOpenDebt)
            return new TransferOccupancyResult(null, "Occupancy.OpenDebt",
                $"{occ.FullName} adına {open / 100m:N2} TL ödenmemiş borç var. Bu borç onda kalır; malike geçmez.", open);

        occ.IsActive = false;
        occ.EndDate = req.LastDay;
        Audit(propertyId, actorUserId, "UnitOccupancyEnded", nameof(UnitOccupancy), occupancyId,
            new { LastDay = req.LastDay, OpenDebtLeftMinorUnits = open });
        await db.SaveChangesAsync(ct);
        return new TransferOccupancyResult(new UnitOccupancyDto(occ.Id, occ.Role, occ.FullName, occ.PhoneNumber, occ.Email, occ.StartDate, occ.EndDate, occ.IsActive));
    }

    /// <summary>
    /// 14.12.2026: corrects a resident's name, phone or e-mail (a typo, a new number). Their charges carry the name they
    /// were written to, so the open and past charges of this person show the corrected name too; amounts never change.
    /// </summary>
    public async Task<OccupancyUpdateResult> UpdateOccupancyAsync(Guid propertyId, Guid occupancyId, UpdateOccupancyRequest req, Guid actorUserId, CancellationToken ct)
    {
        var occ = await db.UnitOccupancies.FirstOrDefaultAsync(x => x.Id == occupancyId && x.PropertyId == propertyId, ct);
        if (occ is null) return new OccupancyUpdateResult(null);
        var name = (req.FullName ?? "").Trim();
        if (name.Length == 0) return new OccupancyUpdateResult(null, "Occupancy.NameRequired", "Ad soyad zorunludur.");
        if (name.Length > 160) return new OccupancyUpdateResult(null, "Occupancy.NameTooLong", "Ad soyad en çok 160 karakter olabilir.");
        var phone = string.IsNullOrWhiteSpace(req.PhoneNumber) ? null : req.PhoneNumber.Trim();
        var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
        if (phone is { Length: > 32 }) return new OccupancyUpdateResult(null, "Occupancy.PhoneTooLong", "Telefon en çok 32 karakter olabilir.");
        if (email is { Length: > 160 }) return new OccupancyUpdateResult(null, "Occupancy.EmailTooLong", "E-posta en çok 160 karakter olabilir.");

        var before = new { occ.FullName, occ.PhoneNumber, occ.Email, occ.NoContact };
        occ.FullName = name;
        occ.PhoneNumber = phone;
        occ.Email = email;
        if (req.NoContact is { } noContact) occ.NoContact = noContact;
        var after = new { occ.FullName, occ.PhoneNumber, occ.Email, occ.NoContact };
        if (!before.Equals(after))
        {
            if (before.FullName != name)
                await db.Charges.Where(c => c.PropertyId == propertyId && c.UnitOccupancyId == occupancyId)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.DebtorName, name), ct);
            Audit(propertyId, actorUserId, "OccupancyUpdated", nameof(UnitOccupancy), occupancyId, new { Before = before, After = after });
            await db.SaveChangesAsync(ct);
        }
        return new OccupancyUpdateResult(new UnitOccupancyDto(occ.Id, occ.Role, occ.FullName, occ.PhoneNumber, occ.Email, occ.StartDate, occ.EndDate, occ.IsActive));
    }

    public async Task<BulkUnitImportResult> BulkImportUnitsAsync(
        Guid propertyId, IReadOnlyList<BulkUnitImportRow> rows, Guid actorUserId, CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var existingBlocks = await db.Blocks.Where(x => x.PropertyId == propertyId).ToListAsync(ct);
        var blockMap = existingBlocks.ToDictionary(b => b.Name, StringComparer.OrdinalIgnoreCase);

        var existingUnits = await db.Units.Where(x => x.PropertyId == propertyId).ToListAsync(ct);
        var unitKeys = existingUnits.Select(u => (u.BlockId, u.UnitNumber.ToUpperInvariant())).ToHashSet();

        var createdBlocks = 0;
        var createdUnits = 0;
        var createdOccupancies = 0;
        var skipped = 0;
        var warnings = new List<string>();

        foreach (var row in rows)
        {
            if (!blockMap.TryGetValue(row.BlockName, out var block))
            {
                block = new Block
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    Name = row.BlockName,
                    FloorCount = Math.Max(1, row.FloorNumber),
                    IsDefault = false,
                    CreatedAtUtc = now
                };
                db.Blocks.Add(block);
                blockMap[row.BlockName] = block;
                createdBlocks++;
            }

            var key = (block.Id, row.UnitNumber.ToUpperInvariant());
            if (!unitKeys.Add(key))
            {
                skipped++;
                continue;
            }

            var unit = new Unit
            {
                Id = Guid.NewGuid(),
                PropertyId = propertyId,
                BlockId = block.Id,
                UnitNumber = row.UnitNumber,
                FloorNumber = row.FloorNumber,
                UnitType = UnitType.Residential,
                AreaSquareMeters = row.AreaSquareMeters,
                LandShareRatio = row.LandShareRatio,
                IsActive = true,
                CreatedAtUtc = now
            };
            db.Units.Add(unit);
            createdUnits++;

            if (!string.IsNullOrWhiteSpace(row.OwnerFullName))
            {
                db.UnitOccupancies.Add(new UnitOccupancy
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    UnitId = unit.Id,
                    Role = OccupancyRole.Owner,
                    FullName = row.OwnerFullName,
                    PhoneNumber = row.OwnerPhone,
                    StartDate = today,
                    IsActive = true,
                    CreatedAtUtc = now
                });
                createdOccupancies++;
            }

            if (!string.IsNullOrWhiteSpace(row.TenantFullName))
            {
                db.UnitOccupancies.Add(new UnitOccupancy
                {
                    Id = Guid.NewGuid(),
                    PropertyId = propertyId,
                    UnitId = unit.Id,
                    Role = OccupancyRole.Tenant,
                    FullName = row.TenantFullName,
                    PhoneNumber = row.TenantPhone,
                    StartDate = today,
                    IsActive = true,
                    CreatedAtUtc = now
                });
                createdOccupancies++;
            }
        }

        await db.SaveChangesAsync(ct);
        return new BulkUnitImportResult(createdBlocks, createdUnits, createdOccupancies, skipped, warnings);
    }

    private const string JoinCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>
    /// Review: the join code is unique and not guessable — a name prefix plus six characters from a
    /// cryptographic generator (32^6 ≈ 1 billion per prefix); a clash is retried.
    /// </summary>
    private async Task<string> GenerateUniqueJoinCodeAsync(string propertyName, CancellationToken ct)
    {
        var letters = new string(propertyName
            .ToUpperInvariant()
            .Replace('Ç', 'C').Replace('Ğ', 'G').Replace('İ', 'I').Replace('Ö', 'O').Replace('Ş', 'S').Replace('Ü', 'U')
            .Where(char.IsAsciiLetter)
            .Take(4)
            .ToArray());
        var prefix = string.IsNullOrWhiteSpace(letters) ? "SITE" : letters;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var suffix = System.Security.Cryptography.RandomNumberGenerator.GetString(JoinCodeAlphabet, 6);
            var code = $"{prefix}-{suffix}";
            if (!await db.Properties.AnyAsync(p => p.JoinCode == code, ct))
                return code;
        }

        throw new InvalidOperationException("A unique join code could not be generated.");
    }
}
