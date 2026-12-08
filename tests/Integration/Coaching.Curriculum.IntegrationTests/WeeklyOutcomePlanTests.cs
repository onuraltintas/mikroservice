using System.Text.Json;
using Coaching.Application.Authorization;
using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.StudyPlanning;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Curriculum.IntegrationTests;

public sealed class WeeklyOutcomePlanTests
{
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task FreedLessonHoursAreReassignedOnlyWhenChosen_AndSavedWithExactOutcomeLinks()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();var f=pg.Data;var service=await Seed(f);
        var math=await f.Db.StudyCatalogLessons.SingleAsync();var mathOutcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();
        var mathEstimate=OutcomeDurationEstimate.Create(mathOutcome.Id,2,40,40,40,"ReviewedStudy","Medium","Aktarım test süresi",f.User.UserId);mathEstimate.Publish();
        var lesson=StudyCatalogLesson.Create("test","turkish-reuse","Türkçe",8,"LGS");lesson.SetActive(true);
        var unit=StudyCatalogUnit.Create("test","turkish-unit",lesson.Id,"Türkçe",1);unit.SetActive(true);
        var topic=StudyCatalogTopic.Create("test","turkish-topic",lesson.Id,unit.Id,"Test konusu",null,1);topic.SetActive(true);
        var edition=OfficialCurriculumEdition.Create("test-reuse-2026","LGS",8,"Türkçe",2026,2026,"https://meb.gov.tr/test",new string('b',64),"https://meb.gov.tr/test");
        var official=OfficialCurriculumTopic.Create(edition.Id,"T.TEST","Test konusu",1,1);
        var outcome=StudyCatalogOutcome.Create(edition.Id,official.Id,"T.TEST.1","Yerel aktarım testi","",1,1);
        var estimate=OutcomeDurationEstimate.Create(outcome.Id,1,10,10,10,"ReviewedStudy","Medium","Aktarım test süresi",f.User.UserId);estimate.Publish();
        var mapping=StudyCatalogTopicOutcome.Create(topic.Id,outcome.Id,"Test eşleştirmesi");mapping.Review(true,"Test eşleştirmesi",f.User.UserId!.Value);
        f.Db.AddRange(mathEstimate,lesson,unit,topic,edition,official,outcome,estimate,mapping);
        var weekly=await f.Db.Set<WeeklyStudyDraft>().SingleAsync();weekly.Replace(weekly.TimeZoneId,[..weekly.Slots,new(Guid.NewGuid(),lesson.Id,lesson.Name,"LGS",DayOfWeek.Tuesday,1080,30)]);await f.Db.SaveChangesAsync();
        var input=Input with {ExpectedWeeklyDraftVersion=weekly.Version};var normal=await service.PreviewAsync(input,default);
        Assert.False(normal.CanCreate);Assert.Equal(30,normal.Schedule.Lessons.Single(x=>x.LessonId==math.Id).RemainingMinutes);
        var reused=await service.PreviewAsync(input with {ReuseFreedSlots=true},default);Assert.True(reused.CanCreate);
        var transferred=Assert.Single(reused.Schedule.Tasks.Where(x=>x.ReusedSlot));Assert.Equal(math.Id,transferred.LessonId);Assert.Equal(new DateOnly(2027,6,1),transferred.Date);Assert.Equal(1080,transferred.StartMinute);
        var created=await service.CreateAsync(new("Aktarım testi",reused.Request,reused.Fingerprint),default);
        Assert.True((await f.Db.StudyPlanRevisions.SingleAsync(x=>x.Id==created.Id)).WeeklySource!.ReuseFreedSlots);
        var taskIds=await f.Db.StudyPlanTasks.Where(x=>x.RevisionId==created.Id).Select(x=>x.Id).ToArrayAsync();
        Assert.Equal(120,await f.Db.Set<StudyPlanTaskOutcome>().Where(x=>Enumerable.Contains(taskIds,x.TaskId)).SumAsync(x=>x.AllocatedMinutes));
        Assert.Equal(25,(await f.Db.StudyPlanTasks.SingleAsync(x=>x.IsCompleted)).ActualMinutes);
    }
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task TopicSequenceRespectsParentOrderBeforeChildOrder()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();var f=pg.Data;var service=await Seed(f);
        var old=await f.Db.StudyCatalogTopics.SingleAsync();
        var early=StudyCatalogTopic.Create("test","early-parent",old.LessonId,old.UnitId,"İlk üst konu",null,1);early.SetActive(true);
        var late=StudyCatalogTopic.Create("test","late-parent",old.LessonId,old.UnitId,"İkinci üst konu",null,2);late.SetActive(true);
        var child=StudyCatalogTopic.Create("test","early-child",old.LessonId,old.UnitId,"İlk konunun ikinci alt konusu",early.Id,2);child.SetActive(true);
        f.Db.Entry(old).Property(x=>x.ParentId).CurrentValue=late.Id;
        var existing=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();
        var outcome=StudyCatalogOutcome.Create(existing.EditionId,existing.OfficialTopicId,"M.TEST.2","Sıra doğrulama","",73,2);
        var estimate=OutcomeDurationEstimate.Create(outcome.Id,1,10,10,10,"ReviewedStudy","Medium","Test dayanağı",f.User.UserId);estimate.Publish();
        var mapping=StudyCatalogTopicOutcome.Create(child.Id,outcome.Id,"Sıra testi");mapping.Review(true,"Sıra testi",f.User.UserId!.Value);
        f.Db.AddRange(early,late,child,outcome,estimate,mapping);await f.Db.SaveChangesAsync();
        var preview=await service.PreviewAsync(Input with {EndDate=new(2027,6,14)},default);
        Assert.True(preview.CanCreate);Assert.Equal(child.Id,preview.Schedule.Tasks[0].Outcome.TopicId);
        Assert.Equal(old.Id,preview.Schedule.Tasks[1].Outcome.TopicId);
        early.Edit(early.Name,3,null);await f.Db.SaveChangesAsync();
        var reordered=await service.PreviewAsync(Input with {EndDate=new(2027,6,14)},default);
        Assert.Equal(old.Id,reordered.Schedule.Tasks[0].Outcome.TopicId);
    }
    [Fact]
    public async Task UnitsComeInCurriculumOrderEvenWithoutTheirOwnRank()
    {
        // G5 (#42): the approved catalog's units have no DisplayOrder; their upper topics carry lesson-wide ranks (snapshot of
        // 01.11.2026, Matematik (TYT)). The plan follows the same unit order as the catalog (Başlangıç durumum).
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);
        var old=await f.Db.StudyCatalogTopics.SingleAsync();var existing=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();
        var units=new Dictionary<Guid,string>();var order=2;
        foreach(var (name,own,rank) in new (string,int?,int)[]{("Veri",null,16),("Uzay Geometri",null,26),("Kümeler",null,7),("Üçgenler",null,18),("Mantık",6,99),("Denklem ve Eşitsizlikler",null,1)})
        {
            var unit=StudyCatalogUnit.Create("test","u-"+name,old.LessonId,name,own);unit.SetActive(true);
            var upper=StudyCatalogTopic.Create("test","p-"+name,old.LessonId,unit.Id,name,null,rank);upper.SetActive(true);
            var leaf=StudyCatalogTopic.Create("test","t-"+name,old.LessonId,unit.Id,name+" 1",upper.Id,1);leaf.SetActive(true);
            var outcome=StudyCatalogOutcome.Create(existing.EditionId,existing.OfficialTopicId,$"M.UNIT.{order}",name,"",73,order++);
            var estimate=OutcomeDurationEstimate.Create(outcome.Id,1,2,2,2,"ReviewedStudy","Medium","Sıra testi",f.User.UserId);estimate.Publish();
            var mapping=StudyCatalogTopicOutcome.Create(leaf.Id,outcome.Id,"Sıra testi");mapping.Review(true,"Sıra testi",f.User.UserId!.Value);
            f.Db.AddRange(unit,upper,leaf,outcome,estimate,mapping);units[leaf.Id]=name;
        }
        await f.Db.SaveChangesAsync();f.Db.ChangeTracker.Clear();
        var preview=await service.PreviewAsync(Input with {EndDate=new(2027,6,14)},default);
        Assert.Equal(new[]{"Denklem ve Eşitsizlikler","Mantık","Kümeler","Veri","Üçgenler","Uzay Geometri"},
            preview.Schedule.Tasks.Where(x=>units.ContainsKey(x.Outcome.TopicId)).Select(x=>units[x.Outcome.TopicId]).Distinct().ToArray());
    }

    [Fact]
    public async Task ApiRequiresStudentAndReturnsOptionsValidationConflictAndOwnedNotFound()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var api=new Coaching.API.Controllers.WeeklyOutcomePlansController(service);
        var options=await service.OptionsAsync(default);
        // G2 review (M2): the seeded LGS 2027 target has no catalog session at all: the default 1 June end, as before G2.
        Assert.Equal((WeeklyOutcomeScheduler.DefaultEnd(options.StartDate),"Default"),(options.EndDate,options.EndDateSource));
        Assert.Equal("Student",Assert.Single(typeof(Coaching.API.Controllers.WeeklyOutcomePlansController).GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute),true).Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()).Roles);
        Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await api.Options(default));Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await api.Preview(Input,default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await api.Preview(Input with {EndDate=Input.StartDate.AddDays(-1)},default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestObjectResult>(await api.Create(new("Plan",Input,"bad"),default));
        var p=await service.PreviewAsync(Input,default);Assert.IsType<Microsoft.AspNetCore.Mvc.CreatedAtActionResult>(await api.Create(new("Plan",Input,p.Fingerprint),default));
        Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await api.Create(new("Plan",Input,p.Fingerprint),default));
        f.User.Roles=["Teacher"];Assert.Equal(403,Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(await api.Options(default)).StatusCode);
        f.User.Roles=["Student"];f.User.UserId=Guid.NewGuid();Assert.IsType<Microsoft.AspNetCore.Mvc.NotFoundObjectResult>(await api.Options(default));
    }
    // K4 (31.10.2026): a plan cannot start before the student's today or reach the exam day.
    [Fact]
    public async Task ThePlanWindowStartsTodayAndEndsBeforeTheExam()
    {
        await using var f=new CurriculumManagementTests.Fixture();await Seed(f);
        var service=new CoachingWeeklyOutcomePlanService(f.Db,new CoachingAccessPolicy(f.User),new WeeklyStudyDraftTests.Catalog(f.Db),new FixedClock(new(2027,5,25,6,0,0,TimeSpan.Zero)),CurriculumMirror.ExamsOf(f.Db));
        var past=await Assert.ThrowsAsync<ArgumentException>(()=>service.PreviewAsync(Input,default));
        Assert.Contains("bugün",past.Message);
        var fromToday=Input with {StartDate=new(2027,5,25)};
        Assert.True((await service.PreviewAsync(fromToday,default)).CanCreate);
        await service.SetExamDateAsync(new(new DateOnly(2027,6,1)),default);
        var examDay=await Assert.ThrowsAsync<ArgumentException>(()=>service.PreviewAsync(fromToday,default));
        Assert.Contains("sınav",examDay.Message);
        Assert.True((await service.PreviewAsync(fromToday with {EndDate=new(2027,5,31)},default)).CanCreate);
    }
    // Live test 16.11.2026 (#4, #31): a plan made in the evening does not put work in the hours of today that have passed.
    [Fact]
    public async Task APlanStartingTodayUsesOnlyTheHoursStillAhead()
    {
        await using var f=new CurriculumManagementTests.Fixture();await Seed(f);
        CoachingWeeklyOutcomePlanService At(int utcHour,int minute)=>new(f.Db,new CoachingAccessPolicy(f.User),new WeeklyStudyDraftTests.Catalog(f.Db),
            new FixedClock(new(2027,5,24,utcHour,minute,0,TimeSpan.Zero)),CurriculumMirror.ExamsOf(f.Db));
        // The only weekly lesson is Monday 18:00–18:30 (Europe/Istanbul); 24.05.2027 is a Monday.
        var noon=await At(9,0).PreviewAsync(Input,default);
        Assert.Contains(noon.Schedule.Tasks,x=>x.Date==new DateOnly(2027,5,24)&&x.StartMinute==1080);
        var evening=await At(16,30).PreviewAsync(Input,default);
        Assert.NotEmpty(evening.Schedule.Tasks);
        Assert.DoesNotContain(evening.Schedule.Tasks,x=>x.Date==new DateOnly(2027,5,24));
        Assert.All(evening.Schedule.Tasks,x=>Assert.True(x.Date>=new DateOnly(2027,5,31)));
        // In the middle of the lesson hour only the quarter still ahead is used.
        var during=await At(15,5).PreviewAsync(Input,default);
        Assert.All(during.Schedule.Tasks.Where(x=>x.Date==new DateOnly(2027,5,24)),x=>Assert.True(x.StartMinute>=1095));
    }
    // Live test 16.11.2026 (#28): after the weekly layout changed, started work still finds a place in the next plan.
    [Fact]
    public async Task StartedWorkFindsAnotherHourWhenItsLessonHourIsGoneOrTooShort()
    {
        await using var f=new CurriculumManagementTests.Fixture();await Seed(f);
        var active=await f.Db.StudyPlanRevisions.SingleAsync();var topic=await f.Db.StudyCatalogTopics.SingleAsync();var lesson=Guid.NewGuid();var other=Guid.NewGuid();
        var source=StudyPlanTask.Create(active,new(2027,5,17),"Yarım kalan çalışma",90,topic.Id,plannedQuestions:30);
        source.SetWeeklyPlacement(lesson,"Matematik",1080);
        source.RecordRealization(34,8,false,active.StudentId,remainingMinutes:56,remainingQuestions:12);
        DateOnly start=new(2027,5,24),end=new(2027,5,30);
        // The lesson's own hour is 30 minutes now; another lesson has a long enough hour on Tuesday.
        var moved=Assert.Single(CoachingStudyContinuation.Place([source],start,end,[(DayOfWeek.Monday,1080,1110,(Guid?)lesson),(DayOfWeek.Tuesday,600,700,(Guid?)other)]));
        Assert.Equal((new DateOnly(2027,5,25),(int?)600,56),(moved.Date,moved.Start,moved.Minutes));
        // Its own lesson's hour is preferred when it fits.
        var own=Assert.Single(CoachingStudyContinuation.Place([source],start,end,[(DayOfWeek.Tuesday,600,700,(Guid?)other),(DayOfWeek.Wednesday,900,960,(Guid?)lesson)]));
        Assert.Equal((new DateOnly(2027,5,26),(int?)900),(own.Date,own.Start));
        // No hour is long enough: the work starts in its lesson's hour and runs over it.
        var over=Assert.Single(CoachingStudyContinuation.Place([source],start,end,[(DayOfWeek.Monday,1080,1110,(Guid?)lesson),(DayOfWeek.Tuesday,600,640,(Guid?)other)]));
        Assert.Equal((new DateOnly(2027,5,24),(int?)1080,56),(over.Date,over.Start,over.Minutes));
        // Only a period without any study hour is refused, and the message names the period.
        var none=Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(()=>CoachingStudyContinuation.Place([source],start,end,[]));
        Assert.Contains("24.05.2027",none.Message);Assert.Contains("boş çalışma saati yok",none.Message);
    }
    private sealed class FixedClock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
    private static readonly WeeklyOutcomePlanRequest Input=new(new(2027,5,24),new(2027,6,1),0,false);
    internal static async Task<CoachingWeeklyOutcomePlanService> Seed(CurriculumManagementTests.Fixture f)
    {
        await f.Seed();f.User.Roles=["Student"];f.User.UserId=(await f.Db.StudyPlanTasks.SingleAsync()).StudentId;
        var lesson=await f.Db.StudyCatalogLessons.SingleAsync();var weekly=WeeklyStudyDraft.Create(f.User.UserId.Value);
        weekly.Replace("Europe/Istanbul",[new(Guid.NewGuid(),lesson.Id,lesson.Name,"LGS",DayOfWeek.Monday,1080,30)]);
        f.Db.Add(weekly);f.Db.Add(Coaching.Domain.Profiles.CoachingStudentProfile.Create(f.User.UserId.Value));f.Db.Add(StudentLearningContext.Create(f.User.UserId.Value,2026,LearningPurpose.Lgs,2027,null,null));await f.Db.SaveChangesAsync();
        return new(f.Db,new CoachingAccessPolicy(f.User),new WeeklyStudyDraftTests.Catalog(f.Db),TimeProvider.System,CurriculumMirror.ExamsOf(f.Db));
    }
    // Paket H1 (P10, 08.11.2026): the preview names the weekly lessons that are no longer chosen, once each, in Turkish order.
    // Review of PR #129: a dedicated code with the lessons in the body; the teacher reads it in third person.
    [Fact]
    public async Task PreviewNamesTheWeeklyLessonsNoLongerChosen()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var student=f.User.UserId!.Value;
        var weekly=await f.Db.Set<WeeklyStudyDraft>().SingleAsync();Guid kimya=Guid.NewGuid(),fizik=Guid.NewGuid(),cevre=Guid.NewGuid();
        weekly.Replace(weekly.TimeZoneId,[..weekly.Slots,new(Guid.NewGuid(),kimya,"Kimya (AYT)","AYT",DayOfWeek.Tuesday,1080,60),
            new(Guid.NewGuid(),fizik,"Fizik (AYT)","AYT",DayOfWeek.Wednesday,1080,60),new(Guid.NewGuid(),kimya,"Kimya (AYT)","AYT",DayOfWeek.Thursday,1080,60),
            new(Guid.NewGuid(),cevre,"Çevre ve İnsan",null,DayOfWeek.Friday,1080,30)]);
        await f.Db.SaveChangesAsync();var input=Input with {ExpectedWeeklyDraftVersion=weekly.Version};
        var error=await Assert.ThrowsAsync<BusinessRuleException>(()=>service.PreviewAsync(input,default));
        Assert.Equal(WeeklyLessonsNotChosen.Code,error.Code);Assert.Equal("StudyPlanning.LessonsNotChosen",error.Code);
        Assert.Equal("Haftalık düzeninde artık seçili olmayan dersler var: Çevre ve İnsan, Fizik (AYT), Kimya (AYT). Bu dersleri haftalık düzeninden kaldırıp yeniden önizle.",error.Message);
        WeeklyUnscheduledLesson[] lessons=[new(cevre,"Çevre ve İnsan"),new(fizik,"Fizik (AYT)"),new(kimya,"Kimya (AYT)")];
        Assert.Equal(lessons,WeeklyLessonsNotChosen.Lessons(error));
        var api=new Coaching.API.Controllers.WeeklyOutcomePlansController(service);
        var conflict=Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await api.Preview(input,default));
        Assert.Equal(WeeklyLessonsNotChosen.Code,Body(conflict.Value,"code"));Assert.Equal(lessons,Body(conflict.Value,"lessons"));
        // The teacher path: third person, the same code and lessons.
        var teacher=Guid.NewGuid();f.User.UserId=teacher;f.User.Roles=["Teacher"];var access=new CoachingAccessPolicy(f.User);
        var staff=new CoachingWeeklyOutcomePlanService(f.Db,access,new WeeklyStudyDraftTests.Catalog(f.Db),TimeProvider.System,CurriculumMirror.ExamsOf(f.Db),
            new CoachingStudyPlanAccess(access,new WeeklyStudyDraftTests.Teaching(student),f.Scope));
        var staffError=await Assert.ThrowsAsync<BusinessRuleException>(()=>staff.PreviewForStudentAsync(student,input,default));
        Assert.Equal("Öğrencinin haftalık düzeninde artık seçili olmayan dersler var: Çevre ve İnsan, Fizik (AYT), Kimya (AYT). Bu derslerin haftalık düzenden kaldırılması gerekiyor.",staffError.Message);
        var staffApi=new Coaching.API.Controllers.CoachingStaffStudyController(null!,null!,null!,null!,null!,null!,null!,staff);
        var staffConflict=Assert.IsType<Microsoft.AspNetCore.Mvc.ConflictObjectResult>(await staffApi.OutcomePreview(student,input,default));
        Assert.Equal(WeeklyLessonsNotChosen.Code,Body(staffConflict.Value,"code"));Assert.Equal(lessons,Body(staffConflict.Value,"lessons"));
        Assert.Equal(staffError.Message,Body(staffConflict.Value,"message"));
    }
    private static object? Body(object? body,string name)=>body?.GetType().GetProperty(name)?.GetValue(body) is var v&&v is IEnumerable<WeeklyUnscheduledLesson> list?list.ToArray():v;
    // Paket H1 (08.11.2026): the freed hours of a finished lesson go to the remaining lessons unless the request turns it off.
    [Fact]
    public void TheFreedHoursAreUsedUnlessTheRequestSaysOtherwise()
    {
        Assert.True(new WeeklyOutcomePlanRequest(new(2027,5,24),new(2027,6,1),1).ReuseFreedSlots);
        var web=new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.True(JsonSerializer.Deserialize<WeeklyOutcomePlanRequest>("""{"startDate":"2027-05-24","endDate":"2027-06-01","expectedWeeklyDraftVersion":1}""",web)!.ReuseFreedSlots);
        Assert.False(JsonSerializer.Deserialize<WeeklyOutcomePlanRequest>("""{"startDate":"2027-05-24","endDate":"2027-06-01","expectedWeeklyDraftVersion":1,"reuseFreedSlots":false}""",web)!.ReuseFreedSlots);
    }
    // Paket G #41 (07.11.2026): a chosen course without a weekly lesson is named, not silently left out of the yearly plan.
    [Fact]
    public async Task PreviewNamesChosenCoursesWithoutAWeeklyLesson()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);
        var math=await f.Db.StudyCatalogLessons.SingleAsync();var turkish=StudyCatalogLesson.Create("test","g41-turkish","Türkçe",8,"LGS");turkish.SetActive(true);
        var context=await f.Db.StudentLearningContexts.Include(x=>x.CoursePreferences).SingleAsync();f.Db.Add(turkish);
        context.ReplaceSelections([StudentCoursePreference.Create(context.Id,math.Id,3,null),StudentCoursePreference.Create(context.Id,turkish.Id,1,null)],[],false);
        await f.Db.SaveChangesAsync();
        var preview=await service.PreviewAsync(Input,default);
        var missing=Assert.Single(preview.UnscheduledLessons!);Assert.Equal(new WeeklyUnscheduledLesson(turkish.Id,"Türkçe"),missing);
        Assert.True(preview.CanCreate);Assert.DoesNotContain(preview.Schedule.Lessons,x=>x.LessonId==turkish.Id);
    }
    [Fact]
    public async Task PreviewIsReadOnly_AndConfirmationCreatesTimedDraftWithoutChangingOldWork()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);
        var before=JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().ToArrayAsync());var preview=await service.PreviewAsync(Input,default);
        Assert.True(preview.CanCreate);Assert.Equal(1,preview.Schedule.Tasks.Count);Assert.Equal(new DateOnly(2027,5,24),preview.Schedule.Lessons[0].FinishDate);
        Assert.Single(await f.Db.StudyPlanRevisions.ToArrayAsync());
        var created=await service.CreateAsync(new("Yıllık plan",Input,preview.Fingerprint),default);
        var revision=await f.Db.StudyPlanRevisions.SingleAsync(x=>x.Id==created.Id);Assert.Equal(StudyPlanStatus.Draft,revision.Status);Assert.NotNull(revision.WeeklySource);
        var tasks=await f.Db.StudyPlanTasks.Where(x=>x.RevisionId==created.Id).ToArrayAsync();Assert.All(tasks,x=>Assert.Equal(1080,x.PlannedStartMinute));
        Assert.Equal(30,tasks.Sum(x=>x.PlannedMinutes));Assert.Equal(1,await f.Db.Set<StudyPlanTaskOutcome>().CountAsync(x=>tasks.Select(t=>t.Id).Contains(x.TaskId)));
        Assert.Equal(before,JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().Where(x=>x.RevisionId!=created.Id).ToArrayAsync()));
        Assert.Single(await f.Db.StudyPlanRevisions.Where(x=>x.IsActive).ToArrayAsync());
        var export=await new Coaching.Infrastructure.Repositories.CoachingDataExportRepository(f.Db).ExportStudentDataAsync(f.User.UserId!.Value,DateTimeOffset.UtcNow,default);
        var exported=export.StudyPlans!.Single(x=>x.Id==created.Id);Assert.NotNull(exported.WeeklySource);Assert.All(exported.Tasks,x=>Assert.Equal(1080,x.PlannedStartMinute));
    }
    [Fact]
    public async Task CompletedTopicsAreExcludedFromNewPreviewButNeedsReviewTopicsRemain()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);
        var existingTasks=JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().ToArrayAsync());
        var completedTopic=await f.Db.StudyCatalogTopics.SingleAsync();var existing=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();
        var pendingTopic=StudyCatalogTopic.Create("test","pending-topic",completedTopic.LessonId,completedTopic.UnitId,"Tekrar konusu",null,2);pendingTopic.SetActive(true);
        var pendingOutcome=StudyCatalogOutcome.Create(existing.EditionId,existing.OfficialTopicId,"M.TEST.PENDING","Tekrar kazanımı","",73,3);
        var estimate=OutcomeDurationEstimate.Create(pendingOutcome.Id,1,15,10,5,"ReviewedStudy","Medium","Test doğrulanmış çalışma süresi",f.User.UserId);estimate.Publish();
        var mapping=StudyCatalogTopicOutcome.Create(pendingTopic.Id,pendingOutcome.Id,"Tekrar konusu eşleştirmesi");mapping.Review(true,"Test eşleştirmesi",f.User.UserId!.Value);
        f.Db.AddRange(pendingTopic,pendingOutcome,estimate,mapping);var context=await f.Db.StudentLearningContexts.SingleAsync();
        context.ReplaceSelections(context.CoursePreferences,
        [StudentTopicState.Create(context.Id,completedTopic.Id,DeclaredTopicStatus.Studied,f.User.UserId.Value),
         StudentTopicState.Create(context.Id,pendingTopic.Id,DeclaredTopicStatus.NeedsReview,f.User.UserId.Value)],true);
        await f.Db.SaveChangesAsync();var preview=await service.PreviewAsync(Input,default);
        Assert.True(preview.CanCreate);Assert.All(preview.Schedule.Tasks,x=>Assert.Equal(pendingTopic.Id,x.Outcome.TopicId));
        Assert.DoesNotContain(preview.Schedule.Tasks,x=>x.Outcome.OutcomeId==existing.Id);
        Assert.Single(await f.Db.StudyPlanRevisions.Where(x=>x.IsActive).ToArrayAsync());
        Assert.Equal(existingTasks,JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().ToArrayAsync()));
        context.ReplaceSelections(context.CoursePreferences,
        [StudentTopicState.Create(context.Id,completedTopic.Id,DeclaredTopicStatus.Studied,f.User.UserId.Value),
         StudentTopicState.Create(context.Id,pendingTopic.Id,DeclaredTopicStatus.Studied,f.User.UserId.Value)],true);
        await f.Db.SaveChangesAsync();var allDone=await service.PreviewAsync(Input,default);
        Assert.False(allDone.CanCreate);Assert.Empty(allDone.Issues);
    }
    [Fact]
    public async Task ChangedWeeklyDraftOrEstimateRejectsOldPreview_AndIncompleteCurriculumBlocksSaving()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var preview=await service.PreviewAsync(Input,default);
        var estimate=await f.Db.Set<OutcomeDurationEstimate>().SingleAsync();estimate.Withdraw();await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(()=>service.CreateAsync(new("Yıllık plan",Input,preview.Fingerprint),default));
        var missing=await service.PreviewAsync(Input,default);Assert.False(missing.CanCreate);Assert.NotEmpty(missing.Issues);
        Assert.Single(await f.Db.StudyPlanRevisions.ToArrayAsync());
        var weekly=await f.Db.Set<WeeklyStudyDraft>().SingleAsync();weekly.Replace(weekly.TimeZoneId,[]);await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(()=>service.PreviewAsync(Input,default));
    }
    [Fact]
    public async Task CapacityShortfallRequiresChangedDatesOrHours_NotSilentPartialPlan()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var outcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();var estimate=OutcomeDurationEstimate.Create(outcome.Id,2,30,30,30,"ReviewedStudy","Medium","Kapasite testi",f.User.UserId);estimate.Publish();f.Db.Add(estimate);await f.Db.SaveChangesAsync();var shortRequest=Input with {EndDate=Input.StartDate};
        var preview=await service.PreviewAsync(shortRequest,default);Assert.False(preview.CanCreate);Assert.Equal(30,preview.Schedule.Lessons[0].RemainingMinutes);
        await Assert.ThrowsAsync<ArgumentException>(()=>service.CreateAsync(new("Eksik plan",shortRequest,preview.Fingerprint),default));
        var extended=await service.PreviewAsync(shortRequest with {EndDate=preview.Schedule.RecommendedEndDate!.Value},default);Assert.True(extended.CanCreate);
        f.User.Roles=["Teacher"];await Assert.ThrowsAsync<BusinessRuleException>(()=>service.PreviewAsync(Input,default));
    }
    // User decision 15.11.2026: a plan may cover only part of the way to the exam; what does not fit is planned later.
    [Fact]
    public async Task APlanForPartOfTheWayIsCreatedAlthoughTheLessonsDoNotFinish_AndRemembersIt()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var outcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();var estimate=OutcomeDurationEstimate.Create(outcome.Id,2,30,30,30,"ReviewedStudy","Medium","Kısmi plan testi",f.User.UserId);estimate.Publish();f.Db.Add(estimate);await f.Db.SaveChangesAsync();
        var whole=Input with {EndDate=Input.StartDate};var part=whole with {Partial=true};
        Assert.False((await service.PreviewAsync(whole,default)).CanCreate);
        var preview=await service.PreviewAsync(part,default);Assert.True(preview.CanCreate);Assert.Equal(30,preview.Schedule.Lessons[0].RemainingMinutes);
        var created=await service.CreateAsync(new("Bu hafta",part,preview.Fingerprint),default);f.Db.ChangeTracker.Clear();
        var source=(await f.Db.StudyPlanRevisions.AsNoTracking().SingleAsync(x=>x.Id==created.Id)).WeeklySource!;
        Assert.True(source.Partial);Assert.Equal(part.EndDate,source.EndDate);
        // A request without the new choices is written as before, so plans previewed by an older client keep their fingerprint.
        var json=System.Text.Json.JsonSerializer.Serialize(whole);Assert.DoesNotContain("Partial",json);Assert.DoesNotContain("LeaveUnfinished",json);
        Assert.Contains("\"Partial\":true",System.Text.Json.JsonSerializer.Serialize(part with {LeaveUnfinished=true}));
        // A source saved before this choice existed reads as a plan to the exam.
        var old=System.Text.Json.JsonSerializer.Deserialize<WeeklyPlanSource>("{\"DraftVersion\":1,\"LearningContextVersion\":null,\"StartDate\":\"2027-05-24\",\"EndDate\":\"2027-06-01\",\"ReuseFreedSlots\":true,\"Fingerprint\":\"x\",\"ActiveRevisionId\":null,\"ActiveRevisionVersion\":null,\"TimeZoneId\":\"Europe/Istanbul\"}")!;
        Assert.False(old.Partial);
    }
    // User decision 15.11.2026: when a plan is continued, the topics of untouched past tasks come first unless the user leaves them out.
    [Fact]
    public async Task UntouchedPastWorkIsPlannedAgainUnlessTheUserLeavesItOut()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var old=await f.Db.StudyPlanRevisions.SingleAsync(x=>x.IsActive);
        var outcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();var estimate=await f.Db.Set<OutcomeDurationEstimate>().SingleAsync();var topic=await f.Db.StudyCatalogTopics.SingleAsync();
        var missed=StudyPlanTask.Create(old,Input.StartDate.AddDays(-3),"Kaçan çalışma",15,topic.Id);f.Db.Add(missed);f.Db.Add(StudyPlanTaskOutcome.Create(missed.Id,outcome.Id,estimate.Id,15,"Catalog"));await f.Db.SaveChangesAsync();
        var again=await service.PreviewAsync(Input,default);Assert.Contains(again.Schedule.Tasks,x=>x.Outcome.OutcomeId==outcome.Id);
        var left=await service.PreviewAsync(Input with {Partial=true,LeaveUnfinished=true},default);Assert.DoesNotContain(left.Schedule.Tasks,x=>x.Outcome.OutcomeId==outcome.Id);
        // Asked again at the next plan: nothing was marked on the topic itself.
        Assert.Contains((await service.PreviewAsync(Input,default)).Schedule.Tasks,x=>x.Outcome.OutcomeId==outcome.Id);
    }
    // User decision 15.11.2026: "Gelecek haftayı ekle" leaves the rest of the current week as it is and adds new work after it.
    [Fact]
    public async Task ContinuingAPlanKeepsTheRestOfTheWeekInPlaceAndPlansNewWorkAfterIt()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var old=await f.Db.StudyPlanRevisions.SingleAsync(x=>x.IsActive);
        var outcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();var estimate=await f.Db.Set<OutcomeDurationEstimate>().SingleAsync();var topic=await f.Db.StudyCatalogTopics.SingleAsync();
        var waiting=StudyPlanTask.Create(old,Input.StartDate,"Bu haftanın çalışması",15,topic.Id);waiting.SetWeeklyPlacement(topic.LessonId,"Matematik",1080);f.Db.Add(waiting);
        f.Db.Add(StudyPlanTaskOutcome.Create(waiting.Id,outcome.Id,estimate.Id,15,"Catalog"));await f.Db.SaveChangesAsync();
        // Without the choice the waiting task is not carried: its topic is planned afresh from the first day.
        var afresh=await service.PreviewAsync(Input,default);Assert.Contains(afresh.Schedule.Tasks,x=>x.Date==Input.StartDate);
        var request=Input with {KeepUntil=Input.StartDate,Partial=true};
        var preview=await service.PreviewAsync(request,default);Assert.True(preview.CanCreate);
        var kept=Assert.Single(preview.ProtectedTasks!,x=>x.Title=="Bu haftanın çalışması");Assert.Equal((Input.StartDate,(int?)1080,15),(kept.Date,kept.StartMinute,kept.Minutes));
        // The kept day takes nothing new, and what the kept task already covers is not planned twice.
        Assert.DoesNotContain(preview.Schedule.Tasks,x=>x.Date<=Input.StartDate);
        Assert.Equal(15,preview.Schedule.Tasks.Sum(x=>x.Minutes));
        var created=await service.CreateAsync(new("Gelecek hafta",request,preview.Fingerprint),default);
        var copy=await f.Db.StudyPlanTasks.AsNoTracking().SingleAsync(x=>x.RevisionId==created.Id&&x.Title=="Bu haftanın çalışması");
        Assert.Equal((Input.StartDate,(int?)1080,15),(copy.PlannedDate,copy.PlannedStartMinute,copy.PlannedMinutes));
        // Rehearsal 15.11.2026: a kept task is not a continuation of started work. Otherwise the next plan would have to
        // carry it even when the user leaves untouched past work out.
        Assert.Null(copy.PredecessorTaskId);Assert.Null(copy.OriginalTaskId);
        Assert.Equal(15,await f.Db.Set<StudyPlanTaskOutcome>().Where(x=>x.TaskId==copy.Id).SumAsync(x=>x.AllocatedMinutes));
        Assert.DoesNotContain("KeepUntil",System.Text.Json.JsonSerializer.Serialize(Input));
    }
    // Roadmap D1: creating a plan shares the catalog lock with other plans (only catalog changes take it exclusively),
    // so one student's plan no longer waits for every other student's plan.
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task PlansOfDifferentStudentsDoNotQueueBehindEachOther()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();var f=pg.Data;var service=await Seed(f);var preview=await service.PreviewAsync(Input,default);
        await using var other=new CoachingDbContext(pg.Options);await other.Database.OpenConnectionAsync();
        await other.Database.ExecuteSqlRawAsync("SELECT pg_advisory_lock_shared(4188, 100)");
        try
        {
            var creating=service.CreateAsync(new("Eşzamanlı plan",Input,preview.Fingerprint),default);
            Assert.Same(creating,await Task.WhenAny(creating,Task.Delay(TimeSpan.FromSeconds(20))));
            Assert.True(await pg.Db.StudyPlanRevisions.AnyAsync(x=>x.Id==creating.Result.Id));
        }
        finally { await other.Database.ExecuteSqlRawAsync("SELECT pg_advisory_unlock_all()"); }
    }
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task ChangedCalendarCannotBePublished_AndWeeklyPlanCannotBeFlattenedByManualReplacement()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();var f=pg.Data;var service=await Seed(f);var preview=await service.PreviewAsync(Input,default);
        var created=await service.CreateAsync(new("Yıllık plan",Input,preview.Fingerprint),default);
        var access=new CoachingAccessPolicy(f.User);var manual=new CoachingManualStudyPlanService(f.Db,access,new CoachingAutomaticStudyPlanPreviewService(f.Db,access, curriculum: CurriculumMirror.ExamsOf(f.Db)),new CurriculumManagementTests.NoopPublisher(), curriculum: CurriculumMirror.ExamsOf(f.Db));
        var read=(await manual.GetAsync(created.Id))!;Assert.Equal(1080,read.Tasks[0].PlannedStartMinute);
        var weekly=await f.Db.Set<WeeklyStudyDraft>().SingleAsync();weekly.Replace(weekly.TimeZoneId,weekly.Slots.Select(x=>x with {DurationMinutes=60}).ToArray());await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(()=>manual.PublishAsync(created.Id,created.Version));
        Assert.NotEqual(created.Id,(await f.Db.StudyPlanRevisions.SingleAsync(x=>x.IsActive)).Id);
    }
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task PublishPreservesCompletedHistory_AndPinnedWorkReservesItsExactTime()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();var f=pg.Data;var service=await Seed(f);
        var old=await f.Db.StudyPlanRevisions.SingleAsync(x=>x.IsActive);var topic=await f.Db.StudyCatalogTopics.SingleAsync();
        var pinned=StudyPlanTask.Create(old,Input.StartDate,"Sabit görev",15,topic.Id,true);pinned.SetWeeklyPlacement(topic.LessonId,"Matematik",1080);f.Db.Add(pinned);await f.Db.SaveChangesAsync();
        var before=JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().Where(x=>x.IsCompleted).ToArrayAsync());
        var preview=await service.PreviewAsync(Input with {EndDate=new(2027,6,7)},default);Assert.True(preview.CanCreate);Assert.Equal(1095,preview.Schedule.Tasks[0].StartMinute);Assert.Equal(1,preview.ProtectedTaskCount);
        var created=await service.CreateAsync(new("Korumalı plan",preview.Request,preview.Fingerprint),default);var access=new CoachingAccessPolicy(f.User);
        var manual=new CoachingManualStudyPlanService(f.Db,access,new CoachingAutomaticStudyPlanPreviewService(f.Db,access, curriculum: CurriculumMirror.ExamsOf(f.Db)),new CurriculumManagementTests.NoopPublisher(), curriculum: CurriculumMirror.ExamsOf(f.Db));
        var published=await manual.PublishAsync(created.Id,created.Version);Assert.Equal(StudyPlanStatus.Active,published.Status);Assert.NotNull(published.WeeklySource);
        Assert.Equal(before,JsonSerializer.Serialize(await f.Db.StudyPlanTasks.AsNoTracking().Where(x=>x.IsCompleted).ToArrayAsync()));
        var copied=Assert.Single(published.Tasks.Where(x=>x.IsPinned));Assert.False(copied.IsCompleted);Assert.Equal(1080,copied.PlannedStartMinute);
        Assert.Equal(StudyPlanStatus.Archived,(await f.Db.StudyPlanRevisions.AsNoTracking().SingleAsync(x=>x.Id==old.Id)).Status);
        var later=published.Tasks.First(x=>!x.IsPinned&&x.PlannedDate>Input.StartDate);
        await Assert.ThrowsAsync<BusinessRuleException>(()=>manual.RescheduleTaskAsync(created.Id,later.Id,published.Version,Input.StartDate));
    }
    [Fact]
    public async Task PinnedOutcomeMinutesAreNotPlannedTwice()
    {
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var old=await f.Db.StudyPlanRevisions.SingleAsync(x=>x.IsActive);
        var outcome=await f.Db.Set<StudyCatalogOutcome>().SingleAsync();var estimate=await f.Db.Set<OutcomeDurationEstimate>().SingleAsync();var topic=await f.Db.StudyCatalogTopics.SingleAsync();
        var pinned=StudyPlanTask.Create(old,Input.StartDate,"Sabit kazanım",15,topic.Id,true);pinned.SetWeeklyPlacement(topic.LessonId,"Matematik",1080);f.Db.Add(pinned);f.Db.Add(StudyPlanTaskOutcome.Create(pinned.Id,outcome.Id,estimate.Id,15,"Catalog"));await f.Db.SaveChangesAsync();
        var preview=await service.PreviewAsync(Input,default);Assert.True(preview.CanCreate);Assert.Equal(15,preview.Schedule.Tasks.Sum(x=>x.Minutes));Assert.Equal(30,preview.Schedule.Lessons[0].ScheduledMinutes);
        var created=await service.CreateAsync(new("Tekrarsız plan",Input,preview.Fingerprint),default);var ids=await f.Db.StudyPlanTasks.Where(x=>x.RevisionId==created.Id).Select(x=>x.Id).ToArrayAsync();
        Assert.Equal(30,await f.Db.Set<StudyPlanTaskOutcome>().Where(x=>Enumerable.Contains(ids,x.TaskId)).SumAsync(x=>x.AllocatedMinutes));
    }
    [Fact]
    public async Task SavedPlansAreInTurkeyTime()
    {
        // E3 #34 (06.11.2026): the weekly draft and so every plan made from it is in Europe/Istanbul; no other zone is stored.
        await using var f=new CurriculumManagementTests.Fixture();var service=await Seed(f);var weekly=await f.Db.Set<WeeklyStudyDraft>().SingleAsync();
        Assert.Throws<ArgumentException>(()=>weekly.Replace("UTC",weekly.Slots));
        var input=Input with {ExpectedWeeklyDraftVersion=weekly.Version};var preview=await service.PreviewAsync(input,default);var created=await service.CreateAsync(new("Saat dilimi",input,preview.Fingerprint),default);
        Assert.Equal("Europe/Istanbul",preview.TimeZoneId);
        Assert.Equal("Europe/Istanbul",(await f.Db.StudyPlanRevisions.SingleAsync(x=>x.Id==created.Id)).WeeklySource!.TimeZoneId);
    }
    [CurriculumPostgresTests.LocalPostgresFact]
    public async Task DatabaseRejectsPartialWeeklyPlacement()
    {
        await using var pg=await CurriculumPostgresTests.Pg.Create();await pg.Data.Seed();var task=await pg.Db.StudyPlanTasks.SingleAsync();var lesson=Guid.NewGuid();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>pg.Db.Database.ExecuteSqlInterpolatedAsync($"UPDATE coaching.study_plan_tasks SET \"WeeklyLessonId\"={lesson},\"LessonNameSnapshot\"='Matematik' WHERE \"Id\"={task.Id}"));
    }
}
