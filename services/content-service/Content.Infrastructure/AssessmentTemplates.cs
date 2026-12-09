using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Infrastructure;

public sealed class AssessmentTemplates(ContentDbContext db, TimeProvider clock) : IAssessmentTemplates
{
    public async Task<IReadOnlyList<TemplateResponse>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        (await db.Templates.AsNoTracking().Where(t => includeInactive || t.IsActive).OrderBy(t => t.Name).ToListAsync(cancellationToken))
        .Select(TemplateResponse.From).ToArray();

    public async Task<TemplateResponse?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken) is { } template ? TemplateResponse.From(template) : null;

    public async Task<TemplateResponse> CreateAsync(TemplateRequest request, CancellationToken cancellationToken)
    {
        var template = AssessmentTemplate.Create(request.Code, request.Name, request.ExamCode, request.TimeLimitMinutes, request.WrongPenalty,
            request.Sections ?? [], clock.GetUtcNow().UtcDateTime);
        if (await db.Templates.AnyAsync(t => t.Code == template.Code, cancellationToken)) throw CodeTaken();
        db.Templates.Add(template);
        await SaveAsync(cancellationToken);
        return TemplateResponse.From(template);
    }

    public async Task<TemplateResponse> UpdateAsync(Guid id, TemplateRequest request, CancellationToken cancellationToken)
    {
        var template = await db.Templates.FirstOrDefaultAsync(t => t.Id == id, cancellationToken) ?? throw new NotFoundException("AssessmentTemplate", id);
        template.Update(request.Name, request.ExamCode, request.TimeLimitMinutes, request.WrongPenalty, request.Sections ?? [], request.IsActive,
            clock.GetUtcNow().UtcDateTime);
        await SaveAsync(cancellationToken);
        return TemplateResponse.From(template);
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw CodeTaken();
        }
    }

    private static BusinessRuleException CodeTaken() => new("Content.TemplateCodeTaken", "Bu şablon kodu kullanılıyor.");
}
