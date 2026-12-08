using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EduPlatform.Shared.Curriculum;

/// <summary>
/// The curriculum service's answers a calling service did not handle itself: "away" becomes 503 with the shared Turkish message
/// (try again shortly; the stale cache was empty), and a refusal (400 / 404 / 409) keeps its status, code and message. Without it
/// both fell through to the generic 500 "unexpected error".
/// </summary>
public sealed class CurriculumExceptionHandler(ILogger<CurriculumExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, message) = exception switch
        {
            CurriculumUnavailableException away => (StatusCodes.Status503ServiceUnavailable, "Curriculum.Unavailable", away.Message),
            CurriculumRejectedException refused => (refused.Status, refused.Code, refused.Message),
            _ => (0, "", "")
        };
        if (status == 0) return false;
        logger.Log(status >= 500 ? LogLevel.Warning : LogLevel.Information, exception, "Curriculum answer {Code} on {Path}", code, httpContext.Request.Path);
        var problem = new ProblemDetails { Status = status, Title = code, Detail = message, Instance = httpContext.Request.Path };
        problem.Extensions["code"] = code;
        problem.Extensions["message"] = message;
        problem.Extensions["success"] = false;
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;
        if (status == StatusCodes.Status503ServiceUnavailable) httpContext.Response.Headers.RetryAfter = "30";
        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json", cancellationToken: cancellationToken);
        return true;
    }
}

public static class CurriculumExceptionHandlerRegistration
{
    /// <summary>Register before the service's global exception handler (handlers run in registration order).</summary>
    public static IServiceCollection AddCurriculumExceptionHandler(this IServiceCollection services)
    {
        services.AddExceptionHandler<CurriculumExceptionHandler>();
        return services;
    }
}
