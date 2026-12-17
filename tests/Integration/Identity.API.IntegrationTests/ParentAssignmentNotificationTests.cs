using System.Net;
using System.Security.Claims;
using System.Text;
using EduPlatform.Shared.Contracts.Events.Coaching;
using FluentAssertions;
using MassTransit;
using MassTransit.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Notification.API.Controllers;
using Notification.Application.Configuration;
using Notification.Application.Consumers;
using Notification.Application.Interfaces;
using Notification.Application.Services;
using Notification.Infrastructure.ExternalServices;
using Notification.Infrastructure.Persistence;
using Notification.Infrastructure.Services;
using Recording = Identity.API.IntegrationTests.CoachingNotificationPreferencesTests;

namespace Identity.API.IntegrationTests;

// User decision 17.12.2026: parents hear about new, graded and overdue assignments; in the app by default, by e-mail when they ask.
public sealed class ParentAssignmentNotificationTests
{
    private static readonly Guid Mother = Guid.NewGuid(), Father = Guid.NewGuid(), Ada = Guid.NewGuid(), Can = Guid.NewGuid();
    private static readonly DateTime Due = new(2030, 1, 4, 7, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task EachParentHearsAboutEachChild_InTheAppOnlyUntilTheyChooseEmail()
    {
        await using var f = await Fixture.StartAsync();
        await f.Preferences.SaveAsync(Father, [new("ParentAssignmentNew", false, true)], default);
        await f.PublishAsync(new AssignmentCreatedEvent(Guid.NewGuid(), Guid.NewGuid(), null, "Çarpanlar testi", Due, [Ada, Can, Guid.NewGuid()]));

        f.App.Calls.Select(x => (x.UserId, x.Title, x.Type)).Should().BeEquivalentTo([
            (Mother, "Ada Yılmaz için yeni ödev", "ParentAssignmentCreated"), (Mother, "Can Yılmaz için yeni ödev", "ParentAssignmentCreated")]);
        f.App.Calls.Select(x => x.SourceMessageId).Should().OnlyHaveUniqueItems("two children are two notices");
        var mail = f.Mail.Messages.Should().ContainSingle().Subject;
        mail.SubjectUserId.Should().Be(Father);
        mail.Body.Should().Contain("04.01.2030 10:00").And.Contain("https://veli.example.test/coaching-portal/parent").And.Contain("Veli panelindeki");
    }

    [Fact]
    public async Task GradeAndOverdueReachTheParents_AnEditReachesOnlyThoseOfAddedStudents()
    {
        await using var f = await Fixture.StartAsync();
        await f.PublishAsync(new AssignmentGradedEvent(Guid.NewGuid(), Can, 87.5m, "Çok iyi", Due) { AssignmentTitle = "Üslü sayılar" });
        f.App.Calls.Should().ContainSingle().Which.Should().Match<(Guid UserId, string Title, string Type, Guid?)>(x =>
            x.UserId == Mother && x.Title == "Can Yılmaz için ödev değerlendirildi" && x.Type == "ParentAssignmentGraded");
        f.App.Calls.Clear();
        await f.PublishAsync(new AssignmentOverdueEvent(Guid.NewGuid(), Guid.NewGuid(), Can, "Üslü sayılar", Due));
        f.App.Calls.Should().ContainSingle().Which.Type.Should().Be("ParentAssignmentOverdue");
        f.App.Calls.Clear();
        await f.PublishAsync(new AssignmentUpdatedEvent(Guid.NewGuid(), Guid.NewGuid(), null, "Kökler", Due, [Ada, Can]) { AddedStudentIds = [Can] });
        f.App.Calls.Should().ContainSingle().Which.Title.Should().Be("Can Yılmaz için yeni ödev");
        f.App.Calls.Clear();
        await f.PublishAsync(new AssignmentUpdatedEvent(Guid.NewGuid(), Guid.NewGuid(), null, "Eski ileti", Due, [Ada, Can]));
        f.App.Calls.Should().BeEmpty();
        f.Mail.Messages.Should().BeEmpty("e-mail is off by default");
    }

    [Fact]
    public void TextsCarryTheScoreTheFeedbackAndTheDate()
    {
        CoachingNotificationTexts.ParentAssignmentGraded("Ada", "Üslü sayılar", 87.5m, "Çok iyi").Message
            .Should().Be("\"Üslü sayılar\" ödevinin puanı: 87,5. Öğretmenin geri bildirimi: Çok iyi");
        CoachingNotificationTexts.ParentAssignmentGraded(null, null, 90m, " ").Should().Be(new CoachingNotificationTexts.Text("Çocuğun için ödev değerlendirildi", "Ödevin puanı: 90."));
        CoachingNotificationTexts.ParentAssignmentOverdue("Ada", "Kökler", Due).Message.Should().Contain("zamanında teslim edilmedi").And.Contain("04.01.2030 10:00");
    }

    [Theory]
    [InlineData("Parent", 3)]
    [InlineData("Student", 0)]
    [InlineData("Teacher", 0)]
    public async Task OnlyAParentSeesTheseChoices(string role, int expected)
    {
        await using var db = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, role)], "test", "sub", ClaimTypes.Role));
        var controller = new NotificationPreferencesController(new NotificationPreferenceService(db))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } } };
        var value = ((OkObjectResult)await controller.Get(default)).Value!;
        var rows = ((IEnumerable<NotificationPreferenceView>)value.GetType().GetProperty("data")!.GetValue(value)!).ToArray();
        rows.Where(x => x.Category.StartsWith("ParentAssignment")).Should().HaveCount(expected).And.OnlyContain(x => x.InApp && !x.Email);
        rows.Should().Contain(x => x.Category == "Assignments");
    }

    [Fact]
    public async Task HiddenOrUnknownVisibilityIsLeftOut_AndAnOutageIsNotSilent()
    {
        var body = $$"""[{"parentUserId":"{{Mother}}","studentUserId":"{{Ada}}","studentName":"Ada","coachingVisible":true},{"parentUserId":"{{Father}}","studentUserId":"{{Ada}}","studentName":"Ada","coachingVisible":false},{"parentUserId":"{{Father}}","studentUserId":"{{Can}}","studentName":"Can"}]""";
        (await Client(HttpStatusCode.OK, body).GetAsync([Ada, Can], default)).Should().Equal(new CoachingParentRecipient(Mother, Ada, "Ada"));
        await FluentActions.Awaiting(() => Client(HttpStatusCode.InternalServerError, "").GetAsync([Ada], default)).Should().ThrowAsync<RecipientDirectoryUnavailableException>();
    }

    private static IdentityCoachingParentRecipients Client(HttpStatusCode status, string body) => new(new HttpClient(new Answer(status, body)),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Services:IdentityService"] = "http://identity.test", ["INTERNAL_SERVICE_API_KEY"] = "test-key" }).Build());

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private sealed class Parents : ICoachingParentRecipients
    {
        public Task<IReadOnlyList<CoachingParentRecipient>> GetAsync(IReadOnlyCollection<Guid> students, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CoachingParentRecipient>>(new CoachingParentRecipient[] { new(Mother, Ada, "Ada Yılmaz"), new(Father, Ada, "Ada Yılmaz"), new(Mother, Can, "Can Yılmaz") }
                .Where(x => students.Contains(x.StudentUserId)).ToArray());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly NotificationDbContext db = new(new DbContextOptionsBuilder<NotificationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        private ServiceProvider provider = null!;
        private ITestHarness harness = null!;
        public Recording.RecordingNotifications App { get; } = new();
        public Recording.RecordingMail Mail { get; } = new();
        public NotificationPreferenceService Preferences => new(db);

        public static async Task<Fixture> StartAsync()
        {
            var f = new Fixture(); var directory = new Recording.StubDirectory();
            directory.Contacts[Mother] = new RecipientContact(Mother, "anne@example.test", "Ayşe", "Yılmaz");
            directory.Contacts[Father] = new RecipientContact(Father, "baba@example.test", "Ali", "Yılmaz");
            var policy = new NotificationChannelPolicy(f.db, directory, f.Mail, Options.Create(new PublicAppUrlOptions { BaseUrl = "https://example.test", ParentBaseUrl = "https://veli.example.test" }));
            var services = new ServiceCollection();
            services.AddSingleton<ICoachingNotificationDispatcher>(new CoachingNotificationDispatcher(f.App, policy));
            services.AddSingleton<ICoachingParentRecipients, Parents>();
            services.AddMassTransitTestHarness(x => { x.UseSuiteTimeouts(); x.AddConsumer<ParentAssignmentConsumer>(); x.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context)); });
            f.provider = services.BuildServiceProvider(); f.harness = f.provider.GetRequiredService<ITestHarness>(); await f.harness.Start();
            return f;
        }

        public async Task PublishAsync<T>(T message) where T : class
        {
            var id = Guid.NewGuid();
            await harness.Bus.Publish(message, x => x.MessageId = id);
            (await harness.Consumed.Any<T>(x => x.Context.MessageId == id && x.Exception is null)).Should().BeTrue();
        }

        public async ValueTask DisposeAsync() { await harness.Stop(); await provider.DisposeAsync(); await db.DisposeAsync(); }
    }
}
