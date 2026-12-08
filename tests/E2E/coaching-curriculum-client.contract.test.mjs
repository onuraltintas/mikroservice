import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// ADR-003 B3.1: Koçluk reads the curriculum and the targets from the curriculum service through the shared client.
const read = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

test('Koçluk registers the shared curriculum client and its image builds with it', () => {
  assert.match(read('services/coaching-service/Coaching.Infrastructure/Coaching.Infrastructure.csproj'),
    /EduPlatform\.Shared\.Curriculum\\EduPlatform\.Shared\.Curriculum\.csproj/);
  const di = read('services/coaching-service/Coaching.Infrastructure/DependencyInjection.cs');
  assert.match(di, /services\.AddCurriculumClient\(configuration, refreshCache: configuration\.GetValue\("Curriculum:Client:RefreshCache", false\)\)/);
  assert.match(read('services/coaching-service/Dockerfile'), /COPY \["shared\/EduPlatform\.Shared\.Curriculum\/EduPlatform\.Shared\.Curriculum\.csproj"/);
  const overlay = read('docker-compose.curriculum.yml');
  assert.match(overlay, /Services__CurriculumService=http:\/\/curriculum-service:8080/);
  assert.match(overlay, /Curriculum__Client__RefreshCache=true/);
  // A service's own clock is kept (Koçluk's tests replace it).
  assert.match(read('shared/EduPlatform.Shared.Curriculum/CurriculumClientRegistration.cs'), /TryAddSingleton\(TimeProvider\.System\)/);
});

test('Koçluk tests have an in-memory curriculum service that answers with the curriculum service\'s own readers', () => {
  const fake = read('tests/Shared.Curriculum.Testing/InMemoryCurriculumClient.cs');
  assert.match(fake, /public sealed class InMemoryCurriculumClient : ICurriculumClient/);
  // B3.2b: an in-memory curriculum database read by the real TargetReader (scoring with ScoreCalculator) and TargetListReader.
  assert.match(fake, /TargetReader Targets => new\(Db\)/);
  assert.match(fake, /TargetListReader Lists => new\(Db\)/);
  assert.match(fake, /Targets\.ScoreAsync\(/);
  for (const project of ['tests/Integration/Coaching.Curriculum.IntegrationTests/Coaching.Curriculum.IntegrationTests.csproj',
    'tests/Integration/Identity.API.IntegrationTests/Identity.API.IntegrationTests.csproj'])
    assert.match(read(project), /Shared\.Curriculum\.Testing\/Shared\.Curriculum\.Testing\.csproj/, project);
  assert.match(read('EduPlatform.sln'), /Shared\.Curriculum\.Testing\.csproj/);
  assert.match(read('.github/workflows/ci.yml'), /node --test tests\/E2E\/coaching-curriculum-client\.contract\.test\.mjs/);
});

test('B3.2: Koçluk scores through the curriculum service and no longer keeps score model administration', () => {
  const service = read('services/coaching-service/Coaching.Infrastructure/Management/CoachingScoreEstimateService.cs');
  assert.match(service, /curriculum\.ListScoreModelsAsync\(ct\)/);
  assert.match(service, /curriculum\.ScoreAsync\(/);
  assert.doesNotMatch(service, /Set<CoachingScoreModel>|ApplyAsync\(|PreviewAsync\(|RestoreAsync\(/);
  assert.doesNotMatch(read('services/coaching-service/Coaching.API/Controllers/CoachingScoreEstimateController.cs'), /CoachingScoreModelsAdminController/);
  const panel = read('clients/admin-panel/src/app/features/dashboard/pages/coaching-score-models.ts');
  assert.match(panel, /\/curriculum\/v1\/management\/score-models/);
  assert.doesNotMatch(panel, /coaching-admin\/score-models/);
});

test('B3.2b: Koçluk reads schools and programmes from the curriculum service and keeps only the goal\'s target id', () => {
  // The services students and teachers use read no target table of Koçluk's; the catalog admin and import code goes in B4.
  for (const path of [
    'services/coaching-service/Coaching.Infrastructure/Profiles/CoachingStudentOnboardingService.cs',
    'services/coaching-service/Coaching.Infrastructure/Profiles/CoachingProfileStore.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingGoalTargetService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/GoalExamFit.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingPracticeProgressService.cs',
    'services/coaching-service/Coaching.Infrastructure/Management/CoachingScoreEstimateService.cs',
    'services/coaching-service/Coaching.API/Controllers/StudentPrimaryGoalController.cs',
    'services/coaching-service/Coaching.API/Controllers/TargetAdmissionsController.cs']) {
    const source = read(path);
    assert.doesNotMatch(source, /TargetSchools|TargetUniversityPrograms|Set<Target(School|UniversityProgram|CatalogEntry)>/, path);
    assert.match(source, /ResolveTargetsAsync|SearchAdmissionsAsync|ICurriculumClient/, path);
  }
  const onboarding = read('services/coaching-service/Coaching.Infrastructure/Profiles/CoachingStudentOnboardingService.cs');
  for (const list of ['SchoolCitiesAsync', 'SchoolTypesAsync', 'SchoolListAsync', 'ProgramCitiesAsync', 'UniversitiesAsync', 'ProgramListAsync', 'ProgramFieldsAsync'])
    assert.match(onboarding, new RegExp(`curriculum\\.${list}\\(`), list);
  // The goal keeps the target's id with no foreign key to Koçluk's old copy.
  assert.doesNotMatch(read('services/coaching-service/Coaching.Infrastructure/Configurations/AcademicGoalConfiguration.cs'), /HasOne<Target/);
  const migration = read('services/coaching-service/Coaching.Infrastructure/Data/Migrations/20261208100000_GoalTargetsWithoutCatalogLinks.cs');
  assert.match(migration, /DROP CONSTRAINT IF EXISTS "FK_academic_goals_target_catalog_target_school_id"/);
  assert.match(migration, /DROP CONSTRAINT IF EXISTS "FK_academic_goals_target_catalog_target_university_program_id"/);
  // The curriculum service serves the wizard's lists; the panel edits programmes there and never deletes them.
  const endpoints = read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs');
  assert.match(endpoints, /MapGroup\("\/targets\/lists"\)/);
  const panel = read('clients/admin-panel/src/app/core/services/coaching-catalog-admin.service.ts');
  assert.match(panel, /\/curriculum\/v1\/management\/targets\/programs/);
  assert.doesNotMatch(panel, /deleteProgram/);
});

test('B3.3: Koçluk reads exams and their sessions from the curriculum service', () => {
  const sessions = read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingExamSessions.cs');
  assert.match(sessions, /curriculum\.ListExamSessionsAsync\(ct\)/);
  assert.match(sessions, /curriculum\.ListExamsAsync\(ct\)/);
  for (const path of [
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingExamSessions.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingLearningSetupService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingWeeklyOutcomePlanService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudentTodayService.cs',
    'services/coaching-service/Coaching.Infrastructure/Profiles/CoachingStudentOnboardingService.cs',
    'services/coaching-service/Coaching.API/Controllers/CoachingCatalogLookupsController.cs'])
    assert.doesNotMatch(read(path), /StudyCatalogExamSession\b|Include\(x ?=> ?x\.Sessions\)/, path);
  assert.doesNotMatch(read('services/coaching-service/Coaching.API/Controllers/CoachingCatalogLookupsController.cs'), /CoachingDbContext/);
  // Tests still seeding Koçluk's exam and catalog tables read them through the in-memory curriculum service until B4 removes the table.
  assert.match(read('tests/Integration/Coaching.Curriculum.IntegrationTests/CurriculumMirror.cs'), /BeforeRead = \(\) => curriculum\.SyncCatalogFrom\(db\)/);
});

test('B3.4a: the study settings read programmes, lessons and topics from the curriculum service', () => {
  const setup = read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingLearningSetupService.cs');
  assert.doesNotMatch(setup, /StudyCatalogLessons|StudyCatalogTopics|StudyCatalogUnits|CurriculumVersions|YksCatalogEligibility|CatalogUnitOrder/);
  assert.match(setup, /new CoachingStudyCatalog\(/);
  const catalog = read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudyCatalog.cs');
  for (const call of ['ListLessonsAsync(null, null, ct)', 'GetLessonBundleAsync(lessonId, ct)', 'ListCurriculumVersionsAsync(ct)'])
    assert.ok(catalog.includes(`curriculum.${call}`), call);
  // The old rules: YÖKDİL by field, YKS by score-type scope, leaf topics under active units and upper topics, unit ranks.
  assert.match(catalog, /StartsWith\("YOKDIL_"/);
  assert.match(catalog, /s\.ScoreType == c\.PrimaryScoreType/);
  assert.match(catalog, /parents\.Contains\(t\.Id\)/);
  assert.match(read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs'), /service\.MapGet\("\/curriculum-versions"/);
  assert.match(read('shared/EduPlatform.Shared.Curriculum/CurriculumModels.cs'), /string\? SourceId = null\)/);
});

test('B3.4b: topic search, practice exams, resources, reports, manual plans, practice advice and the data export read the curriculum service', () => {
  for (const path of [
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingTopicSearchService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudentExamService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudentResourceService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudentStudyReportService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingManualStudyPlanService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingPracticeAdaptationService.cs',
    'services/coaching-service/Coaching.Infrastructure/Repositories/CoachingDataExportRepository.cs']) {
    const source = read(path);
    // Outcomes are B3.4c's.\n    assert.doesNotMatch(source, /StudyCatalog(Lessons|Topics|Units|Exam)\b|CatalogUnitOrder/, path);
    assert.match(source, /ICurriculumClient/, path);
  }
  // A missing curriculum service leaves only the topic names out of the personal data export.
  assert.match(read('services/coaching-service/Coaching.Infrastructure/Repositories/CoachingDataExportRepository.cs'), /catch \(CurriculumUnavailableException\)/);
});

test('B3.4c: the weekly plan, the automatic plan and the student outcome list read outcomes, estimates and shares from the curriculum service', () => {
  for (const path of [
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingWeeklyOutcomePlanService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingAutomaticStudyPlanPreviewService.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingCompletedOutcomeCredits.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/StudyPlanOutcomeReader.cs',
    'services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingManualStudyPlanService.cs',
    'services/coaching-service/Coaching.API/Controllers/StudyOutcomeCatalogController.cs'])
    assert.doesNotMatch(read(path), /StudyCatalog(Lessons|Topics|Units|Outcome|TopicOutcome|YksScope)|OutcomeDurationEstimate|YksCatalogEligibility|CatalogUnitOrder/, path);
  const catalog = read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingStudyCatalog.cs');
  // The plan's old rules: the programme covers the year and is the lesson's; the YKS scope may exclude an outcome; latest published estimate.
  assert.match(catalog, /edition\.AcademicYearStart > year \|\| edition\.AcademicYearEnd < year/);
  assert.match(catalog, /!s\.ExcludedOutcomeIds\.Contains\(outcome\.Id\)/);
  assert.match(catalog, /MaxBy\(e => e\.Number\)/);
  // The curriculum service gives the programmes of linked outcomes and every share of the bundle's estimates.
  const reader = read('services/curriculum-service/Curriculum.Infrastructure/CurriculumReader.cs');
  assert.match(reader, /editionIds\.Contains\(edition\.Id\)\)\)/);
  assert.match(reader, /topicIds\.Contains\(share\.TopicId\) \|\| estimateIds\.Contains\(share\.EstimateId\)/);
  assert.match(read('services/curriculum-service/Curriculum.API/CurriculumEndpoints.cs'), /service\.MapPost\("\/outcomes\/resolve"/);
  // Plans and the personal export stay readable while the curriculum service is down.
  assert.match(read('services/coaching-service/Coaching.Infrastructure/StudyPlanning/CoachingManualStudyPlanService.cs'), /keepAll: true/);
});

test('B3.5: the student data keeps curriculum ids without database links to Koçluk\'s old copy', () => {
  const configs = ['LearningContextConfigurations.cs', 'StudyOutcomeConfigurations.cs', 'StudyPlanConfigurations.cs']
    .map(name => read(`services/coaching-service/Coaching.Infrastructure/Data/Configurations/${name}`)).join('\n');
  // Only the old copy's own tables (B4 removes them) still link to each other.
  for (const owner of ['StudentLearningContext', 'StudentCoursePreference', 'StudentTopicState', 'StudyPlanTaskOutcome'])
    assert.doesNotMatch(configs.split(`IEntityTypeConfiguration<${owner}>`)[1].split('IEntityTypeConfiguration<')[0],
      /HasOne<(StudyCatalog\w*|CurriculumVersion|OutcomeDurationEstimate)>/, owner);
  assert.doesNotMatch(read('services/coaching-service/Coaching.Infrastructure/Data/Configurations/StudyPlanConfigurations.cs'), /HasOne<StudyCatalogTopic>/);
  const migration = read('services/coaching-service/Coaching.Infrastructure/Data/Migrations/20261208110000_StudentDataWithoutCatalogLinks.cs');
  assert.match(migration, /c\.contype = 'f'/);
  for (const table of ['student_course_preferences', 'student_learning_contexts', 'student_topic_states', 'study_plan_tasks', 'study_plan_task_outcomes'])
    assert.ok(migration.includes(`'coaching.${table}'::regclass`), table);
  assert.match(migration, /DROP TRIGGER IF EXISTS guard_exam_catalog_references ON coaching\.exam_results/);
});
