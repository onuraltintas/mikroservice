using System.Text.Json;
using EduPlatform.Shared.Curriculum;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Curriculum.IntegrationTests;

/// <summary>What a calling service (Koçluk) answers when the curriculum service is away or refuses: not the generic 500.</summary>
public sealed class CurriculumExceptionHandlerTests
{
    private static async Task<(int Status, JsonElement Body, string RetryAfter)> Handle(Exception exception)
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        context.Request.Path = "/api/coaching/study/plans";
        var handled = await new CurriculumExceptionHandler(NullLogger<CurriculumExceptionHandler>.Instance).TryHandleAsync(context, exception, default);
        Assert.True(handled);
        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, JsonDocument.Parse(context.Response.Body).RootElement.Clone(), context.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    public async Task Away_is_503_with_the_shared_message_and_a_retry_hint()
    {
        var (status, body, retry) = await Handle(new CurriculumUnavailableException());
        Assert.Equal(503, status);
        Assert.Equal("Curriculum.Unavailable", body.GetProperty("code").GetString());
        Assert.Equal(CurriculumUnavailableException.DefaultMessage, body.GetProperty("message").GetString());
        Assert.Equal("30", retry);
    }

    [Fact]
    public async Task A_refusal_keeps_its_status_code_and_message()
    {
        var (status, body, _) = await Handle(new CurriculumRejectedException(400, "Targets.CityRequired", "Şehri seç."));
        Assert.Equal(400, status);
        Assert.Equal("Targets.CityRequired", body.GetProperty("code").GetString());
        Assert.Equal("Şehri seç.", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Other_errors_are_left_to_the_global_handler()
    {
        var context = new DefaultHttpContext();
        Assert.False(await new CurriculumExceptionHandler(NullLogger<CurriculumExceptionHandler>.Instance)
            .TryHandleAsync(context, new InvalidOperationException("x"), default));
    }
}
