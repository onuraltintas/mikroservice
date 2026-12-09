using EduPlatform.Shared.Contracts.Events.Privacy;
using FluentAssertions;
using Identity.Application.DataSubjectRequests;

namespace Identity.API.IntegrationTests;

/// <summary>Where the billing service runs, an account erasure waits for its answer too (billing stage 9).</summary>
public sealed class BillingErasureParticipationTests
{
    [Fact]
    public void An_account_erasure_waits_for_billing_only_where_billing_runs()
    {
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: false)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "CourseManagement");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: true)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "CourseManagement", "Billing");
    }

    // Rehearsal 15.11.2026: with Kurs Yönetimi not installed an account erasure could never complete.
    [Fact]
    public void An_account_erasure_waits_for_Kurs_Yonetimi_only_where_it_is_installed()
    {
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: true, courseManagementEnabled: false)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "Billing");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: false, courseManagementEnabled: false)
            .Should().Equal("Coaching", "Notification", "SpeedReading");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: true, courseManagementEnabled: true)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "CourseManagement", "Billing");
    }

    // ADR-004 L1.9: maxöğren's study records are erased with the account where maxöğren runs.
    [Fact]
    public void An_account_erasure_waits_for_maxogren_only_where_it_runs()
    {
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: true, courseManagementEnabled: true, learningEnabled: true)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "CourseManagement", "Learning", "Billing");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: false, courseManagementEnabled: false, learningEnabled: false)
            .Should().Equal("Coaching", "Notification", "SpeedReading");
    }

    [Theory]
    [InlineData(PersonalDataScope.Coaching, "Coaching")]
    [InlineData(PersonalDataScope.SpeedReading, "SpeedReading")]
    public void A_product_only_request_leaves_the_account_and_its_payments_in_place(PersonalDataScope scope, string service)
    {
        DataErasureAssessmentScopePolicy.RequiredServices(scope, billingEnabled: true).Should().Equal(service);
    }

    // ADR-005 A4: ai-service keeps students' conversations, so an account erasure waits for it where it runs.
    [Fact]
    public void Account_erasure_waits_for_the_ai_service_only_where_it_runs()
    {
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: true, courseManagementEnabled: false, learningEnabled: true, aiEnabled: true)
            .Should().Equal("Coaching", "Notification", "SpeedReading", "Learning", "Ai", "Billing");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Account, billingEnabled: false, courseManagementEnabled: false)
            .Should().NotContain("Ai");
        DataErasureAssessmentScopePolicy.RequiredServices(PersonalDataScope.Coaching, billingEnabled: true, aiEnabled: true).Should().Equal("Coaching");
    }
}
