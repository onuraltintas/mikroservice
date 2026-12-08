using Coaching.Application.StudyPlanning;
using Coaching.Domain.Entities;

namespace Coaching.Curriculum.IntegrationTests;

public sealed class OutcomeScopeAllocationTests
{
    [Fact]
    public void SavedLinksKeepTopicEstimateAndTextAcrossSeveralTasksAndOutcomes()
    {
        var revision=StudyPlanRevision.Create(Guid.NewGuid(),Guid.NewGuid(),1,"Kapsam testi");
        var a=Guid.NewGuid();var b=Guid.NewGuid();var outcome=Guid.NewGuid();var other=Guid.NewGuid();var estimate=Guid.NewGuid();
        var tasks=new[]{StudyPlanTask.Create(revision,new(2027,5,24),"İlk bölüm",30,a),
            StudyPlanTask.Create(revision,new(2027,5,25),"İkinci bölüm",20,b),
            StudyPlanTask.Create(revision,new(2027,5,26),"İkinci bölüm devam",20,b)};
        var links=StudyOutcomeAllocation.Allocate(tasks,[
            new(a,outcome,estimate,20,"Catalog","T.8.3.17","Ana fikir",true),
            new(a,other,Guid.NewGuid(),10,"StudentOverride","T.8.3.18","Yardımcı fikir",true),
            new(b,outcome,estimate,40,"Catalog","T.8.3.17","Ana fikir",true)]);
        Assert.Equal(70,links.Sum(x=>x.AllocatedMinutes));Assert.Equal(4,links.Count);
        Assert.Equal(30,links.Where(x=>x.TaskId==tasks[0].Id).Sum(x=>x.AllocatedMinutes));
        Assert.All(links.Where(x=>x.OutcomeId==outcome),x=>{Assert.Equal(estimate,x.EstimateId);Assert.Equal("T.8.3.17",x.CodeSnapshot);Assert.Equal("Ana fikir",x.NameSnapshot);});
        Assert.Contains(links,x=>x.OutcomeId==other&&x.Origin=="StudentOverride");
    }

    [Fact]
    public void SharedOutcomeRetainsBothTopicPortionsWithoutDoubleCounting()
    {
        var outcome=Guid.NewGuid();var estimate=Guid.NewGuid();var first=Guid.NewGuid();var second=Guid.NewGuid();
        var portions=StudyOutcomeAllocation.Deduplicate([
            new(first,outcome,estimate,20,"Catalog",IsTopicShare:true),
            new(second,outcome,estimate,40,"Catalog",IsTopicShare:true)]);
        Assert.Equal(2,portions.Count);Assert.Equal(60,portions.Sum(x=>x.Minutes));
        Assert.Equal(new[]{first,second},portions.Select(x=>x.TopicId));
    }

    [Fact]
    public void LegacyWholeOutcomeStillDeduplicates_AndConflictingVersionsAreRejected()
    {
        var item=new ResolvedStudyOutcome(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),60,"Catalog");
        Assert.Single(StudyOutcomeAllocation.Deduplicate([item,item with {TopicId=Guid.NewGuid()}]));
        Assert.Throws<ArgumentException>(()=>StudyOutcomeAllocation.Deduplicate([item,item with {Minutes=30}]));
        Assert.Throws<ArgumentException>(()=>StudyOutcomeAllocation.Deduplicate([
            item with {IsTopicShare=true},item with {TopicId=Guid.NewGuid(),EstimateId=Guid.NewGuid(),IsTopicShare=true}]));
        Assert.Throws<ArgumentException>(()=>StudyOutcomeAllocation.Deduplicate([item,item with {TopicId=Guid.NewGuid(),IsTopicShare=true}]));
    }

    [Fact]
    public void SharedOutcomeSchedulesBothSectionsWithTheirOwnTopicNames()
    {
        var lesson=Guid.NewGuid();var outcome=Guid.NewGuid();var estimate=Guid.NewGuid();var a=Guid.NewGuid();var b=Guid.NewGuid();
        var date=new DateOnly(2027,5,24);
        var result=WeeklyOutcomeScheduler.Build(date,date,
            [new(Guid.NewGuid(),lesson,"Türkçe","LGS",DayOfWeek.Monday,1080,60)],
            [new(lesson,"Türkçe",[new(a,"Paragrafta Anlam 1",outcome,"T.8.3.17","Ana fikir",estimate,2,20),
                new(b,"Paragrafta Anlam 2",outcome,"T.8.3.17","Ana fikir",estimate,2,40)])],false,[]);
        Assert.Equal(60,result.Tasks.Sum(x=>x.Minutes));
        Assert.Contains(result.Tasks,x=>x.Outcome.TopicId==a);
        Assert.Contains(result.Tasks,x=>x.Outcome.TopicId==b);
    }
}
