using Content.Application;
using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Infrastructure;

public sealed class ContentLibraries(ContentDbContext db, TimeProvider clock) : IContentLibraries
{
    public async Task<IReadOnlyList<LibraryResponse>> ListAsync(CancellationToken cancellationToken) =>
        (await db.Libraries.AsNoTracking().OrderBy(item => item.OwnerType).ThenBy(item => item.Name).ToListAsync(cancellationToken))
        .Select(LibraryResponse.From).ToArray();

    public async Task<LibraryResponse?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Libraries.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken) is { } library
            ? LibraryResponse.From(library)
            : null;

    public async Task<LibraryResponse> CreatePlatformAsync(CreateLibraryRequest request, CancellationToken cancellationToken)
    {
        var library = ContentLibrary.CreatePlatform(request.Code ?? string.Empty, request.Name ?? string.Empty, clock.GetUtcNow().UtcDateTime);
        if (await db.Libraries.AnyAsync(item => item.Code == library.Code, cancellationToken)) throw CodeTaken();
        db.Libraries.Add(library);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two admins chose the same code at the same moment.
            throw CodeTaken();
        }

        return LibraryResponse.From(library);
    }

    private static BusinessRuleException CodeTaken() =>
        new("Content.LibraryCodeTaken", "Bu kodla bir kütüphane zaten var. Başka bir kod seçin.");
}
