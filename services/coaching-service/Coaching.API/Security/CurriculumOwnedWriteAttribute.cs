using Coaching.Application.CatalogAdministration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Coaching.API.Security;

/// <summary>
/// ADR-003, step 4c: marks an endpoint that changes the curriculum (exams, programmes, lessons, units, topics, outcomes, their
/// links, sources and YKS scopes). Once the curriculum service owns the curriculum it answers 409 and names the new place.
/// <paramref name="coachingKinds"/> lists route "kind" values that stay Koçluk's (target schools), which are never refused.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CurriculumOwnedWriteAttribute(params string[] coachingKinds) : TypeFilterAttribute(typeof(Filter))
{
    public const string Code = "Curriculum.MovedToCurriculumService";
    public const string Message = "Bu kayıt artık Müfredat servisinde düzenleniyor. Müfredat Yönetimi ekranını yenileyin.";

    public IReadOnlyList<string> CoachingKinds { get; } = coachingKinds;

    private sealed class Filter(ICurriculumOwnership ownership) : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var attribute = context.ActionDescriptor.EndpointMetadata.OfType<CurriculumOwnedWriteAttribute>().First();
            var kind = context.RouteData.Values.TryGetValue("kind", out var value) ? value?.ToString() : null;
            var coachingKind = kind is not null && attribute.CoachingKinds.Contains(kind, StringComparer.OrdinalIgnoreCase);
            if (!coachingKind && await ownership.CurriculumServiceOwnsAsync(context.HttpContext.RequestAborted))
            {
                context.Result = new ObjectResult(new { success = false, code = Code, message = Message }) { StatusCode = StatusCodes.Status409Conflict };
                return;
            }
            await next();
        }
    }
}
