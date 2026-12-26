using System.Text.Json;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SpeedReading.Application.ExerciseSessions;
using SpeedReading.Application.Content;
using SpeedReading.Domain.Assessment;
using SpeedReading.Domain.Catalog;
using SpeedReading.Domain.Gamification;
using SpeedReading.Domain.Sessions;
using SpeedReading.Domain.Vocabulary;
using OwnedExerciseSessionStatus = SpeedReading.Domain.Sessions.ExerciseSessionStatus;

namespace SpeedReading.Infrastructure.Persistence;

/// <summary>
/// Core exercise/session use case backed only by the owned Speed Reading
/// database. Verified completion also updates gamification in the same unit of work.
/// </summary>
internal sealed partial class OwnedSpeedReadingExerciseSessions(
    OwnedSpeedReadingDbContext db) : ISpeedReadingExerciseSessions
{
    private const string TimeoutAnswer = "__timeout__";
    private const int MaxCompletionConflictRetries = 2;
    private const int MaxPauseConflictRetries = 1;
    private const int MaxActionConflictRetries = 2;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> ReadingExerciseTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "SpeedReading",
        "RSVP",
        "Comprehension",
        "FreeReading",
        "Chunking",
        "TextFading",
        "Skimming",
        "Scanning",
        "RegressionReduction",
        "SubvocalizationReduction",
        "AdaptiveFluency"
    };

    public async Task<StartExerciseSessionResponse> StartAsync(
        Guid studentId,
        StartExerciseSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (studentId == Guid.Empty || request.ExerciseId == Guid.Empty)
            throw new ArgumentException("A valid student and exercise are required.");
        var profileAgeGroupId = await GetAgeGroupIdAsync(studentId, cancellationToken);
        Guid? pinnedReadingTextId = null;
        AssessmentContentSnapshot? assessmentSnapshot = null;
        var baselineAttempt = false;
        if (request.AssessmentAttemptId.HasValue)
        {
            var pinnedItem = await (
                from attempt in db.AssessmentAttempts.AsNoTracking()
                join formItem in db.AssessmentAttemptExercises.AsNoTracking()
                    on attempt.Id equals formItem.AssessmentAttemptId
                where attempt.Id == request.AssessmentAttemptId.Value
                    && attempt.StudentId == studentId
                    && attempt.Status == AssessmentAttemptStatus.InProgress
                    && formItem.ExerciseId == request.ExerciseId
                select new { formItem.ReadingTextId, formItem.ContentSnapshotJson, attempt.Phase })
                .SingleOrDefaultAsync(cancellationToken);
            if (pinnedItem is null)
            {
                throw new KeyNotFoundException("Assessment exercise is not part of the active form.");
            }

            pinnedReadingTextId = pinnedItem.ReadingTextId;
            baselineAttempt = pinnedItem.Phase == AssessmentAttemptPhase.Baseline;
            if (baselineAttempt)
                await OwnedSpeedReadingAssessment.EnsureBaselineAvailableAsync(db, studentId, cancellationToken);
            assessmentSnapshot = DeserializeAssessmentSnapshot(pinnedItem.ContentSnapshotJson);
            if (assessmentSnapshot is not null
                && assessmentSnapshot.Exercise.Id != request.ExerciseId)
            {
                throw new InvalidOperationException("Assessment content snapshot does not match the requested exercise.");
            }

        }
        if (request.StudentAssignmentId.HasValue)
        {
            var assignmentMatch = await (
                from studentAssignment in db.StudentAssignments.AsNoTracking()
                join assignment in db.Assignments.AsNoTracking()
                    on studentAssignment.AssignmentId equals assignment.Id
                where studentAssignment.Id == request.StudentAssignmentId.Value
                    && studentAssignment.StudentId == studentId
                    && studentAssignment.IsActive
                    && assignment.IsActive
                    && assignment.ExerciseId == request.ExerciseId
                select new { assignment.ReadingTextId, assignment.DueDate, studentAssignment.IsCompleted })
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new KeyNotFoundException("Assignment not found or does not belong to the student.");
            // Review H5 (finding 20): the due date closes the assignment, and the teacher's chosen text is used
            // whatever text the client asks for.
            if (!assignmentMatch.IsCompleted && assignmentMatch.DueDate < DateTime.UtcNow)
                throw new BusinessRuleException("Assignment.Overdue", "Bu ödevin teslim tarihi geçti. Öğretmeninden yeni bir tarih isteyebilirsin.");
            if (assignmentMatch.ReadingTextId.HasValue && assessmentSnapshot is null)
                pinnedReadingTextId = assignmentMatch.ReadingTextId;
        }

        string exerciseTypeName;
        string exerciseEngineType;
        string configurationJson;
        int difficultyLevel;
        Guid? exerciseAgeGroupId = null;
        var assessmentOnly = false;
        if (assessmentSnapshot is not null)
        {
            exerciseTypeName = assessmentSnapshot.Exercise.TypeName;
            exerciseEngineType = assessmentSnapshot.Exercise.EngineType;
            configurationJson = assessmentSnapshot.Exercise.ConfigurationJson;
            difficultyLevel = assessmentSnapshot.Exercise.DifficultyLevel;
        }
        else
        {
            var exercise = await db.Exercises
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == request.ExerciseId
                    && item.IsActive
                    && !item.IsDeleted, cancellationToken)
                ?? throw new KeyNotFoundException("Exercise not found.");
            assessmentOnly = exercise.IsAssessmentOnly;
            var exerciseType = await db.ExerciseTypes
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == exercise.ExerciseTypeId
                    && item.IsActive
                    && !item.IsDeleted,
                    cancellationToken)
                ?? throw new KeyNotFoundException("Exercise type not found.");
            exerciseTypeName = exerciseType.Name;
            exerciseEngineType = exerciseType.EngineType;
            configurationJson = exercise.ConfigurationJson;
            difficultyLevel = exercise.DifficultyLevel;
            exerciseAgeGroupId = exercise.TargetAgeGroupId;
            profileAgeGroupId ??= exercise.TargetAgeGroupId;
        }

        if (string.IsNullOrWhiteSpace(exerciseEngineType))
        {
            var snapshotConfig = ParseJsonOrEmpty(configurationJson);
            exerciseEngineType = ReadString(snapshotConfig, "engineType")
                ?? ReadString(ReadObject(snapshotConfig, "engineConfig"), "engineType")
                ?? exerciseTypeName;
        }

        async Task ValidateExplicitReadingTextAsync(CancellationToken token)
        {
            if (!request.ReadingTextId.HasValue || assessmentSnapshot is not null)
                return;
            var explicitConfig = ParseJsonOrEmpty(configurationJson);
            var explicitContent = ReadObject(ReadObject(explicitConfig, "engineConfig"), "content");
            var isFreeText = ExerciseConfigurationRules.NormalizeEngineType(exerciseEngineType) == "free_reading";
            var isErrorText = IsEngineType(exerciseEngineType, "error_analysis");
            var errorTextIds = isErrorText ? ErrorAnalysisTextIds(ReadObject(explicitConfig, "engineConfig").ValueKind == JsonValueKind.Object
                ? ReadObject(explicitConfig, "engineConfig") : explicitConfig) : [];
            var isScanText = ExerciseConfigurationRules.NormalizeEngineType(exerciseEngineType) is "scan_find" or "scanning";
            var scanTaskIds = isScanText ? ScanningTaskTextIds(ReadObject(explicitConfig, "engineConfig").ValueKind == JsonValueKind.Object
                ? ReadObject(explicitConfig, "engineConfig") : explicitConfig) : [];
            var usesTextBand = isErrorText || isFreeText || isScanText || IsEngineType(exerciseEngineType, "skimming") || IsEngineType(exerciseEngineType, "reading_comprehension")
                || IsEngineType(exerciseEngineType, "regression_reduction")
                || IsEngineType(exerciseEngineType, "subvocalization_reduction")
                || IsRsvp(exerciseTypeName, exerciseEngineType, explicitConfig)
                || exerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase)
                || exerciseTypeName.Equals("Chunking", StringComparison.OrdinalIgnoreCase);
            var minimumWords = usesTextBand ? ReadPositiveInt(explicitContent, "minWordCount") ?? ReadPositiveInt(ReadObject(explicitConfig, "content"), "minWordCount") ?? 0 : 0;
            var maximumWords = usesTextBand ? ReadPositiveInt(explicitContent, "maxWordCount") ?? ReadPositiveInt(ReadObject(explicitConfig, "content"), "maxWordCount") ?? 0 : 0;
            var strictTextLevel = isErrorText || IsEngineType(exerciseEngineType, "word_highlight") || IsPacedHighlight(new SessionState { EngineType = exerciseEngineType, ExerciseTypeName = exerciseTypeName })
                || IsRsvp(exerciseTypeName, exerciseEngineType, explicitConfig)
                || ExerciseConfigurationRules.NormalizeEngineType(exerciseEngineType) is "reading_comprehension" or "free_reading" or "text_fade" or "regression_reduction" or "subvocalization_reduction" or "skimming" or "scan_find" or "scanning";
            var readingTextMatches = await db.ReadingTexts
                .AsNoTracking()
                .AnyAsync(item => item.Id == request.ReadingTextId.Value
                    && item.IsActive
                    && !item.IsDeleted
                    && (scanTaskIds.Length == 0 || Enumerable.Contains(scanTaskIds, item.Id))
                    && (!isErrorText || Enumerable.Contains(errorTextIds, item.Id) && item.TargetAgeGroupId == profileAgeGroupId
                        && item.ExerciseId == request.ExerciseId)
                    && (!strictTextLevel || item.DifficultyLevel == difficultyLevel)
                    && (!usesTextBand || (item.WordCount >= minimumWords && (maximumWords == 0 || item.WordCount <= maximumWords)))
                    && (!profileAgeGroupId.HasValue
                        || item.TargetAgeGroupId == null
                        || item.TargetAgeGroupId == profileAgeGroupId.Value)
                    && (item.ExerciseId == null || item.ExerciseId == request.ExerciseId), token);
            if (!readingTextMatches)
            {
                throw new KeyNotFoundException("Reading text not found or does not belong to the exercise.");
            }
        }

        var deferExplicitTextValidation = IsEngineType(exerciseEngineType, "text_fade")
            || IsRsvp(exerciseTypeName, exerciseEngineType, ParseJsonOrEmpty(configurationJson));
        if (!deferExplicitTextValidation)
            await ValidateExplicitReadingTextAsync(cancellationToken);

        // Starting a session is retried when a player is refreshed or the
        // browser restores its previous route. Serialize starts for the same
        // student/exercise pair so two tabs cannot both pass the active check
        // before either insert is committed.
        // PostgreSQL is the production provider and gives us a transaction
        // scoped advisory lock for the active-session check. The in-memory
        // provider used by application tests does not implement transactions
        // or SQL commands, so keep the same behavior there without trying to
        // execute provider-specific SQL.
        var isPostgres = db.Database.ProviderName?.Contains(
            "Npgsql",
            StringComparison.OrdinalIgnoreCase) == true;

        // Npgsql uses a retrying execution strategy in production. EF Core
        // requires the transaction and all of its reads/writes to run inside
        // that strategy so a transient failure can be retried safely.
        if (isPostgres)
        {
            var executionStrategy = db.Database.CreateExecutionStrategy();
            return await executionStrategy.ExecuteAsync(
                () => StartSessionWithConcurrencyGuardAsync(cancellationToken));
        }

        return await StartSessionWithConcurrencyGuardAsync(cancellationToken);

        async Task<StartExerciseSessionResponse> StartSessionWithConcurrencyGuardAsync(
            CancellationToken token)
        {
            await using var startTransaction = isPostgres
                ? await db.Database.BeginTransactionAsync(token)
                : null;
            if (startTransaction is not null)
            {
                if (baselineAttempt)
                    await OwnedSpeedReadingProgramAssignmentLock.LockCurrentTransactionAsync(db, studentId, token);
                var startLockKey = $"speed-reading-session:{studentId:N}:{request.ExerciseId:N}";
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtext({startLockKey}))",
                    token);
            }

            if (baselineAttempt)
                await OwnedSpeedReadingAssessment.EnsureBaselineAvailableAsync(db, studentId, token);

            // Re-check completion after taking the same lock as the active-session
            // query. A completion can commit between the initial validation above
            // and this start attempt; without this check a fresh session could be
            // created for an already completed assessment exercise.
            if (request.AssessmentAttemptId.HasValue)
            {
                var alreadyCompleted = await db.ExerciseSessionResults
                    .AsNoTracking()
                    .AnyAsync(item => item.StudentId == studentId
                        && item.ExerciseId == request.ExerciseId
                        && item.AssessmentAttemptId == request.AssessmentAttemptId.Value
                        && item.IsAssessmentMode,
                        token);
                if (alreadyCompleted)
                    throw new BusinessRuleException("Assessment.ExerciseCompleted", "Bu değerlendirme alıştırması zaten tamamlandı.");
            }

            // Reuse the same session when the request carries the identical
            // assignment/assessment context; an unrelated active session must
            // still be rejected. Check all active sessions so a stale duplicate
            // cannot hide an older session with the matching context.
            var activeSessions = await db.ExerciseSessions
                .AsNoTracking()
                .Where(item => item.StudentId == studentId
                    && item.ExerciseId == request.ExerciseId
                    && (item.Status == OwnedExerciseSessionStatus.Active
                        || item.Status == OwnedExerciseSessionStatus.Paused))
                .OrderByDescending(item => item.StartTime)
                .ToListAsync(token);
            var activeSession = activeSessions.FirstOrDefault();
            var matchingSession = activeSessions.FirstOrDefault(item =>
                item.AssessmentAttemptId == request.AssessmentAttemptId
                && item.StudentAssignmentId == request.StudentAssignmentId);
            if (assessmentOnly && !request.AssessmentAttemptId.HasValue && matchingSession is null)
                throw new BusinessRuleException("Exercise.AssessmentOnly", "Bu egzersiz yalnız seviye tespiti kapsamında başlatılabilir.");
            if (matchingSession is not null
                && ((IsTachistoscope(exerciseTypeName, exerciseEngineType, ParseJsonOrEmpty(configurationJson))
                        && DeserializeState(matchingSession.SessionDataJson).Tachistoscope is null)
                    || (IsScanning(new SessionState { EngineType = exerciseEngineType })
                        && DeserializeState(matchingSession.SessionDataJson).ScanningRounds.Count == 0)
                    || (IsPacedHighlight(DeserializeState(matchingSession.SessionDataJson))
                        && DeserializeState(matchingSession.SessionDataJson).GroupingDisplayPaceWpm <= 0)
                    || (IsTextFade(DeserializeState(matchingSession.SessionDataJson))
                        && DeserializeState(matchingSession.SessionDataJson).FadeDisplayPaceWpm <= 0)
                    || (IsRsvp(exerciseTypeName, exerciseEngineType, ParseJsonOrEmpty(configurationJson))
                        && DeserializeState(matchingSession.SessionDataJson).RsvpProtocolVersion is not (1 or 2))
                    || (IsSkimming(new SessionState { EngineType = exerciseEngineType })
                        && DeserializeState(matchingSession.SessionDataJson).SkimmingProtocolVersion != 1)
                    || (IsVisualExpansionExercise(DeserializeState(matchingSession.SessionDataJson))
                        && DeserializeState(matchingSession.SessionDataJson).VisualExpansionProtocolVersion is not (1 or 2))
                    || (IsValidatedFixation(DeserializeState(matchingSession.SessionDataJson))
                        && DeserializeState(matchingSession.SessionDataJson).FixationProtocolVersion is not (1 or 2))))
            {
                // Legacy client-scored attempts cannot be verified by the new round protocol.
                // Preserve their history, but start a fresh authoritative attempt.
                var legacySession = await db.ExerciseSessions.SingleAsync(item => item.Id == matchingSession.Id, token);
                if (legacySession.AssessmentAttemptId.HasValue)
                {
                    var upgradedState = await CreateSessionStateAsync(request.ExerciseId, exerciseTypeName,
                        exerciseEngineType, difficultyLevel, configurationJson, null, assessmentSnapshot,
                        true, request.CustomData, profileAgeGroupId, studentId, token);
                    var restartedAt = DateTime.UtcNow;
                    upgradedState.LastActivityAt = restartedAt;
                    legacySession.RestartForVerification(upgradedState.TotalSteps, upgradedState.TimeLimitSeconds,
                        JsonSerializer.Serialize(upgradedState, JsonOptions), restartedAt);
                    await db.SaveChangesAsync(token);
                    if (startTransaction is not null) await startTransaction.CommitAsync(token);
                    return new StartExerciseSessionResponse(legacySession.Id, legacySession.ExerciseId, exerciseTypeName,
                        Application.ExerciseSessions.ExerciseSessionStatus.Active, legacySession.StartTime,
                        legacySession.TotalSteps, ToPublicJson(upgradedState),
                        SpeedReadingContentSecurity.SanitizeFocusAssessmentJson(ParseJsonOrEmpty(configurationJson)));
                }
                legacySession.Abandon(DateTime.UtcNow);
                await db.SaveChangesAsync(token);
                activeSessions.Remove(matchingSession);
                matchingSession = null;
                activeSession = activeSessions.FirstOrDefault();
            }
            if (matchingSession is not null)
            {
                var existingState = DeserializeState(matchingSession.SessionDataJson);
                if (existingState.Tachistoscope is { PresentedAt: not null } pending)
                {
                    pending.LastStimulus = pending.ExpectedStimulus;
                    pending.ExpectedStimulus = string.Empty;
                    pending.PresentedAt = null;
                    var tracked = await db.ExerciseSessions.SingleAsync(item => item.Id == matchingSession.Id, token);
                    tracked.SetState(JsonSerializer.Serialize(existingState, JsonOptions), tracked.CustomDataJson);
                    InvalidateTachistoscopePresentations(tracked);
                    await db.SaveChangesAsync(token);
                    if (startTransaction is not null) await startTransaction.CommitAsync(token);
                }
                var existingConfiguration = ParseJsonOrEmpty(configurationJson);
                return new StartExerciseSessionResponse(
                    matchingSession.Id,
                    matchingSession.ExerciseId,
                    exerciseTypeName,
                    (Application.ExerciseSessions.ExerciseSessionStatus)matchingSession.Status,
                    matchingSession.StartTime,
                    matchingSession.TotalSteps,
                    ToPublicJson(existingState),
                    existingState.IsAssessmentMode
                        ? SpeedReadingContentSecurity.SanitizeFocusAssessmentJson(existingConfiguration)
                        : RemoveAssessmentKeys(existingConfiguration));
            }
            if (activeSession is not null)
                throw new BusinessRuleException("ExerciseSession.ActiveExists", "Bu alıştırma başka bir görev için zaten açık. Önce onu bitir ya da birkaç dakika sonra tekrar dene.");
            if (deferExplicitTextValidation)
                await ValidateExplicitReadingTextAsync(token);

            var readingTextId = assessmentSnapshot is not null
                ? assessmentSnapshot.ReadingText?.Id
                : pinnedReadingTextId ?? request.ReadingTextId;
            var parsedConfiguration = ParseJsonOrEmpty(configurationJson);
            if (IsTachistoscope(exerciseTypeName, exerciseEngineType, parsedConfiguration)) readingTextId = null;
            var requiresReadingText = IsReadingExerciseFlow(
                exerciseTypeName,
                exerciseEngineType,
                parsedConfiguration);
            if (assessmentSnapshot is null && requiresReadingText
                && exerciseAgeGroupId.HasValue && profileAgeGroupId.HasValue
                && exerciseAgeGroupId != profileAgeGroupId)
                throw new BusinessRuleException("Exercise.AgeGroupMismatch",
                    "Bu seviye profilinizin yaş grubuna ait değil. Egzersiz listesinden kendi yaş grubunuzdaki seviyeyi seçin.");
            if (assessmentSnapshot is null
                && !readingTextId.HasValue
                && requiresReadingText)
            {
                var normalizedEngineType = ExerciseConfigurationRules.NormalizeEngineType(exerciseEngineType);
                var isComprehension = normalizedEngineType == "reading_comprehension";
                var isExam = normalizedEngineType == "exam_simulation";
                var isFreeReading = normalizedEngineType == "free_reading";
                var freeContent = ReadObject(ReadObject(parsedConfiguration, "engineConfig"), "content");
                var isScanText = normalizedEngineType is "scan_find" or "scanning";
                var scanTaskIds = isScanText ? ScanningTaskTextIds(ReadObject(parsedConfiguration, "engineConfig").ValueKind == JsonValueKind.Object
                    ? ReadObject(parsedConfiguration, "engineConfig") : parsedConfiguration) : [];
                var usesTextBand = isExam || normalizedEngineType == "error_analysis" || isFreeReading || isComprehension || isScanText || normalizedEngineType is "skimming" or "text_fade"
                    || normalizedEngineType == "regression_reduction"
                    || normalizedEngineType == "subvocalization_reduction"
                    || IsRsvp(exerciseTypeName, exerciseEngineType, parsedConfiguration)
                    || exerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase)
                    || exerciseTypeName.Equals("Chunking", StringComparison.OrdinalIgnoreCase);
                var comprehensionQuestionCount = ExerciseConfigurationRules.IsWordGrouping(exerciseTypeName, normalizedEngineType,
                        ReadString(ReadObject(parsedConfiguration, "engineConfig"), "mode") ?? ReadString(parsedConfiguration, "mode"))
                    ? ExerciseConfigurationRules.WordGroupingQuestionCount
                    : normalizedEngineType == "text_fade"
                    && ExerciseConfigurationRules.ResolveReadingPurpose(normalizedEngineType,
                        ReadString(ReadObject(parsedConfiguration, "engineConfig"), "readingPurpose")
                            ?? ReadString(parsedConfiguration, "readingPurpose"), request.AssessmentAttemptId.HasValue) == "evaluation" ? 4 : isComprehension
                    ? ReadPositiveInt(freeContent, "questionCount") ?? ReadPositiveInt(ReadObject(parsedConfiguration, "content"), "questionCount") ?? 0
                    : (normalizedEngineType is "regression_reduction" or "subvocalization_reduction"
                        || isExam || IsRsvp(exerciseTypeName, exerciseEngineType, parsedConfiguration))
                        && ExerciseConfigurationRules.ResolveReadingPurpose(normalizedEngineType,
                            ReadString(ReadObject(parsedConfiguration, "engineConfig"), "readingPurpose")
                                ?? ReadString(parsedConfiguration, "readingPurpose"), request.AssessmentAttemptId.HasValue) == "evaluation"
                    ? ReadPositiveInt(freeContent, "questionCount") ?? ReadPositiveInt(ReadObject(parsedConfiguration, "content"), "questionCount") ?? 0 : 0;
                var freeMinimumWords = usesTextBand ? ReadPositiveInt(freeContent, "minWordCount") ?? ReadPositiveInt(ReadObject(parsedConfiguration, "content"), "minWordCount") ?? 0 : 0;
                var freeMaximumWords = usesTextBand ? ReadPositiveInt(freeContent, "maxWordCount") ?? ReadPositiveInt(ReadObject(parsedConfiguration, "content"), "maxWordCount") ?? 0 : 0;
                var isScanning = normalizedEngineType is "scan_find" or "scanning" or "skimming";
                var isSkimming = normalizedEngineType == "skimming";
                var skimmingQuestionCount = isSkimming ? ReadPositiveInt(freeContent, "questionCount")
                    ?? ReadPositiveInt(ReadObject(parsedConfiguration, "content"), "questionCount") ?? 1 : 0;
                var isGrouping = normalizedEngineType == "word_highlight";
                var isTextFade = normalizedEngineType == "text_fade";
                var isRsvp = IsRsvp(exerciseTypeName, exerciseEngineType, parsedConfiguration);
                var isRegression = normalizedEngineType == "regression_reduction";
                var isSubvocalization = normalizedEngineType == "subvocalization_reduction";
                var isErrorAnalysis = normalizedEngineType == "error_analysis";
                var errorTextIds = isErrorAnalysis ? ErrorAnalysisTextIds(ReadObject(parsedConfiguration, "engineConfig").ValueKind == JsonValueKind.Object
                    ? ReadObject(parsedConfiguration, "engineConfig") : parsedConfiguration) : [];
                var requiresScorableQuestions = !isErrorAnalysis && ExerciseConfigurationRules.ResolveReadingPurpose(
                    exerciseTypeName, normalizedEngineType,
                    ReadString(ReadObject(parsedConfiguration, "engineConfig"), "mode") ?? ReadString(parsedConfiguration, "mode"),
                    ReadString(ReadObject(parsedConfiguration, "engineConfig"), "readingPurpose")
                        ?? ReadString(parsedConfiguration, "readingPurpose"),
                    request.AssessmentAttemptId.HasValue) == "evaluation";
                readingTextId = await db.ReadingTexts
                    .AsNoTracking()
                    .Where(item => item.IsActive
                        && !item.IsDeleted
                        && item.Content != string.Empty
                        && (scanTaskIds.Length == 0 || Enumerable.Contains(scanTaskIds, item.Id))
                        && (!isErrorAnalysis || Enumerable.Contains(errorTextIds, item.Id) && item.TargetAgeGroupId == profileAgeGroupId
                            && item.ExerciseId == request.ExerciseId)
                        && (!(isExam || isFreeReading || isComprehension || isSkimming || isScanning || isGrouping || isTextFade || isRegression || isSubvocalization || isRsvp || isErrorAnalysis) || item.DifficultyLevel == difficultyLevel)
                        && (!usesTextBand || (item.WordCount >= freeMinimumWords && (freeMaximumWords == 0 || item.WordCount <= freeMaximumWords)))
                        && (!profileAgeGroupId.HasValue
                            || item.TargetAgeGroupId == null
                            || item.TargetAgeGroupId == profileAgeGroupId.Value)
                        && (item.ExerciseId == null || item.ExerciseId == request.ExerciseId)
                        && (comprehensionQuestionCount == 0 || db.ReadingQuestions.Count(question =>
                            question.ReadingTextId == item.Id && !question.IsDeleted && question.Type >= 1 && question.Type <= 3
                            && question.BloomLevel >= 1 && question.BloomLevel <= 6
                            && (question.CorrectAnswer.Trim().ToUpper() == "A" || question.CorrectAnswer.Trim().ToUpper() == "B"
                                || question.CorrectAnswer.Trim().ToUpper() == "C" || question.CorrectAnswer.Trim().ToUpper() == "D")
                            && question.OptionA.Trim() != "" && question.OptionB.Trim() != ""
                            && question.OptionC.Trim() != "" && question.OptionD.Trim() != "") >= comprehensionQuestionCount)
                        && (!isSkimming || db.ReadingQuestions.Count(question => question.ReadingTextId == item.Id
                            && !question.IsDeleted && question.Type == 1 && question.BloomLevel >= 1 && question.BloomLevel <= 6
                            && (question.CorrectAnswer.Trim().ToUpper() == "A" || question.CorrectAnswer.Trim().ToUpper() == "B"
                                || question.CorrectAnswer.Trim().ToUpper() == "C" || question.CorrectAnswer.Trim().ToUpper() == "D")
                            && question.OptionA.Trim() != "" && question.OptionB.Trim() != "" && question.OptionC.Trim() != "" && question.OptionD.Trim() != "") >= skimmingQuestionCount)
                        && (!requiresScorableQuestions || db.ReadingQuestions.Any(question =>
                            question.ReadingTextId == item.Id
                            && !question.IsDeleted
                            && (question.CorrectAnswer.Trim().ToUpper() == "A"
                                || question.CorrectAnswer.Trim().ToUpper() == "B"
                                || question.CorrectAnswer.Trim().ToUpper() == "C"
                                || question.CorrectAnswer.Trim().ToUpper() == "D"))))
                    .OrderBy(item => db.ExerciseSessions.Count(history => history.StudentId == studentId && history.ReadingTextId == item.Id)
                        + db.ReadingSessions.Count(history => history.UserId == studentId && history.ReadingTextId == item.Id))
                    .ThenByDescending(item => item.ExerciseId == request.ExerciseId)
                    .ThenByDescending(item => item.DifficultyLevel == difficultyLevel)
                    .ThenBy(_ => Guid.NewGuid())
                    .Select(item => (Guid?)item.Id)
                    .FirstOrDefaultAsync(token);
                if ((isGrouping || isRsvp || isTextFade || isRegression || isSubvocalization) && !readingTextId.HasValue)
                    throw new BusinessRuleException("Exercise.ReadingTextUnavailable",
                        "Bu yaş grubu ve seviyeye uygun yayımlanmış metin bulunamadı. Başka bir seviye seçin veya öğretmeninize bildirin.");
            }

            var state = await CreateSessionStateAsync(
                request.ExerciseId,
                exerciseTypeName,
                exerciseEngineType,
                difficultyLevel,
                configurationJson,
                readingTextId,
                assessmentSnapshot,
                request.AssessmentAttemptId.HasValue,
                request.CustomData,
                profileAgeGroupId,
                studentId,
                token);
            var now = DateTime.UtcNow;
            state.LastActivityAt = now;
            var session = ExerciseSession.Start(
                studentId,
                request.ExerciseId,
                readingTextId,
                state.TotalSteps,
                now,
                state.TimeLimitSeconds,
                studentAssignmentId: request.StudentAssignmentId,
                assessmentAttemptId: request.AssessmentAttemptId);
            session.SetState(
                JsonSerializer.Serialize(state, JsonOptions),
                SerializeOptional(request.CustomData));
            session.SetProcessedActions("{}");
            db.ExerciseSessions.Add(session);
            try
            {
                await db.SaveChangesAsync(token);
            }
            catch (DbUpdateException exception) when (IsAssessmentSessionConflict(exception))
            {
                db.ChangeTracker.Clear();
                throw new BusinessRuleException("Assessment.ExerciseStarted", "Bu değerlendirme alıştırması zaten başlatıldı.");
            }

            if (startTransaction is not null)
                await startTransaction.CommitAsync(token);

            return new StartExerciseSessionResponse(
                session.Id,
                session.ExerciseId,
                exerciseTypeName,
                Application.ExerciseSessions.ExerciseSessionStatus.Active,
                session.StartTime,
                session.TotalSteps,
                ToPublicJson(state),
                state.IsAssessmentMode
                    ? SpeedReadingContentSecurity.SanitizeFocusAssessmentJson(ParseJsonOrEmpty(configurationJson))
                    : RemoveAssessmentKeys(ParseJsonOrEmpty(configurationJson)));
        }
    }

    public Task<ExerciseActionValidationResponse> ValidateActionAsync(
        Guid studentId,
        Guid sessionId,
        ExerciseActionRequest request,
        CancellationToken cancellationToken = default) =>
        ValidateActionAsync(studentId, sessionId, request, cancellationToken, actionRetryCount: 0);

    private async Task<ExerciseActionValidationResponse> ValidateActionAsync(
        Guid studentId,
        Guid sessionId,
        ExerciseActionRequest request,
        CancellationToken cancellationToken,
        int actionRetryCount)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        if (TryGetCachedAction(session.ProcessedActionsJson, request.ActionId, out var cached))
            return cached!;

        var state = DeserializeState(session.SessionDataJson);
        var now = DateTime.UtcNow;
        if (IsTimedOut(session, state, now))
        {
            session.MarkTimedOut(now);
            await db.SaveChangesAsync(cancellationToken);
            throw new BusinessRuleException("ExerciseSession.TimedOut", "Alıştırmanın süresi doldu. Lütfen yeniden başla.");
        }

        if (session.Status != OwnedExerciseSessionStatus.Active)
            throw new BusinessRuleException("ExerciseSession.NotActive", "Bu alıştırma artık açık değil. Lütfen yeniden başla.");

        ObserveActivity(session, state, now);
        var actionName = request.Action?.Trim().ToLowerInvariant();
        var response = IsTargetHunt(state)
            ? ValidateTargetHunt(session, state, request, now)
            : IsWordPairs(state)
            ? ValidateWordPairs(session, state, request, now)
            : IsErrorAnalysis(state)
            ? ValidateErrorAnalysis(session, state, request, now)
            : IsScanning(state)
            ? ValidateScanning(session, state, request, now)
            : state.Tachistoscope is not null && actionName is not ("tachistoscope_present" or "tachistoscope_answer")
            ? Invalid("Takistoskop yalnız doğrulanmış tur aksiyonlarıyla ilerler.")
            : actionName == "vocabulary_review"
            ? await ReviewVocabularyAsync(session, state, request, studentId, cancellationToken)
            : actionName switch
            {
                "tracking_start" when IsObservationOnlyMotionPath(state)
                    && (state.TextStreamMode.Equals("tracking", StringComparison.OrdinalIgnoreCase)
                        || state.TextStreamMode.Equals("saccade", StringComparison.OrdinalIgnoreCase))
                    => Valid("Takip başlatıldı.", session.CurrentStep),
                "start_reading" => StartReading(session, state, now),
                "finish_reading" => FinishReading(session, state, now, request.IsTimeout),
                "adaptive_next_stage" => AdvanceAdaptiveStage(session, state),
                "focus_start" => StartFocus(session, state, now),
                "focus_step" => AdvanceFocus(session, state, request, now),
                "visual_expansion_present" => PresentVisualExpansion(session, state, now),
                "visual_expansion_answer" => AnswerVisualExpansion(session, state, request, now),
                "fixation_present" => PresentFixation(session, state, now),
                "fixation_answer" => AnswerFixation(session, state, request, now),
                "tachistoscope_present" => PresentTachistoscope(state, request, now),
                "tachistoscope_answer" => AnswerTachistoscope(session, state, request, now),
                "exam_question_start" when IsEngineType(state.EngineType, "exam_simulation") => StartExamQuestion(session, state, request, now),
                "answer_question" => AnswerQuestion(session, state, request, now),
                "position_match" => ValidateFocusMatch(session, state, request, "position", now),
                "word_match" => ValidateFocusMatch(session, state, request, "word", now),
                "match_attempt" => ValidateFocusMatch(session, state, request, "position", now),
                "complete" when IsFocusExercise(state) => CompleteFocus(session, state, now),
                "advance" => Advance(session, state),
                "grid_click" when state.CurrentNumber.HasValue => ClickGrid(session, state, request),
                "grid_click" => Invalid("Grid cell action is not valid for this exercise."),
                _ when state.CurrentNumber.HasValue => Invalid("Grid cell action is required."),
                _ => Invalid("Unsupported exercise action.")
            };

        PersistSessionAnswers(session);
        StopFocusClock(state, now);

        // Start the server clock only after an action was understood. A wrong
        // grid attempt still counts as a real attempt and therefore starts it.
        if (response.IsValid || actionName == "grid_click" && state.CurrentNumber.HasValue)
            EnsureTimingStarted(session, state, now);

        session.SetState(JsonSerializer.Serialize(state, JsonOptions), session.CustomDataJson);
        if (request.ActionId is { } actionId && actionId != Guid.Empty)
            session.SetProcessedActions(RecordCachedAction(session.ProcessedActionsJson, actionId, response));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException) when (actionRetryCount < MaxActionConflictRetries)
        {
            db.ChangeTracker.Clear();
            return await ValidateActionAsync(
                studentId,
                sessionId,
                request,
                cancellationToken,
                actionRetryCount + 1);
        }
        catch (DbUpdateException exception)
            when (actionRetryCount < MaxActionConflictRetries && IsActionConflict(exception))
        {
            db.ChangeTracker.Clear();
            return await ValidateActionAsync(
                studentId,
                sessionId,
                request,
                cancellationToken,
                actionRetryCount + 1);
        }
        return response;
    }

    public Task<SpeedReading.Application.ExerciseSessions.ExerciseSessionResult> CompleteAsync(
        Guid studentId,
        Guid sessionId,
        CompleteExerciseSessionRequest request,
        CancellationToken cancellationToken = default) =>
        CompleteAsync(studentId, sessionId, request, cancellationToken, completionRetryCount: 0);

    private static BusinessRuleException IncompleteSession(string message) =>
        new("ExerciseSession.Incomplete", message);

    private async Task<SpeedReading.Application.ExerciseSessions.ExerciseSessionResult> CompleteAsync(
        Guid studentId,
        Guid sessionId,
        CompleteExerciseSessionRequest request,
        CancellationToken cancellationToken,
        int completionRetryCount)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        var isAssessmentSession = session.AssessmentAttemptId.HasValue;
        if (request.IsAssessmentMode != isAssessmentSession)
            throw new BusinessRuleException("ExerciseSession.AssessmentModeMismatch", "Bu oturum değerlendirme türüyle uyuşmuyor. Lütfen sayfayı yenile.");
        var state = DeserializeState(session.SessionDataJson);
        // A session from before the activity point existed falls back to the row's last update. Read it now:
        // the steps below (custom data, answers) stamp the row before the activity is observed.
        state.LastActivityAt ??= session.UpdatedAt ?? session.StartTime;
        var now = DateTime.UtcNow;
        if (IsTimedOut(session, state, now))
        {
            session.MarkTimedOut(now);
            await db.SaveChangesAsync(cancellationToken);
            throw new BusinessRuleException("ExerciseSession.TimedOut", "Alıştırmanın süresi doldu. Lütfen yeniden başla.");
        }

        var existingResult = await db.ExerciseSessionResults
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.SessionId == session.Id, cancellationToken);
        if (existingResult is not null)
            return ToResult(existingResult, session, state);
        // A timed-out or abandoned attempt cannot be completed; ExerciseSession.Complete would throw (HTTP 500).
        if (session.Status is not (OwnedExerciseSessionStatus.Active or OwnedExerciseSessionStatus.Paused))
            throw ClosedSession();

        if (IsTargetHunt(state))
        {
            if (!state.TargetHuntCompleted || state.TargetHuntItems.Length == 0)
                throw IncompleteSession("Hedef avı doğrulanmış dokunuş/bitirme akışıyla tamamlanmalıdır.");
            state.Questions.Clear();
        }
        if (IsWordPairs(state))
        {
            if (!state.WordPairsCompleted || state.WordPairsCards.Length == 0)
                throw IncompleteSession("Kelime çiftleri doğrulanmış dokunuş/bitirme akışıyla tamamlanmalıdır.");
            state.Questions.Clear();
        }
        if (IsErrorAnalysis(state))
        {
            if (!state.ErrorAnalysisCompleted || state.ErrorAnalysisErrors.Count == 0)
                throw IncompleteSession("Hata analizi doğrulanmış seçim/bitirme akışıyla tamamlanmalıdır.");
            state.Questions.Clear();
        }
        if ((IsPacedHighlight(state) || IsTextFade(state)) && (DisplayPace(state) <= 0 || state.ReadingMinimumMs <= 0
            || !state.ReadingStartTime.HasValue || !state.ReadingEndTime.HasValue))
            throw IncompleteSession("Doğrulanmış gösterim tamamlanmadan oturum kaydedilemez. Egzersizi yeniden başlatın.");
        if (IsRsvp(state) && (state.RsvpProtocolVersion is not (1 or 2) || !state.ReadingStartTime.HasValue
            || !state.ReadingEndTime.HasValue || state.ReadingMinimumMs <= 0))
            throw IncompleteSession("RSVP gösterimi doğrulanmadan oturum kaydedilemez. Egzersizi yeniden başlatın.");

        if (IsSkimming(state) && (state.SkimmingProtocolVersion != 1 || !state.ReadingStartTime.HasValue
            || !state.ReadingEndTime.HasValue))
            throw IncompleteSession("Göz Gezdirme incelemesi doğrulanmadan oturum tamamlanamaz.");
        if (IsScanning(state))
        {
            if (state.ScanningRounds.Count == 0)
                throw IncompleteSession("Bu tarama oturumu doğrulanmış hedef içermiyor. Egzersizi yeniden açın.");
            NormalizeScanningTimeout(state);
            if (ScanningExpired(session, state, now))
            {
                UpdateScanningTime(session, state, now);
                state.ScanningTimedOut = true;
            }
            if (!ScanningComplete(state) && !state.ScanningTimedOut)
                throw IncompleteSession("Tarama hedefleri doğrulanmadan oturum tamamlanamaz.");
            state.Questions.Clear();
        }

        if (state.CurrentNumber.HasValue && state.CurrentNumber.Value <= state.TotalSteps)
            throw IncompleteSession("All grid targets must be completed before the session can be completed.");
        if ((state.Tachistoscope is not null || state.ExerciseTypeName.Equals("Tachistoscope", StringComparison.OrdinalIgnoreCase))
            && (state.Tachistoscope is null || state.Tachistoscope.Round < state.TotalSteps))
            throw IncompleteSession("All tachistoscope rounds must be validated before completion.");
        if (IsFocusExercise(state) && !state.FocusCompleted)
        {
            if (state.TrackingDurationSeconds > 0 && (session.Status == OwnedExerciseSessionStatus.Paused || !state.TimingStartedAt.HasValue
                || (now - state.TimingStartedAt.Value).TotalSeconds
                    - Math.Max(0, session.TotalPausedSeconds - state.TimingPausedSecondsBeforeStart) < state.TrackingDurationSeconds))
                throw IncompleteSession("Takip süresi tamamlanmadan oturum bitirilemez.");
            if (IsObservationOnlyMotionPath(state) && state.FixationPeripheralCount == 0)
            {
                // motion_path is a timed, observation-only exercise. It has
                // no server stimulus/response sequence to validate, so its
                // normal client completion is the authoritative completion
                // signal and is intentionally stored as NotMeasured.
                state.FocusCompleted = true;
            }
            else
            {
                throw IncompleteSession("The focus exercise must be completed through its validated action flow.");
            }
        }
        if (IsVisualExpansionExercise(state)
            && (state.VisualExpansionProtocolVersion is not (1 or 2) || state.VisualExpansionRound < state.TotalSteps
                || state.VisualExpansionRoundResults.Count != state.TotalSteps))
            throw IncompleteSession("All visual expansion rounds must be validated before completion.");
        if (IsValidatedFixation(state) && (!state.FocusCompleted || state.FixationProtocolVersion is not (1 or 2)
            || state.FixationRoundResults.Count != state.TotalSteps))
            throw IncompleteSession("All fixation rounds must be validated before completion.");
        if (state.VocabularyWords.Count > 0
            && state.VocabularyWords.Any(word => state.Answers.All(answer => answer.QuestionId != word.Id)))
            throw IncompleteSession("All vocabulary rounds must be reviewed before completion.");
        if (IsAdaptiveFluency(state) && !state.AdaptiveCompleted)
            throw IncompleteSession("The adaptive fluency flow must be completed before the session can be completed.");

        // Sessions started before this rule may still contain reading-text questions.
        if (string.Equals(state.ExerciseTypeName, "Tachistoscope", StringComparison.OrdinalIgnoreCase))
            state.Questions.Clear();

        if (IsEngineType(state.EngineType, "exam_simulation") && state.Answers.Count != state.Questions.Count)
            throw IncompleteSession("Sınav soruları doğrulanmış soru akışıyla tamamlanmalıdır.");
        var answers = ResolveAnswers(session, state, request.QuestionAnswers);
        PersistSessionAnswers(session);
        if (state.Questions.Count > 0 && answers.Count != state.Questions.Count)
            throw IncompleteSession("All questions in the session must be answered.");

        if (ExerciseConfigurationRules.NormalizeEngineType(state.EngineType) is "reading_comprehension" or "free_reading")
        {
            var readingMs = state.ReadingStartTime.HasValue && state.ReadingEndTime.HasValue
                ? (state.ReadingEndTime.Value - state.ReadingStartTime.Value).TotalMilliseconds
                    - (state.ReadingPausedMilliseconds ?? state.ReadingPausedSeconds * 1000L)
                : -1;
            // Answers can be retained, but cannot prove that the reading phase was completed.
            state.ReadingIncomplete |= readingMs < state.ReadingMinimumMs
                || (state.ReadingMaximumMs > 0 && readingMs >= state.ReadingMaximumMs);
        }

        if (request.CustomData is not null)
        {
            var previousCustomData = ParseJsonOrEmpty(session.CustomDataJson ?? "{}");
            var unverified = ReadProperty(previousCustomData, "previousUnverifiedAttempt");
            var customJson = state.Tachistoscope is not null && unverified.ValueKind == JsonValueKind.Object
                ? JsonSerializer.Serialize(new {
                    previousUnverifiedAttempt = unverified,
                    previousCustomData = ReadProperty(previousCustomData, "previousCustomData").ValueKind == JsonValueKind.Undefined
                        ? (JsonElement?)null : ReadProperty(previousCustomData, "previousCustomData"),
                    currentCustomData = request.CustomData
                }, JsonOptions)
                : SerializeOptional(request.CustomData);
            session.SetState(session.SessionDataJson, customJson);
        }

        if (IsVocabularyState(state))
        {
            var recorded = await OwnedVocabularyProgressRecorder.RecordManyAsync(
                db,
                studentId,
                state.Answers.Select(answer => (answer.QuestionId, answer.IsCorrect)).ToList(),
                now,
                awardVerifiedGamification: state.VocabularyMode == "quiz",
                cancellationToken);
            if (!recorded)
                throw IncompleteSession("Kelime egzersizindeki bir kelime artık kullanılamıyor. Egzersizi yeniden başlatın.");
        }

        ObserveActivity(session, state, now);
        session.Complete(now);

        if (state.ReadingPausedAt.HasValue)
        {
            if (state.ReadingPausedMilliseconds.HasValue)
                state.ReadingPausedMilliseconds += (long)Math.Max(0, (now - state.ReadingPausedAt.Value).TotalMilliseconds);
            state.ReadingPausedSeconds += Math.Max(
                0,
                (int)Math.Round((now - state.ReadingPausedAt.Value).TotalSeconds));
            state.ReadingPausedAt = null;
        }

        // Idle time beyond the cap is not study time; it is subtracted like paused time.
        var pausedReadingSeconds = state.ReadingStartTime.HasValue
            ? state.ReadingPausedSeconds + IdleSeconds(state.ReadingIdleExcessMilliseconds)
            : GetTimingPausedSeconds(session, state) + IdleSeconds(state.IdleExcessMilliseconds);
        var timeSpent = IsTargetHunt(state) ? Math.Max(0, (int)Math.Round(state.TargetHuntElapsedMs / 1000d))
            : IsWordPairs(state) ? Math.Max(0, (int)Math.Round(state.WordPairsElapsedMs / 1000d))
            : IsErrorAnalysis(state) ? Math.Max(0, (int)Math.Round(state.ErrorAnalysisElapsedMs / 1000d))
            : IsFocusExercise(state) && state.FocusStartTime.HasValue
            ? Math.Max(0, (int)Math.Round((((state.FocusEndTime ?? now) - state.FocusStartTime.Value).TotalMilliseconds
                - state.FocusPausedMilliseconds - state.FocusIdleExcessMilliseconds) / 1000d))
            : IsScanning(state) && state.ScanningElapsedMs.HasValue
            ? Math.Max(0, (int)Math.Round(state.ScanningElapsedMs.Value / 1000d))
            : SpeedReadingExerciseSessionRules.CalculateReadingSeconds(
            GetTimingStartTime(session, state, now),
            now,
            state.ReadingStartTime,
            state.ReadingEndTime,
            pausedReadingSeconds);
        if (IsEngineType(state.EngineType, "exam_simulation") && state.ExamProtocolVersion == 1)
            timeSpent = (int)Math.Round(state.ExamReadingTimeMs / 1000d) + state.Answers.Sum(answer => answer.TimeSpentSeconds);
        var accuracy = ResultAccuracy(session, state);
        var wordsRead = state.Tachistoscope is not null || IsScanning(state) || IsTextFade(state)
            || IsRsvp(state) || IsSkimming(state) || IsErrorAnalysis(state) || IsVocabularyState(state)
            || IsFocusExercise(state) || IsTargetHunt(state) || IsWordPairs(state)
            || IsVisualizationExercise(state.ExerciseTypeName) || IsEngineType(state.EngineType, "visualization")
            || IsEngineType(state.EngineType, "regression_reduction") || IsEngineType(state.EngineType, "subvocalization_reduction")
            ? null : state.WordCount > 0 ? (int?)state.WordCount : null;
        var adaptiveTransferResult = IsAdaptiveFluency(state)
            ? state.AdaptiveStageResults.SingleOrDefault(item => item.Stage == 3)
            : null;
        var rawWpmCandidate = IsErrorAnalysis(state) || IsTargetHunt(state) || IsWordPairs(state) || state.ComprehensionMode == "learning" ? null : adaptiveTransferResult?.Wpm
            ?? CalculateReadingWpm(state, timeSpent);
        var measurementStatus = IsSelfReportedVocabulary(state)
            // H21 (decision 30.10.2026): learning/review cards are the student's own report; only the quiz measures.
            ? SpeedReadingMeasurementStatus.NotMeasured
            : SpeedReadingExerciseSessionRules.ResolveMeasurementStatus(
            state.Questions.Count,
            session.CorrectCount,
            session.IncorrectCount,
            hasValidWpm: (IsErrorAnalysis(state) && state.ErrorAnalysisCompleted)
                || (IsTargetHunt(state) && state.TargetHuntCompleted)
                || (IsWordPairs(state) && state.WordPairsCompleted)
                || (IsScanning(state) && (ScanningComplete(state) || state.ScanningTimedOut))
                || (rawWpmCandidate.HasValue && SupportsServerReadingMeasurement(state) && !IsFreeReadingPractice(state))
                || (IsFocusExercise(state) && state.FocusCompleted && HasFocusStimulus(state))
                || (IsVisualExpansionExercise(state) && state.VisualExpansionRound >= state.TotalSteps
                    && state.VisualExpansionRoundResults.Count == state.TotalSteps)
                || (IsValidatedFixation(state) && state.FocusCompleted && session.CurrentStep > 0));
        var rawWpm = measurementStatus == SpeedReadingMeasurementStatus.Measured || IsFreeReadingPractice(state)
            ? rawWpmCandidate
            : null;
        var comprehension = IsAdaptiveFluency(state) && state.AdaptiveTransferComprehension.HasValue
            ? state.AdaptiveTransferComprehension.Value
            : state.Questions.Count > 0
            ? Math.Round((decimal)answers.Count(item => item.IsCorrect) / state.Questions.Count * 100, 2)
            : 0;
        var score = measurementStatus == SpeedReadingMeasurementStatus.NotMeasured
            ? (decimal?)null
            : state.Questions.Count > 0
            ? IsEngineType(state.EngineType, "reading_comprehension") ? comprehension
                : SpeedReadingExerciseSessionRules.CalculateCompositeScore(comprehension, rawWpm,
                    rawWpm.HasValue ? await GetTargetWpmAsync(session.StudentId, cancellationToken) : null)
            : IsTargetHunt(state) ? TargetHuntScore(state)
            : IsWordPairs(state) ? WordPairsScore(state)
            : IsErrorAnalysis(state) ? ErrorAnalysisScore(state)
            : IsScanning(state) ? SpeedReadingExerciseSessionRules.CalculateScanningScore(accuracy, session.IncorrectCount) : accuracy;
        var weightedKdp = rawWpm.HasValue && !IsFreeReadingPractice(state) && !state.AssessmentTextReviewAllowed
            ? Math.Round(rawWpm.Value * comprehension / 100, 2) : (decimal?)null;
        var xpAwarded = measurementStatus == SpeedReadingMeasurementStatus.Measured && !state.ReadingIncomplete
            ? SpeedReadingExerciseSessionRules.CalculateXp(score ?? 0, accuracy, timeSpent)
            : 0;
        state.FinalWpm = rawWpm;
        state.ComprehensionScore = comprehension;
        state.WeightedKdp = weightedKdp;
        state.Answers = answers;
        session.SetState(JsonSerializer.Serialize(state, JsonOptions), session.CustomDataJson);

        var result = SpeedReading.Domain.Sessions.ExerciseSessionResult.Create(
            Guid.NewGuid(),
            session.Id,
            session.StudentId,
            session.ExerciseId,
            session.ReadingTextId,
            wordsRead ?? 0,
            timeSpent,
            rawWpm ?? 0,
            comprehension,
            weightedKdp ?? 0,
            score ?? 0,
            now,
            JsonSerializer.Serialize(answers, JsonOptions),
            "[]",
            isAssessmentSession,
            measurementStatus == SpeedReadingMeasurementStatus.Measured,
            assessmentAttemptId: session.AssessmentAttemptId);
        db.ExerciseSessionResults.Add(result);
        if (!isAssessmentSession
            && session.ReadingTextId is not null
            && state.ComprehensionMode != "learning"
            && !IsScanning(state)
            && IsReadingExerciseFlow(state))
        {
            AddReadingSessionRecord(
                session,
                state,
                timeSpent,
                rawWpm,
                comprehension,
                now);
        }
        if (session.StudentAssignmentId.HasValue && !state.ReadingIncomplete)
        {
            var studentAssignment = await db.StudentAssignments.SingleOrDefaultAsync(
                item => item.Id == session.StudentAssignmentId.Value
                    && item.StudentId == studentId
                    && item.IsActive,
                cancellationToken);
            studentAssignment?.Complete(result.Id, score, weightedKdp, now);
        }

        var isVerifiedCompletion = measurementStatus == SpeedReadingMeasurementStatus.Measured && !state.ReadingIncomplete
            && (state.VocabularyWords.Count == 0 || state.VocabularyMode == "quiz");
        var countsForGamification = !isAssessmentSession && isVerifiedCompletion;
        // H19 (decision 30.10.2026): only the first verified completion of an exercise on an Istanbul day earns XP;
        // replays that day still count as activity and keep the streak.
        if (countsForGamification && xpAwarded > 0)
        {
            var dayStart = SpeedReading.Domain.Gamification.GamificationRules.IstanbulDayStartUtc(now);
            var dayEnd = dayStart.AddDays(1);
            var alreadyEarnedToday = await db.ExerciseSessionResults.AnyAsync(item => item.StudentId == studentId
                && item.ExerciseId == session.ExerciseId
                && item.SessionId != session.Id
                && item.CountsForGamification == true
                && item.CompletedAt >= dayStart && item.CompletedAt < dayEnd, cancellationToken);
            if (alreadyEarnedToday)
                xpAwarded = 0;
        }
        var creditedXp = countsForGamification ? xpAwarded : 0;
        // Review H5 (finding 18): remember what this completion was worth so a later rebuild gives the same XP.
        result.RecordGamification(countsForGamification, creditedXp);
        IReadOnlyList<string> unlockedBadges = [];
        var leveledUp = false;
        int? newLevel = null;
        if (countsForGamification)
        {
            var stats = await GetOrCreateGamificationAsync(studentId, now, cancellationToken);
            var levelBefore = stats.CurrentLevel;
            var gamificationWpm = rawWpm.HasValue
                ? (int?)Math.Round(rawWpm.Value, MidpointRounding.AwayFromZero)
                : null;
            stats.RecordVerifiedExerciseCompletion(
                new SpeedReading.Domain.Gamification.VerifiedExerciseCompletion(
                    state.ExerciseTypeName,
                    now,
                    timeSpent,
                    gamificationWpm,
                    // H19: comprehension is only evidence when the session asked questions.
                    state.Questions.Count > 0 ? comprehension : null,
                    gamificationWpm.HasValue,
                    creditedXp,
                    CountsForComprehensionBadge: CountsForComprehensionBadge(state),
                    RsvpPaceWpm: RsvpBadgePace(state)),
                studentId,
                now);
            var unlocked = await OwnedGamificationAchievementEvaluator.UnlockEligibleAsync(
                db,
                stats,
                studentId,
                now,
                cancellationToken);
            unlockedBadges = unlocked.Select(item => item.Name).ToList();
            leveledUp = stats.CurrentLevel > levelBefore;
            newLevel = leveledUp ? stats.CurrentLevel : null;
            await AddAchievementNotificationsAsync(studentId, unlocked, now, cancellationToken);
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException) when (completionRetryCount < MaxCompletionConflictRetries)
        {
            db.ChangeTracker.Clear();
            return await CompleteAsync(
                studentId,
                sessionId,
                request,
                cancellationToken,
                completionRetryCount + 1);
        }
        catch (DbUpdateException exception) when (IsExerciseSessionCompletionConflict(exception))
        {
            db.ChangeTracker.Clear();
            var concurrentResult = await db.ExerciseSessionResults
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.SessionId == session.Id, cancellationToken);
            if (concurrentResult is null)
            {
                if (completionRetryCount >= MaxCompletionConflictRetries)
                    throw;

                return await CompleteAsync(
                    studentId,
                    sessionId,
                    request,
                    cancellationToken,
                    completionRetryCount + 1);
            }

            var persistedSession = await db.ExerciseSessions
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == session.Id && item.StudentId == studentId, cancellationToken);
            return ToResult(
                concurrentResult,
                persistedSession ?? session,
                persistedSession is null ? state : DeserializeState(persistedSession.SessionDataJson));
        }

        return ToResult(
            result,
            session,
            state,
            score,
            creditedXp,
            feedback: countsForGamification && creditedXp == 0 && measurementStatus == SpeedReadingMeasurementStatus.Measured
                && SpeedReadingExerciseSessionRules.CalculateXp(score ?? 0, accuracy, timeSpent) > 0
                    ? "Egzersiz tamamlandı. Bu egzersizden bugün XP aldın; aynı gün tekrarlar XP vermez."
                    : "Egzersiz tamamlandı.",
            unlockedBadges: unlockedBadges,
            leveledUp: leveledUp,
            newLevel: newLevel);
    }

    /// <summary>H19 (audit 30.10.2026): the comprehension badge needs a real comprehension text — at least three
    /// questions, not a learning-mode text whose answers are explained.</summary>
    private static bool CountsForComprehensionBadge(SessionState state) =>
        IsEngineType(state.EngineType, "reading_comprehension")
        && state.Questions.Count >= 3
        && state.ComprehensionMode != "learning";

    /// <summary>H19: the RSVP speed badge uses the server display pace of a fully shown text.</summary>
    private static int? RsvpBadgePace(SessionState state) =>
        IsRsvp(state) && !state.ReadingIncomplete && state.RsvpDisplayPaceWpm > 0
            && (state.RsvpCompletionPercent >= 100 || state.RsvpPresentedWords >= state.WordCount)
            ? (int)Math.Round(state.RsvpDisplayPaceWpm, MidpointRounding.AwayFromZero)
            : null;

    private const int AchievementUnlockedNotificationType = 11;

    /// <summary>H19 (audit 30.10.2026): tell the student about a new badge unless they switched these notices off.</summary>
    private async Task AddAchievementNotificationsAsync(
        Guid studentId,
        IReadOnlyList<SpeedReading.Domain.Gamification.Achievement> unlocked,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (unlocked.Count == 0)
            return;
        var data = (ISpeedReadingDataContext)db;
        var disabled = await data.NotificationTypePreferences.AnyAsync(item => item.UserId == studentId
            && item.NotificationType == AchievementUnlockedNotificationType && !item.EnableInApp, cancellationToken);
        if (disabled)
            return;
        foreach (var achievement in unlocked)
        {
            data.Notifications.Add(new SpeedReading.Infrastructure.Legacy.LegacyUserNotification
            {
                Id = Guid.NewGuid(),
                UserId = studentId,
                Title = "Yeni rozet kazandın",
                Message = $"\"{achievement.Name}\" rozetini kazandın. {achievement.Description}".Trim(),
                Type = AchievementUnlockedNotificationType,
                Priority = 1,
                Channel = 3,
                Status = 2,
                ActionUrl = "/student/achievements",
                SentAt = now,
                CreatedAt = now,
                RelatedEntityId = achievement.Id,
                RelatedEntityType = "Achievement"
            });
        }
    }

    private void AddReadingSessionRecord(
        ExerciseSession session,
        SessionState state,
        int timeSpentSeconds,
        decimal? rawWpm,
        decimal comprehension,
        DateTime completedAt)
    {
        if (session.ReadingTextId is not { } readingTextId)
            return;

        if (IsAdaptiveFluency(state))
        {
            var baseline = state.AdaptiveStageResults.SingleOrDefault(item => item.Stage == 0);
            if (baseline is not null)
            {
                AddReadingSessionRecord(
                    session,
                    session.Id,
                    readingTextId,
                    state.AdaptiveBaselineAnswers,
                    baseline.ReadingSeconds,
                    baseline.Wpm,
                    state.AdaptiveBaselineComprehension ?? 0,
                    completedAt);
            }

            var transfer = state.AdaptiveStageResults.SingleOrDefault(item => item.Stage == 3);
            if (transfer is not null && state.AdaptiveTransferTextId is { } transferTextId)
            {
                AddReadingSessionRecord(
                    session,
                    Guid.NewGuid(),
                    transferTextId,
                    state.Answers,
                    transfer.ReadingSeconds,
                    transfer.Wpm,
                    state.AdaptiveTransferComprehension ?? comprehension,
                    completedAt);
            }

            return;
        }

        // The universal player is the primary reading flow. Keep its completed
        // result visible to the reading-history and comprehension-report APIs
        // while retaining the exercise result as the authoritative score.
        AddReadingSessionRecord(
            session,
            session.Id,
            readingTextId,
            state.Answers,
            timeSpentSeconds,
            rawWpm,
            comprehension,
            completedAt,
            isMeasured: !IsFreeReadingPractice(state));
    }

    private void AddReadingSessionRecord(
        ExerciseSession session,
        Guid readingSessionId,
        Guid readingTextId,
        IEnumerable<SessionAnswer> sourceAnswers,
        int timeSpentSeconds,
        decimal? rawWpm,
        decimal comprehension,
        DateTime completedAt,
        bool isMeasured = true)
    {
        var source = sourceAnswers.ToList();
        if (source.Any(answer => !IsPersistableReadingAnswer(answer)))
            throw new InvalidOperationException("Okuma oturumu cevapları geçerli soru türü, Bloom seviyesi ve A-D seçeneği içermelidir.");

        var answers = source
            .GroupBy(item => item.QuestionId)
            .Select(group => group
                .OrderBy(item => item.OrderIndex)
                .ThenBy(item => item.QuestionId)
                .First())
            .OrderBy(item => item.OrderIndex)
            .ThenBy(item => item.QuestionId)
            .ToList();
        var correctAnswers = answers.Count(item => item.IsCorrect);
        var totalQuestions = answers.Count;
        var readingComprehension = totalQuestions > 0
            ? Math.Round((decimal)correctAnswers / totalQuestions * 100, 2)
            : Math.Clamp(comprehension, 0, 100);
        var calculatedWpm = rawWpm is > 0
            ? (int)Math.Round(rawWpm.Value, MidpointRounding.AwayFromZero)
            : 0;
        var efficiencyScore = calculatedWpm * (readingComprehension / 100m);
        var readingSession = ReadingSession.Import(
            readingSessionId,
            session.StudentId,
            readingTextId,
            timeSpentSeconds,
            calculatedWpm,
            correctAnswers,
            totalQuestions,
            readingComprehension,
            efficiencyScore,
            completedAt,
            completedAt,
            session.StudentId.ToString(),
            null,
            null,
            isMeasured: isMeasured && rawWpm is > 0);
        db.ReadingSessions.Add(readingSession);
        db.ReadingSessionAnswers.AddRange(answers.Select(item => ReadingSessionAnswer.Import(
            Guid.NewGuid(),
            readingSessionId,
            item.QuestionId,
            item.QuestionType,
            item.BloomLevel,
            item.OrderIndex,
            item.Answer,
            item.IsCorrect,
            completedAt,
            session.StudentId.ToString())));
    }

    private static bool IsPersistableReadingAnswer(SessionAnswer answer) =>
        answer.QuestionType is >= 1 and <= 3
        && answer.BloomLevel is >= 1 and <= 6
        && (answer.Answer.Trim().ToUpperInvariant() is "A" or "B" or "C" or "D"
            || answer.Answer.Trim().Equals(TimeoutAnswer, StringComparison.OrdinalIgnoreCase));

    private static bool IsReadingExerciseFlow(SessionState state) =>
        IsRsvp(state) || IsReadingExerciseFlow(state.ExerciseTypeName, state.EngineType, default)
        || IsAdaptiveFluency(state);

    private static bool IsReadingExerciseFlow(
        string exerciseTypeName,
        string exerciseEngineType,
        JsonElement configuration)
    {
        if (IsTachistoscope(exerciseTypeName, exerciseEngineType, configuration)) return false;
        if (exerciseEngineType == "error_analysis"
            && (ReadString(ReadObject(ReadObject(configuration, "engineConfig"), "content"), "source")
                ?? ReadString(ReadObject(configuration, "content"), "source")) == "reading_text")
            return true;
        if (ReadingExerciseTypes.Contains(exerciseTypeName)
            || ReadingExerciseTypes.Contains(exerciseEngineType))
            return true;

        var engineType = ReadString(configuration, "engineType")
            ?? ReadString(ReadObject(configuration, "engineConfig"), "engineType")
            ?? exerciseEngineType;
        return engineType is
            "text_stream"
            or "text_fade"
            or "word_highlight"
            or "reading_comprehension"
            or "exam_simulation"
            or "free_reading"
            or "regression_reduction"
            or "subvocalization_reduction"
            or "scan_find"
            or "scanning"
            or "skimming"
            or "adaptive_fluency";
    }

    private void PersistSessionAnswers(ExerciseSession session)
    {
        // Register new answer IDs before relationship discovery can classify them as updates.
        var autoDetectChanges = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            foreach (var answer in session.Answers)
            {
                if (db.Entry(answer).State == EntityState.Detached)
                    db.ExerciseSessionAnswers.Add(answer);
            }
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = autoDetectChanges;
        }
    }

    private async Task<UserGamification> GetOrCreateGamificationAsync(
        Guid userId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var stats = db.UserGamifications.Local.SingleOrDefault(item => item.UserId == userId && !item.IsDeleted)
            ?? await db.UserGamifications.SingleOrDefaultAsync(item => item.UserId == userId && !item.IsDeleted, cancellationToken);
        if (stats is not null)
            return stats;

        stats = UserGamification.CreateDefault(Guid.NewGuid(), userId, now, userId.ToString());
        db.UserGamifications.Add(stats);
        return stats;
    }

    public Task PauseAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken = default) =>
        PauseAsync(studentId, sessionId, cancellationToken, retry: 0);

    private async Task PauseAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken, int retry)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        var now = DateTime.UtcNow;
        var state = DeserializeState(session.SessionDataJson);
        if (IsEngineType(state.EngineType, "exam_simulation"))
            throw new BusinessRuleException("ExerciseSession.ExamCannotPause", "Süreli paragraf testi duraklatılamaz.");
        if (!CanChangePause(session, OwnedExerciseSessionStatus.Paused))
            return;
        ObserveActivity(session, state, now);
        session.Pause(now);
        if (IsFocusExercise(state) && IsFocusClockRunning(state))
            state.FocusPausedAt = now;
        if (state.Tachistoscope is { } tachistoscope)
        {
            InvalidateTachistoscopePresentations(session);
            tachistoscope.LastStimulus = tachistoscope.ExpectedStimulus.Length > 0
                ? tachistoscope.ExpectedStimulus : tachistoscope.LastStimulus;
            tachistoscope.ExpectedStimulus = string.Empty;
            tachistoscope.PresentedAt = null;
        }
        if (IsErrorAnalysis(state) || IsTargetHunt(state) || IsWordPairs(state) || IsScanning(state) || state.ReadingStartTime.HasValue && !state.ReadingEndTime.HasValue)
            state.ReadingPausedAt = now;
        if (IsVisualExpansionExercise(state) && state.VisualExpansionPresentedAt.HasValue)
            state.VisualExpansionPausedAt = now;
        if (IsValidatedFixation(state) && state.FixationPresentedAt.HasValue)
            state.FixationPausedAt = now;
        session.SetState(JsonSerializer.Serialize(state, JsonOptions), session.CustomDataJson);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException) when (retry < MaxPauseConflictRetries)
        {
            // A completion, time-out or abandon committed first (a tap while the last action was in flight).
            db.ChangeTracker.Clear();
            await PauseAsync(studentId, sessionId, cancellationToken, retry + 1);
        }
    }

    public async Task DiscardIncompleteAsync(
        Guid studentId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var session = await db.ExerciseSessions
            .Include(item => item.Answers)
            .SingleOrDefaultAsync(item => item.Id == sessionId
                && item.StudentId == studentId
                && (item.Status == OwnedExerciseSessionStatus.Active
                    || item.Status == OwnedExerciseSessionStatus.Paused), cancellationToken);
        if (session is null)
            return;

        db.ExerciseSessions.Remove(session);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DiscardAllIncompleteAsync(Guid studentId, CancellationToken cancellationToken = default)
    {
        var sessions = await db.ExerciseSessions
            .Include(item => item.Answers)
            .Where(item => item.StudentId == studentId
                && (item.Status == OwnedExerciseSessionStatus.Active
                    || item.Status == OwnedExerciseSessionStatus.Paused))
            .ToListAsync(cancellationToken);
        if (sessions.Count == 0)
            return;

        db.ExerciseSessions.RemoveRange(sessions);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Pause and resume only move an open attempt. A repeated request, or one for an attempt that already finished (a late
    /// tap on a screen that still showed it running), changes nothing; a timed-out or abandoned attempt answers a business
    /// error. ExerciseSession.Pause and Resume throw InvalidOperationException (HTTP 500) for all of these.
    /// </summary>
    private static bool CanChangePause(ExerciseSession session, OwnedExerciseSessionStatus target)
    {
        if (session.Status == target || session.Status == OwnedExerciseSessionStatus.Completed)
            return false;
        if (session.Status is not (OwnedExerciseSessionStatus.Active or OwnedExerciseSessionStatus.Paused))
            throw ClosedSession();
        return true;
    }

    private static BusinessRuleException ClosedSession() =>
        new("ExerciseSession.NotActive", "Bu alıştırma artık açık değil. Lütfen yeniden başla.");

    public Task ResumeAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken = default) =>
        ResumeAsync(studentId, sessionId, cancellationToken, retry: 0);

    private async Task ResumeAsync(Guid studentId, Guid sessionId, CancellationToken cancellationToken, int retry)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        var now = DateTime.UtcNow;
        var state = DeserializeState(session.SessionDataJson);
        if (!CanChangePause(session, OwnedExerciseSessionStatus.Active))
            return;
        ObserveActivity(session, state, now);
        session.Resume(now);
        if (state.FocusPausedAt.HasValue)
        {
            state.FocusPausedMilliseconds += (long)Math.Max(0, (now - state.FocusPausedAt.Value).TotalMilliseconds);
            state.FocusPausedAt = null;
        }
        if (state.FixationPausedAt.HasValue)
        {
            state.FixationPausedMilliseconds += (long)Math.Max(0, (now - state.FixationPausedAt.Value).TotalMilliseconds);
            state.FixationPausedAt = null;
        }
        if (state.VisualExpansionPausedAt.HasValue)
        {
            state.VisualExpansionPausedMilliseconds += (long)Math.Max(0, (now - state.VisualExpansionPausedAt.Value).TotalMilliseconds);
            state.VisualExpansionPausedAt = null;
        }
        if (state.ReadingPausedAt.HasValue)
        {
            if (state.ReadingPausedMilliseconds.HasValue)
                state.ReadingPausedMilliseconds += (long)Math.Max(0, (now - state.ReadingPausedAt.Value).TotalMilliseconds);
            state.ReadingPausedSeconds += Math.Max(
                0,
                (int)Math.Round((now - state.ReadingPausedAt.Value).TotalSeconds));
            state.ReadingPausedAt = null;
        }
        session.SetState(JsonSerializer.Serialize(state, JsonOptions), session.CustomDataJson);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException) when (retry < MaxPauseConflictRetries)
        {
            db.ChangeTracker.Clear();
            await ResumeAsync(studentId, sessionId, cancellationToken, retry + 1);
        }
    }

    public async Task<ExerciseSessionProgress> GetProgressAsync(
        Guid studentId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        var state = DeserializeState(session.SessionDataJson);
        var now = DateTime.UtcNow;
        var timedOut = IsTimedOut(session, state, now);
        if (timedOut)
        {
            session.MarkTimedOut(now);
            await db.SaveChangesAsync(cancellationToken);
        }

        var hideExamFeedback = state.EngineType == "exam_simulation" && session.Status != OwnedExerciseSessionStatus.Completed;
        return new ExerciseSessionProgress(
            session.Id,
            (Application.ExerciseSessions.ExerciseSessionStatus)session.Status,
            session.CurrentStep,
            session.TotalSteps,
            session.TotalSteps == 0 ? 0 : Math.Round((decimal)session.CurrentStep / session.TotalSteps * 100, 2),
            hideExamFeedback ? 0 : session.CorrectCount,
            hideExamFeedback ? 0 : session.IncorrectCount,
            SpeedReadingExerciseSessionRules.CalculateActiveSeconds(
                GetTimingStartTime(session, state, now),
                session.EndTime ?? now,
                GetTimingPausedSeconds(session, state),
                session.PausedAt,
                session.Status == OwnedExerciseSessionStatus.Paused),
            session.TimeLimitSeconds,
            timedOut);
    }

    public async Task<ExerciseSessionDetails> GetDetailsAsync(
        Guid studentId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        var session = await GetOwnedSessionAsync(studentId, sessionId, cancellationToken);
        var state = DeserializeState(session.SessionDataJson);
        var exercise = await db.Exercises.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == session.ExerciseId && !item.IsDeleted, cancellationToken)
            ?? throw new KeyNotFoundException("Exercise not found.");
        var typeName = await db.ExerciseTypes.AsNoTracking()
            .Where(item => item.Id == exercise.ExerciseTypeId && !item.IsDeleted)
            .Select(item => item.DisplayName)
            .SingleOrDefaultAsync(cancellationToken) ?? string.Empty;
        var now = DateTime.UtcNow;
        var hideExamFeedback = state.EngineType == "exam_simulation" && session.Status != OwnedExerciseSessionStatus.Completed;
        return new ExerciseSessionDetails(
            session.Id,
            session.ExerciseId,
            exercise.Title,
            typeName,
            (Application.ExerciseSessions.ExerciseSessionStatus)session.Status,
            session.StartTime,
            session.EndTime,
            session.CurrentStep,
            session.TotalSteps,
            hideExamFeedback ? 0 : session.CorrectCount,
            hideExamFeedback ? 0 : session.IncorrectCount,
            hideExamFeedback ? 0 : SpeedReadingExerciseSessionRules.CalculateAccuracy(session.CorrectCount, session.IncorrectCount),
            SpeedReadingExerciseSessionRules.CalculateActiveSeconds(
                GetTimingStartTime(session, state, now),
                session.EndTime ?? now,
                GetTimingPausedSeconds(session, state),
                session.PausedAt,
                session.Status == OwnedExerciseSessionStatus.Paused));
    }

    public async Task<IReadOnlyList<ActiveExerciseSession>> GetActiveAsync(
        Guid studentId,
        CancellationToken cancellationToken = default)
    {
        var sessions = await db.ExerciseSessions
            .AsNoTracking()
            .Where(item => item.StudentId == studentId
                && (item.Status == OwnedExerciseSessionStatus.Active
                    || item.Status == OwnedExerciseSessionStatus.Paused))
            .OrderByDescending(item => item.StartTime)
            .ToListAsync(cancellationToken);
        var exerciseIds = sessions.Select(item => item.ExerciseId).Distinct().ToList();
        var exercises = await db.Exercises.AsNoTracking()
            .Where(item => exerciseIds.Contains(item.Id) && !item.IsDeleted)
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var typeIds = exercises.Values.Select(item => item.ExerciseTypeId).Distinct().ToList();
        var types = await db.ExerciseTypes.AsNoTracking()
            .Where(item => typeIds.Contains(item.Id) && !item.IsDeleted)
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        return sessions.Select(session =>
        {
            exercises.TryGetValue(session.ExerciseId, out var exercise);
            var type = exercise is not null && types.TryGetValue(exercise.ExerciseTypeId, out var foundType)
                ? foundType.DisplayName
                : string.Empty;
            return new ActiveExerciseSession(
                session.Id,
                session.ExerciseId,
                exercise?.Title ?? string.Empty,
                type,
                (Application.ExerciseSessions.ExerciseSessionStatus)session.Status,
                session.StartTime,
                session.CurrentStep,
                session.TotalSteps,
                session.TotalSteps == 0 ? 0 : Math.Round((decimal)session.CurrentStep / session.TotalSteps * 100, 2));
        }).ToList();
    }

    private async Task<ExerciseSession> GetOwnedSessionAsync(
        Guid studentId,
        Guid sessionId,
        CancellationToken cancellationToken) =>
        await db.ExerciseSessions.SingleOrDefaultAsync(item => item.Id == sessionId
            && item.StudentId == studentId,
            cancellationToken)
        ?? throw new NotFoundException("ExerciseSession", sessionId);

    /// <summary>Review H5 (finding 15): the student's age group target speed for the composite score.</summary>
    private async Task<int?> GetTargetWpmAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var ageGroupId = await GetAgeGroupIdAsync(studentId, cancellationToken);
        if (!ageGroupId.HasValue)
            return null;
        return await db.AgeGroupConfigurations.AsNoTracking()
            .Where(item => item.Id == ageGroupId.Value)
            .Select(item => (int?)item.RecommendedWPM)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<Guid?> GetAgeGroupIdAsync(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var trainingAge = await (from progress in db.StudentProgramProgresses.AsNoTracking()
            join template in db.ProgramTemplates.AsNoTracking() on progress.ProgramTemplateId equals template.Id
            where progress.UserId == studentId && progress.IsActive && progress.IsStaffTraining
            select (Guid?)template.TargetAgeGroupConfigurationId).SingleOrDefaultAsync(cancellationToken);
        if (trainingAge.HasValue) return trainingAge;
        return await db.UserProfiles
            .AsNoTracking()
            .Where(item => item.UserId == studentId && item.IsActive)
            .Select(item => item.AgeGroupConfigurationId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<SessionState> CreateSessionStateAsync(
        Guid exerciseId,
        string exerciseTypeName,
        string exerciseEngineType,
        int difficultyLevel,
        string configurationJson,
        Guid? readingTextId,
        AssessmentContentSnapshot? assessmentSnapshot,
        bool isAssessmentMode,
        Dictionary<string, JsonElement>? customData,
        Guid? profileAgeGroupId,
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var config = ParseJsonOrEmpty(configurationJson);
        var state = new SessionState
        {
            ExerciseId = exerciseId,
            ExerciseTypeName = exerciseTypeName,
            EngineType = exerciseEngineType,
            IsAssessmentMode = isAssessmentMode,
            TimingStartsOnAction = true,
            DifficultyLevel = difficultyLevel,
            CurrentNumber = IsGridExercise(exerciseTypeName, config) ? 1 : null,
            TimeLimitSeconds = ReadPositiveInt(config, "timeLimitSeconds")
        };
        var engineConfig = ReadObject(config, "engineConfig");
        var effectiveConfig = engineConfig.ValueKind == JsonValueKind.Object ? engineConfig : config;
        if (IsEngineType(exerciseEngineType, "exam_simulation"))
            state.ExamQuestionTimeSeconds = Math.Clamp(ReadPositiveInt(ReadObject(effectiveConfig, "timing"), "questionTimeSeconds")
                ?? ReadPositiveInt(ReadObject(config, "timing"), "questionTimeSeconds") ?? 60, 1, 3600);
        state.TextStreamMode = ReadString(effectiveConfig, "mode") ?? ReadString(config, "mode")
            ?? (exerciseTypeName.Replace(" ", "").Replace("_", "").Replace("-", "").Equals("EyeTracking", StringComparison.OrdinalIgnoreCase) ? "tracking" : string.Empty);
        if (IsEngineType(exerciseEngineType, "motion_path")
            && (state.TextStreamMode.Equals("tracking", StringComparison.OrdinalIgnoreCase)
                || state.TextStreamMode.Equals("saccade", StringComparison.OrdinalIgnoreCase)))
        {
            var timing = ReadObject(effectiveConfig, "timing");
            var rootTiming = ReadObject(config, "timing");
            state.TrackingDurationSeconds = (ReadPositiveInt(timing, "durationMs") ?? ReadPositiveInt(rootTiming, "durationMs")) is { } durationMs
                ? (int)Math.Ceiling(durationMs / 1000d)
                : ReadPositiveInt(timing, "totalDurationSeconds") ?? ReadPositiveInt(rootTiming, "totalDurationSeconds")
                    ?? ReadPositiveInt(timing, "durationSeconds") ?? ReadPositiveInt(rootTiming, "durationSeconds") ?? 0;
        }
        if (ExerciseConfigurationRules.NormalizeEngineType(exerciseEngineType) is "reading_comprehension" or "free_reading")
        {
            state.ReadingPausedMilliseconds = 0;
            var timing = ReadObject(effectiveConfig, "timing");
            var rootTiming = ReadObject(config, "timing");
            state.ReadingMinimumMs = ReadPositiveInt(timing, "minReadingTimeMs")
                ?? ReadPositiveInt(rootTiming, "minReadingTimeMs") ?? 0;
            state.ReadingMaximumMs = ReadPositiveInt(timing, "maxReadingTimeMs")
                ?? ReadPositiveInt(rootTiming, "maxReadingTimeMs") ?? 0;
        }
        if (IsEngineType(exerciseEngineType, "reading_comprehension"))
        {
            state.ComprehensionMode = isAssessmentMode ? "evaluation"
                : (ReadString(effectiveConfig, "comprehensionMode") ?? ReadString(config, "comprehensionMode") ?? "evaluation").Trim().ToLowerInvariant();
            state.ComprehensionProtocolVersion = !isAssessmentMode
                && (ReadString(effectiveConfig, "comprehensionMode") ?? ReadString(config, "comprehensionMode")) is not null ? 1 : 0;
            state.AssessmentTextReviewAllowed = isAssessmentMode && ReadBoolean(effectiveConfig, "assessmentTextReviewAllowed") == true;
            if (state.AssessmentTextReviewAllowed) state.ComprehensionProtocolVersion = 1;
        }
        if (IsReadingExerciseFlow(state) && state.EngineType is not ("scan_find" or "scanning"))
            state.ReadingPurpose = ExerciseConfigurationRules.ResolveReadingPurpose(
                exerciseTypeName, exerciseEngineType,
                ReadString(effectiveConfig, "mode") ?? ReadString(config, "mode"),
                ReadString(effectiveConfig, "readingPurpose") ?? ReadString(config, "readingPurpose"),
                isAssessmentMode);
        if (IsTachistoscope(exerciseTypeName, exerciseEngineType, config))
        {
            state.Tachistoscope = await CreateTachistoscopeAsync(effectiveConfig, difficultyLevel, profileAgeGroupId, cancellationToken);
            if (isAssessmentMode)
            {
                state.Tachistoscope.AdaptiveEnabled = false;
                state.AssessmentProtocol = AssessmentBlockProtocol.Parse(effectiveConfig);
                if (state.AssessmentProtocol is { } plan)
                {
                    state.Tachistoscope.AssessmentProtocol = plan;
                    state.Tachistoscope.Count = plan.TotalRounds;
                    state.Tachistoscope.TargetLength = 3;
                    state.Tachistoscope.ContentType = "number";
                    state.Tachistoscope.DisplayDurationMs = state.Tachistoscope.InitialDurationMs = plan.ValueAt(0);
                }
            }
        }
        if (IsGridExercise(exerciseTypeName, config))
        {
            state.TimeLimitSeconds = ReadGridTimeLimit(effectiveConfig) ?? ReadGridTimeLimit(config);
        }
        if (IsVocabularyExercise(exerciseTypeName, effectiveConfig))
        {
            state.VocabularyMode = (ReadString(effectiveConfig, "mode") ?? "learning").Trim().ToLowerInvariant();
            state.VocabularyLearnThenQuiz = state.VocabularyMode == "learning" && ReadBoolean(effectiveConfig, "learnThenQuiz") == true;
            state.VocabularyQuizType = (ReadString(effectiveConfig, "quizType") ?? "mixed")
                .Trim()
                .ToLowerInvariant() switch
                {
                    "word_to_definition" => "word_to_definition",
                    "definition_to_word" => "definition_to_word",
                    _ => "mixed"
                };
            state.VocabularyWords = await LoadVocabularyWordsAsync(
                effectiveConfig,
                profileAgeGroupId,
                difficultyLevel,
                studentId,
                state.VocabularyMode,
                cancellationToken);
            if (state.VocabularyWords.Count == 0)
                throw new InvalidOperationException(state.VocabularyMode == "review"
                    ? "Şu anda tekrar zamanı gelen kelimeniz yok." : "Seçilen ayarlara uygun kelime bulunamadı.");
            if ((state.VocabularyMode == "quiz" || state.VocabularyLearnThenQuiz) && state.VocabularyWords.Count > 0
                && (state.VocabularyWords.Count < 2
                    || state.VocabularyWords.Select(w => w.Word).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.VocabularyWords.Count
                    || state.VocabularyWords.Select(w => w.Definition).Distinct(StringComparer.OrdinalIgnoreCase).Count() != state.VocabularyWords.Count))
                throw new InvalidOperationException("Quiz kelimeleri veya anlamları belirsiz; farklı bir kelime grubu seçin.");
            for (var index = 0; index < state.VocabularyWords.Count; index++)
            {
                state.VocabularyWords[index].QuestionType = state.VocabularyQuizType switch
                {
                    "word_to_definition" => "word",
                    "definition_to_word" => "definition",
                    _ => index % 2 == 0 ? "word" : "definition"
                };
            }
        }
        if (IsAdaptiveFluency(exerciseTypeName, exerciseEngineType, config))
        {
            state.AdaptiveEnabled = true;
            state.AdaptiveIncreaseThreshold = ReadDecimal(effectiveConfig, "increaseThreshold") ?? 85;
            state.AdaptiveMaintainThreshold = ReadDecimal(effectiveConfig, "maintainThreshold") ?? 75;
            state.AdaptiveSupportThreshold = ReadDecimal(effectiveConfig, "supportThreshold") ?? 65;
            state.AdaptiveIncreasePercent = ReadDecimal(effectiveConfig, "increasePercent") ?? 8;
            state.AdaptiveDecreasePercent = ReadDecimal(effectiveConfig, "decreasePercent") ?? 5;
            state.AdaptiveSupportDecreasePercent = ReadDecimal(effectiveConfig, "supportDecreasePercent") ?? 10;
            state.AdaptiveMinimumComprehension = ReadDecimal(effectiveConfig, "minimumComprehension") ?? 75;
            _ = AdaptiveFluencyRules.ResolveTargetChangePercent(
                100,
                state.AdaptiveIncreaseThreshold,
                state.AdaptiveMaintainThreshold,
                state.AdaptiveSupportThreshold,
                state.AdaptiveIncreasePercent,
                state.AdaptiveDecreasePercent,
                state.AdaptiveSupportDecreasePercent);
            if (state.AdaptiveMinimumComprehension is < 0 or > 100)
                throw new InvalidOperationException("Adaptive fluency minimumComprehension must be between 0 and 100.");
            state.AdaptivePurposes = ReadStringArray(effectiveConfig, "repeatPurposes") is { Length: > 0 } purposes
                ? purposes
                : ["Ana fikri belirleyin.", "Neden-sonuç ilişkilerine ve önemli ayrıntılara odaklanın."];
        }
        if (IsVisualExpansionExercise(exerciseTypeName)
            || IsEngineType(exerciseEngineType, "visual_expansion"))
        {
            var visualConfig = engineConfig.ValueKind == JsonValueKind.Object ? engineConfig : config;
            state.VisualExpansionProtocolVersion = isAssessmentMode ? 1 : 2;
            if (isAssessmentMode) state.AssessmentProtocol = AssessmentBlockProtocol.Parse(visualConfig, visualExpansion: true);
            var expansion = ReadObject(visualConfig, "expansion");
            var content = ReadObject(visualConfig, "content");
            var timing = ReadObject(visualConfig, "timing");
            state.VisualExpansionStimulusType = ReadString(expansion, "stimulusType")
                ?? ReadString(content, "stimulusType")
                ?? "letter";
            state.VisualExpansionPattern = ReadString(expansion, "pattern")
                ?? ReadString(visualConfig, "pattern")
                ?? ReadString(visualConfig, "mode")
                ?? "horizontal";
            state.VisualExpansionDisplayDurationMs = Math.Clamp(
                ReadPositiveInt(timing, "durationMs")
                    ?? ReadPositiveInt(visualConfig, "displayDurationMs")
                    ?? ReadPositiveInt(config, "displayDurationMs")
                    ?? 250,
                100,
                5_000);
            state.VisualExpansionStartDegrees = Math.Clamp(
                ReadPositiveInt(expansion, "startDegrees")
                    ?? ReadPositiveInt(visualConfig, "startDegrees")
                    ?? ReadPositiveInt(config, "startDegrees")
                    ?? Math.Max(2, 2 + difficultyLevel * 2),
                2,
                60);
            state.VisualExpansionTargetDegrees = Math.Clamp(
                ReadPositiveInt(expansion, "targetDegrees")
                    ?? ReadPositiveInt(visualConfig, "targetDegrees")
                    ?? ReadPositiveInt(config, "targetDegrees")
                    ?? Math.Max(state.VisualExpansionStartDegrees, 30),
                state.VisualExpansionStartDegrees,
                60);
            state.VisualExpansionCurrentDegrees = CalculateVisualExpansionDegrees(state, 0);
        }
        if (IsFocusExercise(exerciseTypeName) || IsFocusEngineType(exerciseEngineType))
        {
            var focusConfig = engineConfig.ValueKind == JsonValueKind.Object ? engineConfig : config;
            state.FocusMode = ReadString(focusConfig, "mode") ?? ReadString(config, "mode") ?? "position";
            state.FocusNLevel = Math.Clamp(
                ReadPositiveInt(focusConfig, "nLevel") ?? ReadPositiveInt(config, "nLevel") ?? 1,
                1,
                5);
            state.FocusSpeedMs = Math.Clamp(
                ReadPositiveInt(focusConfig, "speedMs") ?? ReadPositiveInt(config, "speedMs") ?? 1500,
                100,
                10_000);
            state.GridSize = Math.Clamp(
                ReadPositiveInt(focusConfig, "gridSize") ?? ReadPositiveInt(config, "gridSize") ?? 3,
                3,
                7);
            state.PositionSequence = ReadProperty(focusConfig, "positionSequence").ValueKind == JsonValueKind.Array
                ? ReadIntArray(focusConfig, "positionSequence")
                : ReadIntArray(config, "positionSequence");
            state.WordSequence = ReadProperty(focusConfig, "wordSequence").ValueKind == JsonValueKind.Array
                ? ReadStringArray(focusConfig, "wordSequence")
                : ReadStringArray(config, "wordSequence");
            state.PositionTargetIndices = ReadProperty(focusConfig, "positionTargetIndices").ValueKind == JsonValueKind.Array
                ? ReadIntArray(focusConfig, "positionTargetIndices")
                : ReadIntArray(config, "positionTargetIndices");
            state.WordTargetIndices = ReadProperty(focusConfig, "wordTargetIndices").ValueKind == JsonValueKind.Array
                ? ReadIntArray(focusConfig, "wordTargetIndices")
                : ReadIntArray(config, "wordTargetIndices");
        }

        if (assessmentSnapshot?.ReadingText is { } snapshotText)
        {
            state.ReadingTextId = snapshotText.Id;
            state.ReadingTextTitle = snapshotText.Title;
            state.Content = snapshotText.Content;
            state.WordCount = state.ReadingPausedMilliseconds.HasValue ? CountWords(snapshotText.Content)
                : snapshotText.WordCount > 0 ? snapshotText.WordCount : CountWords(snapshotText.Content);
            state.Words = SplitWords(snapshotText.Content);
            state.Questions = assessmentSnapshot.Questions
                .Where(item => ReadingQuestionQualityRules.HasScorableAnswerKey(item.CorrectAnswer))
                .OrderBy(item => item.OrderIndex)
                .Select(item => new SessionQuestion
                {
                    QuestionId = item.Id,
                    QuestionText = item.QuestionText,
                    OptionA = item.OptionA,
                    OptionB = item.OptionB,
                    OptionC = item.OptionC,
                    OptionD = item.OptionD,
                    CorrectAnswer = item.CorrectAnswer,
                    Explanation = item.Explanation,
                    BloomLevel = item.BloomLevel,
                    DifficultyLevel = item.DifficultyLevel,
                    OrderIndex = item.OrderIndex,
                    QuestionType = item.QuestionType
                })
                .ToList();
        }
        else if (readingTextId.HasValue)
        {
            var readingText = await db.ReadingTexts.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == readingTextId.Value
                    && item.IsActive
                    && !item.IsDeleted
                    && (!(IsSkimming(state) || IsEngineType(state.EngineType, "exam_simulation")) || item.DifficultyLevel == difficultyLevel
                        && (item.ExerciseId == null || item.ExerciseId == exerciseId)
                        && (!profileAgeGroupId.HasValue || item.TargetAgeGroupId == null || item.TargetAgeGroupId == profileAgeGroupId.Value)),
                    cancellationToken)
                ?? throw new KeyNotFoundException("Reading text not found.");
            state.ReadingTextId = readingText.Id;
            state.ReadingTextTitle = readingText.Title;
            state.Content = readingText.Content;
            state.WordCount = state.ReadingPausedMilliseconds.HasValue ? CountWords(readingText.Content)
                : readingText.WordCount > 0 ? readingText.WordCount : CountWords(readingText.Content);
            state.Words = SplitWords(readingText.Content);
            state.Questions = await db.ReadingQuestions.AsNoTracking()
                .Where(item => item.ReadingTextId == readingText.Id && !item.IsDeleted)
                .OrderBy(item => item.OrderIndex)
                .Select(item => new SessionQuestion
                {
                    QuestionId = item.Id,
                    QuestionText = item.QuestionText,
                    OptionA = item.OptionA,
                    OptionB = item.OptionB,
                    OptionC = item.OptionC,
                    OptionD = item.OptionD,
                    CorrectAnswer = item.CorrectAnswer,
                    Explanation = item.Explanation,
                    BloomLevel = item.BloomLevel,
                    DifficultyLevel = item.DifficultyLevel,
                    OrderIndex = item.OrderIndex,
                    QuestionType = item.Type
                })
                .ToListAsync(cancellationToken);
            state.Questions = state.Questions
                .Where(item => ReadingQuestionQualityRules.HasScorableAnswerKey(item.CorrectAnswer))
                .ToList();
        }

        if (state.ReadingPurpose == "practice" || !ExerciseConfigurationRules.ShouldIncludeComprehensionQuestions(
                exerciseTypeName, exerciseEngineType,
                ReadString(effectiveConfig, "mode") ?? ReadString(config, "mode")))
            state.Questions.Clear();

        if (IsEngineType(exerciseEngineType, "reading_comprehension")
            || IsEngineType(exerciseEngineType, "exam_simulation")
            || (IsEngineType(exerciseEngineType, "regression_reduction") && state.ReadingPurpose == "evaluation")
            || (IsEngineType(exerciseEngineType, "subvocalization_reduction") && state.ReadingPurpose == "evaluation")
            || (IsTextFade(state) && state.ReadingPurpose == "evaluation")
            || (IsRsvp(state) && state.ReadingPurpose == "evaluation")
            || IsWordGrouping(exerciseTypeName, exerciseEngineType, effectiveConfig, config))
        {
            var count = IsTextFade(state) ? 4
                : IsWordGrouping(exerciseTypeName, exerciseEngineType, effectiveConfig, config) ? ExerciseConfigurationRules.WordGroupingQuestionCount
                : ReadPositiveInt(ReadObject(effectiveConfig, "content"), "questionCount")
                ?? ReadPositiveInt(ReadObject(config, "content"), "questionCount");
            if (count.HasValue)
            {
                state.Questions = state.Questions.Where(question => question.QuestionType is >= 1 and <= 3
                    && question.BloomLevel is >= 1 and <= 6
                    && !string.IsNullOrWhiteSpace(question.OptionA) && !string.IsNullOrWhiteSpace(question.OptionB)
                    && !string.IsNullOrWhiteSpace(question.OptionC) && !string.IsNullOrWhiteSpace(question.OptionD)).ToList();
                if (state.Questions.Count < count.Value)
                    throw new BusinessRuleException("ExerciseSession.ReadingQuestionsUnavailable", "Bu metinde gerekli sayıda geçerli anlama sorusu bulunmuyor.");
                state.Questions = state.Questions.Take(count.Value).ToList();
            }
        }

        if (state.ReadingPurpose is not null && string.IsNullOrWhiteSpace(state.Content))
            throw new BusinessRuleException("ExerciseSession.ReadingContentUnavailable",
                "Bu egzersiz için uygun okuma metni bulunamadı. Lütfen farklı bir egzersiz seçin.");
        if (state.ReadingPurpose == "evaluation" && state.Questions.Count == 0)
            throw new BusinessRuleException("ExerciseSession.ReadingQuestionsUnavailable",
                "Bu değerlendirme için anlama soruları henüz hazırlanmadı. Lütfen farklı bir değerlendirme seçin.");

        if (state.AdaptiveEnabled)
        {
            state.AdaptivePrimaryQuestions = state.Questions.Select(CloneQuestion).ToList();
            var transferTextId = ReadGuid(effectiveConfig, "transferReadingTextId")
                ?? throw new InvalidOperationException("Adaptive fluency requires a transferReadingTextId.");
            if (transferTextId == state.ReadingTextId)
                throw new InvalidOperationException("Adaptive fluency transfer text must differ from the primary text.");

            var transferText = await db.ReadingTexts.AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == transferTextId
                    && item.IsActive
                    && !item.IsDeleted
                    && item.DifficultyLevel == state.DifficultyLevel
                    && (!profileAgeGroupId.HasValue
                        || item.TargetAgeGroupId == null
                        || item.TargetAgeGroupId == profileAgeGroupId.Value)
                    && (item.ExerciseId == null || item.ExerciseId == exerciseId),
                    cancellationToken);
            if (transferText is null)
                throw new KeyNotFoundException("Adaptive fluency transfer text was not found.");
            state.AdaptiveTransferTextId = transferText.Id;
            state.AdaptiveTransferTitle = transferText.Title;
            state.AdaptiveTransferContent = transferText.Content;
            state.AdaptiveTransferWordCount = transferText.WordCount > 0 ? transferText.WordCount : CountWords(transferText.Content);
            state.AdaptiveTransferQuestions = await db.ReadingQuestions.AsNoTracking()
                .Where(item => item.ReadingTextId == transferText.Id && !item.IsDeleted)
                .OrderBy(item => item.OrderIndex)
                .Select(item => new SessionQuestion
                {
                    QuestionId = item.Id,
                    QuestionText = item.QuestionText,
                    OptionA = item.OptionA,
                    OptionB = item.OptionB,
                    OptionC = item.OptionC,
                    OptionD = item.OptionD,
                    CorrectAnswer = item.CorrectAnswer,
                    Explanation = item.Explanation,
                    BloomLevel = item.BloomLevel,
                    DifficultyLevel = item.DifficultyLevel,
                    OrderIndex = item.OrderIndex,
                    QuestionType = item.Type
                }).ToListAsync(cancellationToken);
            state.AdaptiveTransferQuestions = state.AdaptiveTransferQuestions
                .Where(item => ReadingQuestionQualityRules.HasScorableAnswerKey(item.CorrectAnswer))
                .ToList();
            if (state.AdaptivePrimaryQuestions.Count == 0 || state.AdaptiveTransferQuestions.Count == 0)
                throw new InvalidOperationException("Adaptive fluency primary and transfer texts both require questions.");
            state.TotalSteps = 4;
        }

        if (IsVisualizationExercise(exerciseTypeName)
                || IsEngineType(exerciseEngineType, "visualization"))
        {
            state.VisualizationScenes = await LoadVisualizationScenesAsync(
                exerciseId,
                config,
                difficultyLevel,
                profileAgeGroupId,
                studentId,
                cancellationToken);
            if (state.VisualizationScenes.Count == 0)
                throw new InvalidOperationException("Görselleştirme için seviyenize uygun sahne bulunamadı.");
            state.Questions = state.VisualizationScenes
                .SelectMany(scene => scene.Questions)
                .Select(ToSessionQuestion)
                .ToList();
        }

        var gridSize = !state.AdaptiveEnabled && IsGridExercise(exerciseTypeName, config)
            ? Math.Clamp(
                ReadPositiveInt(effectiveConfig, "gridSize")
                    ?? ReadPositiveInt(ReadObject(effectiveConfig, "grid"), "rows")
                    ?? ReadPositiveInt(config, "gridSize")
                    ?? difficultyLevel + 2,
                3,
                7)
            : (int?)null;
        if (state.AdaptiveEnabled)
        {
            state.TotalSteps = 4;
        }
        else if (gridSize.HasValue)
        {
            state.GridSize = gridSize.Value;
            state.TotalSteps = gridSize.Value * gridSize.Value;
            var values = Enumerable.Range(1, state.TotalSteps).OrderBy(_ => Guid.NewGuid()).ToArray();
            state.Grid = Enumerable.Range(0, gridSize.Value)
                .Select(row => values.Skip(row * gridSize.Value).Take(gridSize.Value).ToArray())
                .ToArray();
        }
        else
        {
            state.TotalSteps = ReadPositiveInt(effectiveConfig, "totalSteps")
                ?? ReadPositiveInt(effectiveConfig, "itemCount")
                ?? ReadPositiveInt(effectiveConfig, "rounds")
                ?? ReadPositiveInt(config, "totalSteps")
                ?? ReadPositiveInt(config, "itemCount")
                ?? ReadPositiveInt(config, "rounds")
                ?? (state.VocabularyWords.Count > 0 ? state.VocabularyWords.Count : (int?)null)
                ?? (IsVisualizationExercise(exerciseTypeName)
                    || IsEngineType(exerciseEngineType, "visualization")
                    ? state.Questions.Count
                    : state.Questions.Count > 0 ? 1 + state.Questions.Count : state.Words.Length);
            if (state.TotalSteps <= 0) state.TotalSteps = 1;
        }

        if (state.VocabularyWords.Count > 0)
            state.TotalSteps = state.VocabularyWords.Count;

        if (IsFocusExercise(exerciseTypeName) || IsFocusEngineType(exerciseEngineType))
        {
            var needsWords = state.FocusMode.Equals("word", StringComparison.OrdinalIgnoreCase)
                || state.FocusMode.Equals("dual", StringComparison.OrdinalIgnoreCase);
            var needsPositions = !state.FocusMode.Equals("word", StringComparison.OrdinalIgnoreCase);
            if (!IsEngineType(exerciseEngineType, "motion_path")
                && (needsWords && state.WordSequence.Length == 0
                    || needsPositions && state.PositionSequence.Length == 0))
            {
                var sequenceLength = Math.Max(
                    Math.Max(state.TotalSteps > 1 ? state.TotalSteps : 20,
                        Math.Max(state.PositionSequence.Length, state.WordSequence.Length)),
                    state.FocusNLevel + 1);
                state.TotalSteps = Math.Clamp(sequenceLength, 1, 500);
                if (needsWords && state.WordSequence.Length == 0)
                    state.WordSequence = CreateFocusWordSequence(
                        state.TotalSteps, state.FocusNLevel, state.WordTargetIndices);
                if (needsPositions && state.PositionSequence.Length == 0)
                    state.PositionSequence = CreateFocusPositionSequence(
                        state.TotalSteps, state.FocusNLevel, state.GridSize, state.PositionTargetIndices);
            }

            state.TotalSteps = Math.Max(
                state.TotalSteps,
                Math.Max(state.PositionSequence.Length, state.WordSequence.Length));
            state.TotalSteps = Math.Clamp(state.TotalSteps, 1, 500);
            if (!IsEngineType(exerciseEngineType, "motion_path")
                && (!new[] { "position", "word", "dual" }.Contains(state.FocusMode, StringComparer.OrdinalIgnoreCase)
                    || state.TotalSteps <= state.FocusNLevel
                    || (needsWords && (state.WordSequence.Length != state.TotalSteps || state.WordSequence.Any(string.IsNullOrWhiteSpace)))
                    || (needsPositions && (state.PositionSequence.Length != state.TotalSteps
                        || state.PositionSequence.Any(position => position < 1 || position > state.GridSize * state.GridSize)))))
                throw new InvalidOperationException("Odaklanma ayarları veya uyaran dizisi geçersiz.");
            if (!IsEngineType(exerciseEngineType, "motion_path")
                && FocusChannels(state).Any(channel => (channel == "position" ? state.PositionTargetIndices : state.WordTargetIndices)
                    .Any(index => index < state.FocusNLevel || index >= state.TotalSteps || !IsFocusTarget(state, channel, index))))
                throw new InvalidOperationException("Focus target indices contradict the stimulus sequence.");
        }

        if (IsVisualExpansionExercise(exerciseTypeName)
            || IsEngineType(exerciseEngineType, "visual_expansion"))
            state.TotalSteps = Math.Clamp(state.TotalSteps, 1, 100);

        if (IsEngineType(exerciseEngineType, "motion_path")
            && string.Equals(ReadString(effectiveConfig, "mode") ?? ReadString(config, "mode") ?? "fixation",
                "fixation", StringComparison.OrdinalIgnoreCase))
        {
            var content = ReadObject(effectiveConfig, "content");
            var fixation = ReadObject(effectiveConfig, "fixation");
            var timing = ReadObject(effectiveConfig, "timing");
            var maxPeripheralCount = Math.Clamp(ReadPositiveInt(content, "maxPeripheralCount")
                ?? ReadPositiveInt(fixation, "maxPeripheralCount") ?? 4, 1, 4);
            state.FixationPeripheralCount = Math.Clamp(
                ReadPositiveInt(content, "peripheralCount")
                    ?? ReadPositiveInt(fixation, "peripheralCount") ?? 0, 0, maxPeripheralCount);
            state.FixationProtocolVersion = isAssessmentMode ? 1 : 2;
            state.FixationHoldMs = Math.Clamp(
                ReadPositiveInt(timing, "holdMs")
                    ?? ReadPositiveInt(ReadObject(effectiveConfig, "movement"), "fixationTimeMs") ?? 2_000,
                50, 10_000);
            state.TotalSteps = Math.Clamp(
                ReadPositiveInt(content, "points")
                    ?? ReadPositiveInt(fixation, "points")
                    ?? state.TotalSteps, 1, 500);
        }

        if (IsRsvp(state)) InitializeRsvp(state, config, effectiveConfig);
        if (state.Tachistoscope is { } tachistoscope) state.TotalSteps = tachistoscope.Count;
        if (state.AssessmentProtocol is { } assessmentPlan)
        {
            state.TotalSteps = assessmentPlan.TotalRounds;
            if (IsVisualExpansionExercise(state))
            {
                state.VisualExpansionCurrentDegrees = state.VisualExpansionStartDegrees = assessmentPlan.ValueAt(0);
                state.VisualExpansionTargetDegrees = assessmentPlan.BlockValues.Last();
                state.VisualExpansionDisplayDurationMs = 200;
                state.VisualExpansionPattern = "horizontal";
                state.VisualExpansionStimulusType = "letter";
            }
        }
        if (IsScanning(state)) InitializeScanning(state, effectiveConfig);
        if (IsSkimming(state)) InitializeSkimming(state, effectiveConfig, config);
        if (IsEngineType(exerciseEngineType, "exam_simulation"))
        {
            var timing = ReadObject(effectiveConfig, "timing");
            var rootTiming = ReadObject(config, "timing");
            var content = ReadObject(effectiveConfig, "content");
            var rootContent = ReadObject(config, "content");
            var minWords = ReadPositiveInt(content, "minWordCount") ?? ReadPositiveInt(rootContent, "minWordCount") ?? 0;
            var maxWords = ReadPositiveInt(content, "maxWordCount") ?? ReadPositiveInt(rootContent, "maxWordCount") ?? 0;
            if (state.WordCount < minWords || maxWords > 0 && state.WordCount > maxWords)
                throw new BusinessRuleException("ExerciseSession.ExamContentUnavailable", "Bu seviyede gerekli uzunlukta sınav metni bulunamadı.");
            state.ExamProtocolVersion = 1;
            state.ReadingMinimumMs = Math.Clamp(ReadNonNegativeInt(timing, "minReadingTimeMs") ?? ReadNonNegativeInt(rootTiming, "minReadingTimeMs") ?? 0, 0, 3_600_000);
            state.ReadingMaximumMs = Math.Clamp(ReadPositiveInt(timing, "maxReadingTimeMs") ?? ReadPositiveInt(rootTiming, "maxReadingTimeMs") ?? 180000, 1000, 3_600_000);
            if (state.ReadingMinimumMs >= state.ReadingMaximumMs)
                throw new BusinessRuleException("ExerciseSession.ExamTimingInvalid", "Minimum okuma süresi, okuma sınırından kısa olmalıdır.");
            state.ReadingPausedMilliseconds = 0;
            state.TimeLimitSeconds = null;
            state.TotalSteps = state.Questions.Count + 1;
        }
        if (IsErrorAnalysis(state)) InitializeErrorAnalysis(state, effectiveConfig);
        if (IsTargetHunt(state)) InitializeTargetHunt(state, effectiveConfig);
        if (IsWordPairs(state)) InitializeWordPairs(state, effectiveConfig);
        if (IsPacedHighlight(state))
        {
            var pacer = ReadObject(effectiveConfig, "pacer");
            var content = ReadObject(effectiveConfig, "content");
            var timing = ReadObject(effectiveConfig, "timing");
            state.GroupingChunkSize = Math.Clamp(ReadPositiveInt(effectiveConfig, "chunkSize")
                ?? ReadPositiveInt(config, "chunkSize") ?? ReadPositiveInt(pacer, "chunkSize")
                ?? ReadPositiveInt(ReadObject(config, "pacer"), "chunkSize") ?? ReadPositiveInt(content, "chunkSize")
                ?? ReadPositiveInt(ReadObject(config, "content"), "chunkSize") ?? 1, 1, 10);
            if (state.ExerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase))
                state.GroupingChunkSize = 1;
            var explicitWpm = ReadPositiveInt(effectiveConfig, "targetWpm")
                ?? ReadPositiveInt(config, "targetWpm") ?? ReadPositiveInt(pacer, "speedWpm")
                ?? ReadPositiveInt(ReadObject(config, "pacer"), "speedWpm");
            var rootTiming = ReadObject(config, "timing");
            var duration = ReadPositiveInt(timing, "durationMs") ?? ReadPositiveInt(rootTiming, "durationMs");
            var delay = ReadNonNegativeInt(timing, "delayMs") ?? ReadNonNegativeInt(rootTiming, "delayMs") ?? 0;
            delay = Math.Clamp(delay, 0, 10000);
            state.GroupingDisplayPaceWpm = explicitWpm.HasValue ? Math.Clamp(explicitWpm.Value, 20, 1500)
                : duration.HasValue ? Math.Clamp(60000m * state.GroupingChunkSize /
                    (Math.Clamp(duration.Value, 1, 10000) + delay), 20, 1500) : 200;
            // Live test 19.11.2026 (C7): the pacer never starts below the student's measured reading speed
            // (average of the last five measured text readings).
            if (!isAssessmentMode && state.ExerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase))
            {
                var measuredWpm = await MeasuredReadingSpeedAsync(studentId, cancellationToken);
                if (measuredWpm > state.GroupingDisplayPaceWpm)
                    state.GroupingDisplayPaceWpm = Math.Clamp(Math.Round(measuredWpm, 0), 20, 1500);
            }
            state.ReadingMinimumMs = (int)Math.Ceiling(state.Words.Length * 60000m / state.GroupingDisplayPaceWpm);
            state.ReadingMaximumMs = (ReadPositiveInt(timing, "timeLimitSec")
                ?? ReadPositiveInt(rootTiming, "timeLimitSec") ?? 0) * 1000;
            if (state.ExerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase))
                state.ReadingMaximumMs = 0; // The target duration selects content; it never cuts a text short.
            state.WordCount = state.Words.Length;
            state.ReadingPausedMilliseconds = 0;
            state.TotalSteps = (int)Math.Ceiling((decimal)state.Words.Length / state.GroupingChunkSize);
            if (state.ExerciseTypeName.Equals("Chunking", StringComparison.OrdinalIgnoreCase))
            {
                var minimumWords = ReadPositiveInt(content, "minWordCount")
                    ?? ReadPositiveInt(ReadObject(config, "content"), "minWordCount") ?? 0;
                var maximumWords = ReadPositiveInt(content, "maxWordCount")
                    ?? ReadPositiveInt(ReadObject(config, "content"), "maxWordCount") ?? 0;
                if (state.WordCount < minimumWords || maximumWords > 0 && state.WordCount > maximumWords)
                    throw new InvalidOperationException("Gruplama metninin gerçek uzunluğu seçilen aralığa uygun değil.");
                state.GroupingVersion = 1;
                state.GroupingChunks = GroupingTextRules.Build(state.Content, state.GroupingChunkSize);
                state.TotalSteps = state.GroupingChunks.Count;
            }
        }
        state.CustomData = customData;
        if (IsEngineType(exerciseEngineType, "regression_reduction") || IsEngineType(exerciseEngineType, "subvocalization_reduction"))
        {
            var content = ReadObject(effectiveConfig, "content");
            var minimumWords = ReadPositiveInt(content, "minWordCount") ?? ReadPositiveInt(ReadObject(config, "content"), "minWordCount") ?? 0;
            var maximumWords = ReadPositiveInt(content, "maxWordCount") ?? ReadPositiveInt(ReadObject(config, "content"), "maxWordCount") ?? 0;
            if (state.Words.Length < minimumWords || maximumWords > 0 && state.Words.Length > maximumWords)
                throw new BusinessRuleException("ExerciseSession.ReadingContentUnavailable", "Okuma metni seçilen kelime bandına uygun değil.");
        }
        if (IsTextFade(state))
        {
            if (state.Words.Length == 0)
                throw new InvalidOperationException("Metin Solma için geçerli bir metin gereklidir.");
            var content = ReadObject(effectiveConfig, "content");
            var minimumWords = ReadPositiveInt(content, "minWordCount") ?? ReadPositiveInt(ReadObject(config, "content"), "minWordCount") ?? 0;
            var maximumWords = ReadPositiveInt(content, "maxWordCount") ?? ReadPositiveInt(ReadObject(config, "content"), "maxWordCount") ?? 0;
            if (state.Words.Length < minimumWords || (maximumWords > 0 && state.Words.Length > maximumWords))
                throw new BusinessRuleException("ExerciseSession.ReadingContentUnavailable", "Metin Solma metni seçilen kelime bandına uygun değil.");
            var fading = ReadObject(effectiveConfig, "fading");
            var rootFading = ReadObject(config, "fading");
            var timing = ReadObject(effectiveConfig, "timing");
            var rootTiming = ReadObject(config, "timing");
            state.FadeDisplayPaceWpm = Math.Clamp(ReadPositiveInt(effectiveConfig, "targetWpm")
                ?? ReadPositiveInt(config, "targetWpm") ?? ReadPositiveInt(fading, "speedWpm")
                ?? ReadPositiveInt(rootFading, "speedWpm") ?? 200, 20, 1500);
            state.FadeLagMs = Math.Clamp(ReadNonNegativeInt(effectiveConfig, "lagMs")
                ?? ReadNonNegativeInt(config, "lagMs") ?? ReadNonNegativeInt(fading, "lagMs")
                ?? ReadNonNegativeInt(rootFading, "lagMs") ?? 3000, 0, 10000);
            state.WordCount = state.Words.Length;
            state.ReadingMinimumMs = state.FadeLagMs + (int)Math.Ceiling(state.WordCount * 60000m / state.FadeDisplayPaceWpm);
            state.ReadingMaximumMs = (ReadNonNegativeInt(timing, "timeLimitSec")
                ?? ReadNonNegativeInt(rootTiming, "timeLimitSec") ?? 0) * 1000;
            state.ReadingPausedMilliseconds = 0;
            state.TotalSteps = state.WordCount;
        }
        return state;
    }

    private static ExerciseActionValidationResponse StartReading(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (IsAdaptiveFluency(state))
        {
            if (state.AdaptiveAwaitingQuestions)
                return Invalid("Complete the current comprehension check before starting the next reading.");
            if (state.AdaptiveStageStartedAt.HasValue)
                return Invalid("This adaptive fluency stage has already started.");
            EnsureTimingStarted(session, state, now);
            state.AdaptiveStageStartedAt = now;
            state.AdaptivePausedSecondsAtStart = session.TotalPausedSeconds;
            return Valid("Okuma aşaması başlatıldı.", state.AdaptiveStage + 1);
        }
        EnsureTimingStarted(session, state, now);
        state.ReadingStartTime ??= now;
        session.SetCurrentStep(Math.Max(session.CurrentStep, 1));
        return Valid("Okuma başlatıldı. Zamanınız işliyor...", nextStep: session.CurrentStep);
    }

    private static ExerciseActionValidationResponse FinishReading(
        ExerciseSession session,
        SessionState state,
        DateTime now,
        bool incomplete)
    {
        if (IsAdaptiveFluency(state))
            return FinishAdaptiveStage(session, state, now);
        if (IsEngineType(state.EngineType, "exam_simulation") && state.ExamProtocolVersion == 1)
        {
            if (!state.ReadingStartTime.HasValue) return Invalid("Önce okumayı başlatın.");
            var elapsed = Math.Max(0, (now - state.ReadingStartTime.Value).TotalMilliseconds);
            if (incomplete && elapsed < state.ReadingMaximumMs || !incomplete && elapsed < state.ReadingMinimumMs)
                return Invalid("Okuma süresi henüz dolmadı.");
            if (!state.ReadingEndTime.HasValue)
            {
                state.ReadingEndTime = now;
                state.ExamReadingTimeMs = (int)Math.Min(state.ReadingMaximumMs, elapsed);
            }
            return Valid("Okuma aşaması tamamlandı; sorulara geçebilirsiniz.", session.CurrentStep);
        }
        if (ExerciseConfigurationRules.NormalizeEngineType(state.EngineType) is "reading_comprehension" or "free_reading" || IsPacedHighlight(state) || IsTextFade(state) || IsRsvp(state) || IsSkimming(state))
        {
            if (IsRsvp(state) && state.RsvpProtocolVersion is not (1 or 2))
                return Invalid("Bu eski RSVP oturumu doğrulanamıyor. Egzersizi yeniden başlatın.");
            if ((IsPacedHighlight(state) || IsTextFade(state)) && (DisplayPace(state) <= 0 || state.ReadingMinimumMs <= 0))
                return Invalid("Bu eski egzersiz oturumu doğrulanamıyor. Egzersizi yeniden başlatın.");
            if (!state.ReadingStartTime.HasValue)
                return Invalid("Önce okumayı başlatın.");
            if (IsSkimming(state) && state.SkimmingProtocolVersion != 1)
                return Invalid("Göz Gezdirme oturumunu yeniden başlatın.");
            if (!state.ReadingEndTime.HasValue)
            {
                var elapsedMs = Math.Max(0, (now - state.ReadingStartTime.Value).TotalMilliseconds
                    - (state.ReadingPausedMilliseconds ?? state.ReadingPausedSeconds * 1000L));
                if (IsSkimming(state) && incomplete && elapsedMs < state.ReadingMaximumMs)
                    return Invalid("İnceleme süresi henüz dolmadı.");
                if (IsPacedHighlight(state) || IsTextFade(state))
                    incomplete |= state.ReadingMaximumMs > 0 && elapsedMs >= state.ReadingMaximumMs;
                if (!incomplete && elapsedMs < state.ReadingMinimumMs)
                    return Invalid("Minimum okuma süresi henüz dolmadı.");
                incomplete |= state.ReadingMaximumMs > 0 && elapsedMs >= state.ReadingMaximumMs;
            }
        }
        EnsureTimingStarted(session, state, now);
        // Without an explicit start the reading phase is the whole timed session, idle time included.
        if (!state.ReadingStartTime.HasValue)
            state.ReadingIdleExcessMilliseconds = state.IdleExcessMilliseconds;
        state.ReadingStartTime ??= state.TimingStartedAt ?? now;
        if (!state.ReadingEndTime.HasValue)
        {
            state.ReadingEndTime = now;
            state.ReadingIncomplete = incomplete;
            if (IsSkimming(state))
                state.SkimmingInspectionMs = (int)Math.Min(state.ReadingMaximumMs, Math.Max(0,
                    (now - state.ReadingStartTime.Value).TotalMilliseconds - (state.ReadingPausedMilliseconds ?? 0)));
            if (IsRsvp(state)) {
                var elapsedMs = Math.Max(0, (now - state.ReadingStartTime.Value).TotalMilliseconds
                    - (state.ReadingPausedMilliseconds ?? 0));
                var cycleMs = state.RsvpDisplayDurationMs + state.RsvpGapMs
                    + (state.RsvpProtocolVersion == 1 ? state.RsvpFixationMs : 0);
                var presentationMs = state.RsvpProtocolVersion == 2 ? Math.Max(0, elapsedMs - state.RsvpFixationMs) : elapsedMs;
                state.RsvpPresentedWords = incomplete
                    ? Math.Min(state.WordCount, (int)Math.Floor((presentationMs + state.RsvpGapMs) / cycleMs))
                    : state.WordCount;
                state.RsvpCompletionPercent = Math.Round(100m * state.RsvpPresentedWords / state.WordCount, 2);
            }
            if (IsPacedHighlight(state))
            {
                var elapsedMs = Math.Max(0, (now - state.ReadingStartTime.Value).TotalMilliseconds
                    - (state.ReadingPausedMilliseconds ?? state.ReadingPausedSeconds * 1000L));
                state.GroupingCompletionPercent = incomplete
                    ? Math.Min(99, Math.Round((decimal)elapsedMs / Math.Max(1, state.ReadingMinimumMs) * 100, 2)) : 100;
            }
            if (IsTextFade(state))
            {
                var elapsedMs = Math.Max(0, (now - state.ReadingStartTime.Value).TotalMilliseconds
                    - (state.ReadingPausedMilliseconds ?? state.ReadingPausedSeconds * 1000L));
                if (state.ReadingMaximumMs > 0) elapsedMs = Math.Min(elapsedMs, state.ReadingMaximumMs);
                var fadedWords = Math.Floor(Math.Max(0, (decimal)elapsedMs - state.FadeLagMs) * state.FadeDisplayPaceWpm / 60000m);
                state.FadeCompletionPercent = incomplete
                    ? Math.Min(99, Math.Round(fadedWords / Math.Max(1, state.WordCount) * 100, 2)) : 100;
            }
        }
        session.SetCurrentStep(Math.Max(session.CurrentStep, 1));
        var seconds = SpeedReadingExerciseSessionRules.CalculateReadingSeconds(
            session.StartTime,
            now,
            state.ReadingStartTime,
            state.ReadingEndTime,
            state.ReadingPausedSeconds + IdleSeconds(state.ReadingIdleExcessMilliseconds));
        var wpm = CalculateReadingWpm(state, seconds);
        var message = wpm.HasValue
            ? "Okuma tamamlandı! Hızınız: " + wpm.Value + " WPM."
            : "Okuma tamamlandı; güvenilir WPM için yeterli ölçüm alınamadı.";
        return Valid(message, session.CurrentStep, currentWpm: wpm);
    }

    private static ExerciseActionValidationResponse FinishAdaptiveStage(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (!state.AdaptiveStageStartedAt.HasValue)
            return Invalid("Adaptive fluency reading has not started.");
        var seconds = SpeedReadingExerciseSessionRules.CalculateActiveSeconds(
            state.AdaptiveStageStartedAt.Value,
            now,
            Math.Max(0, session.TotalPausedSeconds - state.AdaptivePausedSecondsAtStart),
            null,
            false);
        var wordCount = state.AdaptiveStage == 3 ? state.AdaptiveTransferWordCount : state.WordCount;
        var wpm = SpeedReadingExerciseSessionRules.CalculateValidatedRawWpm(wordCount, seconds);
        if (!wpm.HasValue)
            return Invalid("Reliable WPM could not be measured for this stage.");
        state.AdaptiveStageResults.Add(new AdaptiveStageResult
        {
            Stage = state.AdaptiveStage,
            Wpm = wpm.Value,
            ReadingSeconds = seconds
        });
        state.AdaptiveStageStartedAt = null;
        state.AdaptiveAwaitingQuestions = state.AdaptiveStage is 0 or 3;
        if (!state.AdaptiveAwaitingQuestions)
            session.SetCurrentStep(Math.Min(session.TotalSteps, state.AdaptiveStage + 1));
        return Valid(
            state.AdaptiveAwaitingQuestions ? "Okuma tamamlandı; anlama sorularına geçin." : "Amaçlı tekrar tamamlandı.",
            state.AdaptiveStage + 1,
            currentWpm: wpm,
            feedbackData: AdaptiveFeedback(state));
    }

    private static ExerciseActionValidationResponse AdvanceAdaptiveStage(ExerciseSession session, SessionState state)
    {
        if (!IsAdaptiveFluency(state) || state.AdaptiveStageStartedAt.HasValue)
            return Invalid("Adaptive fluency stage cannot be advanced now.");
        if (state.AdaptiveStageResults.All(item => item.Stage != state.AdaptiveStage))
            return Invalid("Complete the current reading before advancing.");
        if (state.AdaptiveAwaitingQuestions && state.Answers.Count != state.Questions.Count)
            return Invalid("Answer all comprehension questions before advancing.");

        if (state.AdaptiveStage == 0)
        {
            state.AdaptiveBaselineComprehension = Math.Round(
                (decimal)state.Answers.Count(item => item.IsCorrect) / state.Questions.Count * 100, 2);
            var baselineWpm = state.AdaptiveStageResults.Single(item => item.Stage == 0).Wpm;
            var change = AdaptiveFluencyRules.ResolveTargetChangePercent(
                state.AdaptiveBaselineComprehension.Value,
                state.AdaptiveIncreaseThreshold,
                state.AdaptiveMaintainThreshold,
                state.AdaptiveSupportThreshold,
                state.AdaptiveIncreasePercent,
                state.AdaptiveDecreasePercent,
                state.AdaptiveSupportDecreasePercent);
            state.AdaptiveTargetWpm = Math.Round(baselineWpm * (1 + change / 100), 0);
            state.AdaptiveBaselineAnswers = state.Answers.Select(item => new SessionAnswer
            {
                QuestionId = item.QuestionId,
                Answer = item.Answer,
                IsCorrect = item.IsCorrect,
                TimeSpentSeconds = item.TimeSpentSeconds,
                BloomLevel = item.BloomLevel,
                OrderIndex = item.OrderIndex,
                QuestionType = item.QuestionType
            }).ToList();
            state.Answers.Clear();
            state.Questions.Clear();
        }
        else if (state.AdaptiveStage == 2)
        {
            state.Questions = state.AdaptiveTransferQuestions.Select(CloneQuestion).ToList();
            state.Answers.Clear();
            state.Content = state.AdaptiveTransferContent;
            state.ReadingTextTitle = state.AdaptiveTransferTitle;
            state.WordCount = state.AdaptiveTransferWordCount;
            state.Words = SplitWords(state.Content);
        }
        else if (state.AdaptiveStage == 3)
        {
            state.AdaptiveTransferComprehension = Math.Round(
                (decimal)state.Answers.Count(item => item.IsCorrect) / state.Questions.Count * 100, 2);
            state.AdaptiveTransferGainPercent = AdaptiveFluencyRules.CalculateTransferGainPercent(
                state.AdaptiveStageResults.Single(item => item.Stage == 0).Wpm,
                state.AdaptiveBaselineComprehension ?? 0,
                state.AdaptiveStageResults.Single(item => item.Stage == 3).Wpm,
                state.AdaptiveTransferComprehension.Value,
                state.AdaptiveMinimumComprehension);
            state.AdaptiveCompleted = true;
            state.AdaptiveAwaitingQuestions = false;
            session.SetCurrentStep(session.TotalSteps);
            return Valid("Aktarım ölçümü tamamlandı.", session.CurrentStep, isCompleted: true, feedbackData: AdaptiveFeedback(state));
        }

        state.AdaptiveStage++;
        state.AdaptiveAwaitingQuestions = false;
        session.SetCurrentStep(Math.Min(session.TotalSteps, state.AdaptiveStage));
        return Valid("Sonraki aşama hazır.", session.CurrentStep, feedbackData: AdaptiveFeedback(state));
    }

    private static ExerciseActionValidationResponse StartFocus(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (!IsFocusExercise(state))
            return Invalid("Focus start is only valid for focus exercises.");
        if (!HasFocusStimulus(state))
            return Invalid("Focus exercise data is unavailable for server validation.");

        state.FocusStartTime ??= now.ToUniversalTime();
        return Valid(
            "Odak egzersizi başlatıldı.",
            nextStep: session.CurrentStep,
            isCompleted: false,
            isCorrect: null);
    }

    private static ExerciseActionValidationResponse PresentVisualExpansion(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (!IsVisualExpansionExercise(state))
            return Invalid("Visual expansion presentation is not valid for this exercise.");
        if (state.VisualExpansionExpectedStimuli.Length > 0)
        {
            // A refresh or a retried request can ask for the same round again.
            // Replaying the server-owned stimulus is idempotent and lets the
            // learner continue without creating a second round.
            var existingFeedback = JsonSerializer.SerializeToElement(new
            {
                round = state.VisualExpansionRound,
                stimuli = state.VisualExpansionExpectedStimuli,
                displayDurationMs = state.VisualExpansionDisplayDurationMs,
                degrees = state.VisualExpansionCurrentDegrees,
                isPractice = state.AssessmentProtocol?.IsPractice(state.VisualExpansionRound) == true
            }, JsonOptions);
            return Valid("Görsel genişleme uyaranı hazır.", state.VisualExpansionRound, feedbackData: existingFeedback);
        }
        if (state.VisualExpansionRound >= state.TotalSteps)
            return Invalid("All visual expansion rounds are complete.");

        state.VisualExpansionExpectedStimuli = VisualExpansionRoundRules.CreateStimuli(
            session.Id.GetHashCode(),
            state.VisualExpansionRound,
            state.VisualExpansionStimulusType,
            state.VisualExpansionPattern.Equals("radial", StringComparison.OrdinalIgnoreCase) ? 4 : 2,
            state.VisualExpansionProtocolVersion == 2 || state.AssessmentProtocol is not null ? state.VisualExpansionPreviousStimuli : null).ToArray();
        state.VisualExpansionPresentedAt = now.ToUniversalTime();
        state.VisualExpansionPausedMilliseconds = 0;
        state.VisualExpansionPausedAt = null;
        state.VisualExpansionPausedSecondsAtPresentation = session.TotalPausedSeconds;
        var feedback = JsonSerializer.SerializeToElement(new
        {
            round = state.VisualExpansionRound,
            stimuli = state.VisualExpansionExpectedStimuli,
            displayDurationMs = state.VisualExpansionDisplayDurationMs,
            degrees = state.VisualExpansionCurrentDegrees,
            isPractice = state.AssessmentProtocol?.IsPractice(state.VisualExpansionRound) == true
        }, JsonOptions);
        return Valid("Görsel genişleme uyaranı hazır.", state.VisualExpansionRound, feedbackData: feedback);
    }

    private static ExerciseActionValidationResponse AnswerVisualExpansion(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request,
        DateTime now)
    {
        if (!IsVisualExpansionExercise(state)
            || state.VisualExpansionExpectedStimuli.Length == 0
            || !state.VisualExpansionPresentedAt.HasValue)
            return Invalid("No visual expansion round is awaiting an answer.");

        var elapsedMs = (int)Math.Round(Math.Max(0,
            (now.ToUniversalTime() - state.VisualExpansionPresentedAt.Value).TotalMilliseconds
            - state.VisualExpansionPausedMilliseconds));
        var result = VisualExpansionRoundRules.Evaluate(
            state.VisualExpansionExpectedStimuli,
            request.Answers ?? [],
            elapsedMs,
            state.VisualExpansionDisplayDurationMs,
            // The answer is sent after the stimulus is hidden. Keep a
            // generous response grace period so a learner who needs a few
            // seconds to type, or a gateway retry, cannot turn a valid round
            // into a fatal assessment error.
            state.VisualExpansionDisplayDurationMs + 60_000);
        if (!result.IsAccepted)
        {
            state.VisualExpansionExpectedStimuli = [];
            state.VisualExpansionPresentedAt = null;
            return Invalid("Visual expansion answer arrived outside its response window.");
        }

        var isPractice = state.AssessmentProtocol?.IsPractice(state.VisualExpansionRound) == true;
        if (!isPractice) session.Advance(result.IsCorrect);
        var responseTimeMs = Math.Max(0, elapsedMs - state.VisualExpansionDisplayDurationMs);
        state.VisualExpansionRoundResults.Add(new VisualExpansionRoundState(
            state.VisualExpansionRound + 1, state.VisualExpansionCurrentDegrees,
            state.VisualExpansionDisplayDurationMs, responseTimeMs, result.IsCorrect, isPractice));
        if (!isPractice)
        {
            state.VisualExpansionMaxPresentedDistance = Math.Max(state.VisualExpansionMaxPresentedDistance, state.VisualExpansionCurrentDegrees);
            state.VisualExpansionAverageResponseTimeMs = (int)Math.Round(state.VisualExpansionRoundResults.Where(item => !item.IsPractice).Average(item => item.ResponseTimeMs));
        }
        state.VisualExpansionRound++;
        var nextDifficulty = VisualExpansionRoundRules.AdvanceDifficulty(
            state.VisualExpansionCurrentDegrees,
            state.VisualExpansionTargetDegrees,
            state.VisualExpansionDisplayDurationMs,
            result.IsCorrect,
            state.VisualExpansionConsecutiveCorrect,
            staged: !state.IsAssessmentMode);
        state.VisualExpansionCurrentDegrees = state.AssessmentProtocol?.ValueAt(state.VisualExpansionRound) ?? nextDifficulty.Degrees;
        state.VisualExpansionDisplayDurationMs = state.AssessmentProtocol is null ? nextDifficulty.DisplayDurationMs : 200;
        state.VisualExpansionConsecutiveCorrect = nextDifficulty.ConsecutiveCorrect;
        state.VisualExpansionPreviousStimuli = state.VisualExpansionProtocolVersion == 2 || state.AssessmentProtocol is not null ? state.VisualExpansionExpectedStimuli : [];
        state.VisualExpansionExpectedStimuli = [];
        state.VisualExpansionPresentedAt = null;
        return Valid(
            session.AssessmentAttemptId.HasValue ? "Yanıt kaydedildi." : result.IsCorrect ? "Doğru." : "Yanlış.",
            state.VisualExpansionRound,
            isCompleted: state.VisualExpansionRound >= state.TotalSteps,
            isCorrect: session.AssessmentAttemptId.HasValue ? null : result.IsCorrect,
            feedbackData: JsonSerializer.SerializeToElement(new { responseTimeMs }, JsonOptions));
    }

    private static ExerciseActionValidationResponse PresentFixation(
        ExerciseSession session, SessionState state, DateTime now)
    {
        if (!IsValidatedFixation(state))
            return Invalid("Fixation presentation is not valid for this exercise.");
        if (state.FixationRound >= state.TotalSteps)
            return Invalid("All fixation rounds are complete.");
        if (state.FixationExpectedStimuli.Length == 0)
        {
            state.FixationExpectedStimuli = VisualExpansionRoundRules.CreateStimuli(
                session.Id.GetHashCode(), state.FixationRound, "letter", state.FixationPeripheralCount,
                state.FixationProtocolVersion == 2 ? state.FixationPreviousStimuli : null).ToArray();
            state.FixationPresentedAt = now.ToUniversalTime();
            state.FixationPausedMilliseconds = 0;
            state.FixationPausedAt = null;
        }

        var feedback = JsonSerializer.SerializeToElement(new
        {
            round = state.FixationRound,
            stimuli = state.FixationExpectedStimuli,
            holdMs = state.FixationHoldMs
        }, JsonOptions);
        return Valid("Sabitleme uyaranı hazır.", state.FixationRound, feedbackData: feedback);
    }

    private static ExerciseActionValidationResponse AnswerFixation(
        ExerciseSession session, SessionState state, ExerciseActionRequest request, DateTime now)
    {
        if (!IsValidatedFixation(state) || state.FixationExpectedStimuli.Length == 0
            || !state.FixationPresentedAt.HasValue)
            return Invalid("No fixation round is awaiting an answer.");

        // The client first moves the target (150 ms), then shows its cue (200 ms).
        var exposureMs = state.FixationHoldMs + 350;
        var elapsedMs = Math.Max(0, (now.ToUniversalTime() - state.FixationPresentedAt.Value).TotalMilliseconds
            - state.FixationPausedMilliseconds);
        if (elapsedMs < exposureMs)
            return Invalid("Sabitleme gösterimi henüz tamamlanmadı.");
        var responseTimeMs = (int)Math.Min(int.MaxValue, Math.Round(elapsedMs - exposureMs));
        var expected = state.FixationExpectedStimuli.Select(item => item.Trim().ToUpperInvariant()).Order().ToArray();
        var submitted = (request.Answers ?? []).Select(item => item.Trim().ToUpperInvariant()).Order().ToArray();
        var isCorrect = expected.SequenceEqual(submitted);
        session.Advance(isCorrect);
        state.FixationRoundResults.Add(new FixationRoundState(state.FixationRound + 1, state.FixationHoldMs, responseTimeMs, isCorrect));
        state.FixationRound++;
        state.FixationPreviousStimuli = state.FixationProtocolVersion == 2 ? state.FixationExpectedStimuli : [];
        state.FixationExpectedStimuli = [];
        state.FixationPresentedAt = null;
        state.FocusCompleted = state.FixationRound >= state.TotalSteps;
        return Valid("Sabitleme yanıtı kaydedildi.", state.FixationRound,
            isCompleted: state.FocusCompleted,
            isCorrect: session.AssessmentAttemptId.HasValue ? null : isCorrect,
            feedbackData: JsonSerializer.SerializeToElement(new { responseTimeMs }, JsonOptions));
    }

    private static int CalculateVisualExpansionDegrees(SessionState state, int round)
    {
        var start = Math.Clamp(state.VisualExpansionStartDegrees, 2, 60);
        var target = Math.Clamp(state.VisualExpansionTargetDegrees, start, 60);
        if (state.TotalSteps <= 1)
            return start;

        var progress = Math.Clamp((double)round / (state.TotalSteps - 1), 0d, 1d);
        return (int)Math.Round(start + ((target - start) * progress), MidpointRounding.AwayFromZero);
    }

    private static ExerciseActionValidationResponse AdvanceFocus(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request,
        DateTime now)
    {
        if (!IsFocusExercise(state) || !state.IsAssessmentMode)
            return Invalid("Focus step streaming is only valid for assessments.");
        if (!HasFocusStimulus(state))
            return Invalid("Focus exercise data is unavailable for server validation.");
        if (!state.FocusStartTime.HasValue)
            return Invalid("Focus exercise has not been started.");
        if (request.Index is not { } index
            || index < 0
            || index >= state.TotalSteps)
            return Invalid("A valid focus trial index is required.");
        if (index != state.FocusPresentedIndex + 1)
            return Invalid("Focus trials must be requested in sequence.");

        var speedMs = Math.Max(1, state.FocusSpeedMs);
        var focusStart = state.FocusStartTime ?? session.StartTime;
        var expectedIndex = FocusTrialTimingRules.ExpectedIndex(
            focusStart.AddMilliseconds(state.FocusPausedMilliseconds), now, 0, speedMs, state.TotalSteps);
        if (!FocusTrialTimingRules.CanPresent(index, state.FocusPresentedIndex, expectedIndex))
            return Invalid("Focus step arrived outside its trial time window.");

        state.FocusPresentedIndex = index;
        state.FocusPresentedAt = now.ToUniversalTime();
        state.FocusPausedSecondsAtPresentation = session.TotalPausedSeconds;
        state.FocusPausedMillisecondsAtPresentation = state.FocusPausedMilliseconds;
        var feedback = JsonSerializer.SerializeToElement(new
        {
            index,
            position = (state.FocusMode.Equals("position", StringComparison.OrdinalIgnoreCase)
                || state.FocusMode.Equals("dual", StringComparison.OrdinalIgnoreCase))
                && index < state.PositionSequence.Length
                ? state.PositionSequence[index]
                : (int?)null,
            word = (state.FocusMode.Equals("word", StringComparison.OrdinalIgnoreCase)
                || state.FocusMode.Equals("dual", StringComparison.OrdinalIgnoreCase))
                && index < state.WordSequence.Length
                ? state.WordSequence[index]
                : null,
            mode = state.FocusMode,
            level = state.FocusNLevel
        }, JsonOptions);
        return Valid("Odak uyaranı hazır.", index, feedbackData: feedback);
    }

    private static ExerciseActionValidationResponse StartExamQuestion(
        ExerciseSession session, SessionState state, ExerciseActionRequest request, DateTime now)
    {
        if (session.Status != OwnedExerciseSessionStatus.Active)
            return Invalid("Sınav duraklatılmışken soru başlatılamaz.");
        if (state.ExamProtocolVersion == 1 && !state.ReadingEndTime.HasValue)
            return Invalid("Önce metin okuma aşamasını tamamlayın.");
        var next = state.Questions.FirstOrDefault(question => state.Answers.All(answer => answer.QuestionId != question.QuestionId));
        if (next is null || request.QuestionId != next.QuestionId)
            return Invalid("Sıradaki sınav sorusunu başlatın.");
        if (state.ExamQuestionId != next.QuestionId || !state.ExamQuestionStartedAt.HasValue)
        {
            state.ExamQuestionId = next.QuestionId;
            state.ExamQuestionStartedAt = now;
            state.ExamPausedSecondsAtStart = session.TotalPausedSeconds;
        }
        var elapsed = Math.Max(0, (now - state.ExamQuestionStartedAt!.Value).TotalSeconds
            - Math.Max(0, session.TotalPausedSeconds - state.ExamPausedSecondsAtStart));
        var remainingSeconds = (int)Math.Ceiling(Math.Max(0, state.ExamQuestionTimeSeconds - elapsed));
        return Valid("Sınav sorusu başlatıldı.", session.CurrentStep,
            feedbackData: JsonSerializer.SerializeToElement(new { remainingSeconds }, JsonOptions));
    }

    private static ExerciseActionValidationResponse AnswerQuestion(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request,
        DateTime now)
    {
        if (state.ComprehensionProtocolVersion == 1 && !state.ReadingEndTime.HasValue)
            return Invalid("Önce okumayı tamamlayın.");
        if (IsSkimming(state) && (state.SkimmingProtocolVersion != 1 || !state.ReadingEndTime.HasValue))
            return Invalid("Önce metin incelemesini tamamlayın.");
        if (!request.QuestionId.HasValue
            || (!request.IsTimeout && string.IsNullOrWhiteSpace(request.Answer)))
            return Invalid("Soru ID ve cevap gereklidir.");
        var question = state.Questions.SingleOrDefault(item => item.QuestionId == request.QuestionId.Value);
        if (question is null)
            return Invalid("Soru bu oturuma ait değil.");
        var existingAnswer = state.Answers.SingleOrDefault(item => item.QuestionId == question.QuestionId);
        if (existingAnswer is not null)
        {
            // A refresh, timeout race, or retry can repeat the same question
            // action after the answer has already been persisted. Treat that
            // request as idempotent so the student can continue the session.
            var assessmentSession = IsEngineType(state.EngineType, "exam_simulation") || session.AssessmentAttemptId.HasValue
                || IsEngineType(state.EngineType, "reading_comprehension") && state.ComprehensionMode != "learning";
            return new ExerciseActionValidationResponse(
                true,
                "Bu soru daha önce yanıtlandı; kayıt mevcut.",
                null,
                session.CurrentStep,
                null,
                state.Answers.Count == state.Questions.Count,
                assessmentSession ? null : existingAnswer.IsCorrect,
                assessmentSession ? null : question.CorrectAnswer,
                assessmentSession ? null : question.Explanation,
                null,
                null);
        }

        var exam = IsEngineType(state.EngineType, "exam_simulation");
        var responseSeconds = Math.Max(0, (request.ResponseTime ?? 0) / 1000);
        var timedOut = request.IsTimeout;
        if (exam)
        {
            if (state.ExamQuestionId != question.QuestionId || !state.ExamQuestionStartedAt.HasValue)
                return Invalid("Önce sınav sorusunu başlatın.");
            var elapsed = Math.Max(0, (now - state.ExamQuestionStartedAt.Value).TotalSeconds
                - Math.Max(0, session.TotalPausedSeconds - state.ExamPausedSecondsAtStart));
            if (request.IsTimeout && elapsed < state.ExamQuestionTimeSeconds)
                return Invalid("Soru süresi henüz dolmadı.");
            timedOut |= elapsed >= state.ExamQuestionTimeSeconds;
            responseSeconds = (int)Math.Min(state.ExamQuestionTimeSeconds, elapsed);
        }
        var answer = timedOut
            ? TimeoutAnswer
            : NormalizeOptionAnswer(request.Answer);
        if (answer is null)
            return Invalid("Cevap A, B, C veya D olmalıdır.");

        var isCorrect = !timedOut
            && string.Equals(answer, question.CorrectAnswer.Trim(), StringComparison.OrdinalIgnoreCase);
        session.RecordAnswer(
            question.QuestionId,
            answer,
            isCorrect,
            responseSeconds,
            question.BloomLevel,
            question.QuestionType);
        state.Answers.Add(new SessionAnswer
        {
            QuestionId = question.QuestionId,
            Answer = answer,
            IsCorrect = isCorrect,
            TimeSpentSeconds = responseSeconds,
            BloomLevel = question.BloomLevel,
            OrderIndex = question.OrderIndex,
            QuestionType = question.QuestionType
        });
        var isAssessment = exam || session.AssessmentAttemptId.HasValue
            || IsEngineType(state.EngineType, "reading_comprehension") && state.ComprehensionMode != "learning";
        return new ExerciseActionValidationResponse(
            true,
            timedOut
                ? (isAssessment ? "Süre doldu; cevap kaydedildi." : "Süre doldu!")
                : (isAssessment ? "Cevap kaydedildi." : (isCorrect ? "Doğru cevap!" : "Yanlış cevap.")),
            null,
            session.CurrentStep,
            null,
            state.Answers.Count == state.Questions.Count,
            isAssessment ? null : isCorrect,
            isAssessment ? null : question.CorrectAnswer,
            isAssessment ? null : question.Explanation,
            null,
            exam ? JsonSerializer.SerializeToElement(new { timedOut, responseTimeSeconds = responseSeconds }, JsonOptions) : null);
    }

    private static ExerciseActionValidationResponse Advance(ExerciseSession session, SessionState state)
    {
        if (state.Words.Length == 0)
            return AdvanceGeneric(session);
        state.CurrentWordIndex = Math.Min(state.Words.Length, state.CurrentWordIndex + 1);
        session.SetCurrentStep(Math.Min(session.TotalSteps, state.CurrentWordIndex));
        return Valid(
            state.CurrentWordIndex >= state.Words.Length ? "Okuma tamamlandı." : string.Empty,
            session.CurrentStep,
            state.CurrentWordIndex < state.Words.Length ? state.Words[state.CurrentWordIndex] : null,
            state.CurrentWordIndex >= state.Words.Length);
    }

    private static ExerciseActionValidationResponse ClickGrid(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request)
    {
        if (request.Number is not { } number)
            return Invalid("A grid number is required.");

        if (state.Grid is { Length: > 0 })
        {
            var grid = state.Grid.SelectMany(row => row ?? []).ToArray();
            if (request.Index is not { } cellIndex
                || cellIndex < 0
                || cellIndex >= grid.Length
                || grid[cellIndex] != number)
                return Invalid("Grid cell does not match the server-owned layout.");
        }

        var expected = state.CurrentNumber!.Value;
        var isCorrect = number == expected;
        if (isCorrect)
        {
            session.Advance();
            state.CurrentNumber++;
        }
        else
        {
            session.RecordIncorrectAttempt();
        }
        var completed = state.CurrentNumber > state.TotalSteps;
        var isAssessment = session.AssessmentAttemptId.HasValue;
        return new ExerciseActionValidationResponse(
            isAssessment || isCorrect,
            isAssessment ? "Yanıt kaydedildi." : (isCorrect ? "Doğru!" : $"Yanlış! Doğru sıra: {expected}"),
            isAssessment ? null : (completed ? null : state.CurrentNumber),
            session.CurrentStep,
            null,
            completed,
            isAssessment ? null : isCorrect,
            null,
            null,
            null,
            null);
    }

    private static ExerciseActionValidationResponse AdvanceGeneric(ExerciseSession session)
    {
        session.AdvanceUnscored();
        return Valid(
            session.CurrentStep >= session.TotalSteps ? "Egzersiz tamamlandı." : string.Empty,
            session.CurrentStep,
            isCompleted: session.CurrentStep >= session.TotalSteps,
            isCorrect: null);
    }

    private async Task<ExerciseActionValidationResponse> ReviewVocabularyAsync(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request,
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var vocabularyItemId = ReadGuid(request.CustomData, "vocabularyItemId");
        if (!vocabularyItemId.HasValue)
            return Invalid("Kelime yanıtı bu oturumdaki merkezi kelime havuzuyla eşleşmiyor.");
        var itemId = vocabularyItemId.Value;
        var vocabularyWord = state.VocabularyWords.SingleOrDefault(item => item.Id == itemId);
        var reviewKind = ReadString(request.CustomData, "reviewKind")?.Trim().ToLowerInvariant();
        if (vocabularyWord is null || string.IsNullOrWhiteSpace(reviewKind))
        {
            return Invalid("Kelime yanıtı bu oturumdaki merkezi kelime havuzuyla eşleşmiyor.");
        }

        if (state.VocabularyLearnThenQuiz && state.VocabularyMode == "learning")
        {
            if (reviewKind is not ("known" or "unknown")
                || state.VocabularyLearnedIds.Contains(itemId)
                || state.VocabularyWords[state.VocabularyLearnedIds.Count].Id != itemId)
                return Invalid("Önce kelime kartlarını sırayla tamamlayın.");
            state.VocabularyLearnedIds.Add(itemId);
            if (state.VocabularyLearnedIds.Count == state.VocabularyWords.Count) state.VocabularyMode = "quiz";
            // Self-report is a learning acknowledgement, not a verified answer or SRS promotion.
            return Valid("Kelime kartı incelendi.", session.CurrentStep, isCorrect: reviewKind == "known");
        }

        if (state.VocabularyLearnThenQuiz && reviewKind is not ("quiz" or "timeout"))
            return Invalid("Öğrenmeden sonra test sorularını yanıtlayın.");

        bool isCorrect;
        if (state.VocabularyMode == "quiz" && reviewKind == "quiz")
        {
            var submittedQuestionType = ReadString(request.CustomData, "questionType")?.Trim().ToLowerInvariant();
            var selectedAnswer = ReadString(request.CustomData, "selectedAnswer")?.Trim();
            if (submittedQuestionType is not ("word" or "definition") || string.IsNullOrWhiteSpace(selectedAnswer))
                return Invalid("Kelime quiz yanıtı doğrulanabilir bir seçenek içermiyor.");
            if (submittedQuestionType != vocabularyWord.QuestionType)
                return Invalid("Kelime quiz yönü bu oturumdaki soruyla eşleşmiyor.");
            var expectedAnswer = vocabularyWord.QuestionType == "word"
                ? vocabularyWord.Definition
                : vocabularyWord.Word;
            isCorrect = string.Equals(selectedAnswer, expectedAnswer, StringComparison.OrdinalIgnoreCase);
        }
        else if (state.VocabularyMode != "quiz" && reviewKind == "known")
        {
            isCorrect = true;
        }
        else if ((state.VocabularyMode != "quiz" && reviewKind is "unknown" or "timeout")
            || (state.VocabularyMode == "quiz" && reviewKind == "timeout"))
        {
            isCorrect = false;
        }
        else
        {
            return Invalid("Kelime yanıt türü desteklenmiyor.");
        }

        if (state.Answers.Any(item => item.QuestionId == itemId))
            return Invalid("Bu kelime yanıtı daha önce kaydedildi.");
        if (state.VocabularyMode == "quiz" && (state.Answers.Count >= state.VocabularyWords.Count
            || state.VocabularyWords[state.Answers.Count].Id != itemId))
            return Invalid("Test kelimelerini oturumdaki sırayla yanıtlayın.");

        var vocabularyExists = await db.VocabularyItems.AsNoTracking()
            .AnyAsync(item => item.Id == itemId && !item.IsDeleted, cancellationToken);
        if (!vocabularyExists)
            return Invalid("Kelime artık merkezi havuzda bulunmuyor.");

        var priorProgress = await db.UserVocabularyProgresses
            .OrderByDescending(progress => progress.CreatedAt)
            .FirstOrDefaultAsync(progress => progress.UserId == studentId
                && progress.VocabularyItemId == itemId, cancellationToken);
        var currentBox = Math.Clamp(priorProgress?.Box ?? 1, 1, 5);
        var previewBox = isCorrect ? Math.Min(5, currentBox + 1) : 1;
        var masteredNow = isCorrect && previewBox == 5 && priorProgress?.HasBeenMastered != true;

        session.RecordAnswer(
            itemId,
            reviewKind == "quiz" ? ReadString(request.CustomData, "selectedAnswer")! : reviewKind,
            isCorrect,
            Math.Max(request.ResponseTime ?? 0, 0) / 1_000,
            bloomLevel: 0);
        state.Answers.Add(new SessionAnswer
        {
            QuestionId = itemId,
            Answer = reviewKind == "quiz" ? ReadString(request.CustomData, "selectedAnswer")! : reviewKind,
            IsCorrect = isCorrect,
            TimeSpentSeconds = Math.Max(request.ResponseTime ?? 0, 0) / 1_000,
            BloomLevel = 0
        });

        return Valid(
            isCorrect ? "Kelime bilindi olarak kaydedildi." : "Kelime tekrar havuzuna alındı.",
            session.CurrentStep,
            isCompleted: session.CurrentStep >= session.TotalSteps,
            isCorrect: isCorrect,
            feedbackData: JsonSerializer.SerializeToElement(new
            {
                box = previewBox,
                masteredNow
            }, JsonOptions));
    }

    private static ExerciseActionValidationResponse ValidateFocusMatch(
        ExerciseSession session,
        SessionState state,
        ExerciseActionRequest request,
        string channel,
        DateTime now)
    {
        if (!IsFocusExercise(state)
            || !FocusChannels(state).Contains(channel, StringComparer.OrdinalIgnoreCase)
            || (channel == "position" && state.PositionSequence.Length == 0)
            || (channel == "word" && state.WordSequence.Length == 0))
            return Invalid("Focus exercise data is unavailable for server validation.");
        if (!state.FocusStartTime.HasValue)
            return Invalid("Focus exercise has not been started.");

        if (request.Index is not { } index
            || index < 0
            || index >= state.TotalSteps)
            return Invalid("A valid focus trial index is required.");

        if (state.FocusResponses.Any(item =>
                item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                && item.Index == index))
            return Invalid("This focus trial was already recorded.");

        var lastIndex = channel.Equals("position", StringComparison.OrdinalIgnoreCase)
            ? state.FocusLastPositionIndex
            : state.FocusLastWordIndex;
        if (!lastIndex.HasValue)
        {
            lastIndex = state.FocusResponses
                .Where(item => item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase))
                .Select(item => (int?)item.Index)
                .Max();
        }
        if (lastIndex.HasValue && index < lastIndex.Value)
            return Invalid("Focus responses must be submitted in trial order.");

        var speedMs = Math.Max(1, state.FocusSpeedMs);
        if (state.IsAssessmentMode)
        {
            if (!FocusTrialTimingRules.IsCurrentTrial(index, state.FocusPresentedIndex))
                return Invalid("Focus response does not match the currently presented trial.");
            if (state.FocusPresentedAt.HasValue
                && !FocusTrialTimingRules.IsAssessmentResponseOnTime(
                    state.FocusPresentedAt.Value.AddMilliseconds(Math.Max(0, state.FocusPausedMilliseconds - state.FocusPausedMillisecondsAtPresentation)),
                    now,
                    0,
                    speedMs))
                return Invalid("Focus response arrived after the trial window.");
        }
        else
        {
            var focusStart = state.FocusStartTime ?? session.StartTime;
            var expectedIndex = FocusTrialTimingRules.ExpectedIndex(
                focusStart.AddMilliseconds(state.FocusPausedMilliseconds), now, 0, speedMs, state.TotalSteps);
            if (index < expectedIndex - 1 || index > expectedIndex + 1)
                return Invalid("Focus response arrived outside its trial time window.");
        }

        var isCorrect = IsFocusTarget(state, channel, index);
        state.FocusResponses.Add(new FocusResponse { Channel = channel, Index = index, IsCorrect = isCorrect });
        if (channel.Equals("position", StringComparison.OrdinalIgnoreCase))
            state.FocusLastPositionIndex = index;
        else
            state.FocusLastWordIndex = index;
        session.Advance(isCorrect);
        var isAssessment = session.AssessmentAttemptId.HasValue;
        return new ExerciseActionValidationResponse(
            true,
            isAssessment ? "Yanıt kaydedildi." : (isCorrect ? "Doğru." : "Yanlış."),
            null,
            session.CurrentStep,
            null,
            false,
            isAssessment ? null : isCorrect,
            null,
            null,
            null,
            isAssessment ? null : BuildFocusFeedback(state));
    }

    private static ExerciseActionValidationResponse CompleteFocus(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (!IsFocusExercise(state))
            return AdvanceGeneric(session);
        if (!HasFocusStimulus(state))
            return Invalid("Focus exercise data is unavailable for server validation.");
        if (state.IsAssessmentMode && state.FocusPresentedIndex < state.TotalSteps - 1)
            return Invalid("All focus trials must be presented before completion.");
        if (!state.FocusStartTime.HasValue)
            return Invalid("Focus exercise has not been started.");
        var activeMilliseconds = (now - state.FocusStartTime.Value).TotalMilliseconds
            - state.FocusPausedMilliseconds;
        if (!state.IsAssessmentMode && activeMilliseconds < (double)state.TotalSteps * state.FocusSpeedMs)
            return Invalid("All focus stimulus windows must elapse before completion.");
        if (state.IsAssessmentMode && (!state.FocusPresentedAt.HasValue
            || (now - state.FocusPresentedAt.Value).TotalMilliseconds
                - Math.Max(0, state.FocusPausedMilliseconds - state.FocusPausedMillisecondsAtPresentation) < state.FocusSpeedMs))
            return Invalid("The final focus stimulus window must elapse before completion.");
        if (!state.FocusCompleted)
        {
            foreach (var channel in FocusChannels(state))
            {
                var length = channel == "position"
                    ? state.PositionSequence.Length
                    : state.WordSequence.Length;
                for (var index = 0; index < length; index++)
                {
                    if (IsFocusTarget(state, channel, index)
                        && !state.FocusResponses.Any(item =>
                            item.Channel.Equals(channel, StringComparison.OrdinalIgnoreCase)
                            && item.Index == index))
                    {
                        state.FocusResponses.Add(new FocusResponse
                        {
                            Channel = channel,
                            Index = index,
                            IsCorrect = false,
                            IsMiss = true
                        });
                        session.Advance(false);
                    }
                }
            }
            state.FocusCompleted = true;
            session.SetCurrentStep(session.TotalSteps);
        }

        return Valid(
            "Odak egzersizi tamamlandı.",
            session.TotalSteps,
            isCompleted: true,
            isCorrect: null,
            feedbackData: session.AssessmentAttemptId.HasValue ? null : BuildFocusFeedback(state));
    }

    private static string[] CreateFocusWordSequence(
        int totalSteps,
        int nLevel,
        IReadOnlyCollection<int> configuredTargetIndices)
    {
        var wordPool = new[]
        {
            "kitap", "kalem", "masa", "bulut", "deniz", "orman", "şehir", "bardak",
            "çiçek", "güneş", "anahtar", "köprü", "tren", "elma", "kedi", "kuş",
            "dağ", "pencere", "çanta", "yıldız", "nehir", "ekmek", "saat", "top",
            "kapı", "telefon", "ağaç", "yol", "ay", "su"
        };
        var targetIndices = configuredTargetIndices.ToHashSet();
        var hasConfiguredTargets = targetIndices.Count > 0;
        var sequence = new string[totalSteps];

        for (var index = 0; index < sequence.Length; index++)
        {
            var isTarget = index >= nLevel
                && (hasConfiguredTargets
                    ? targetIndices.Contains(index)
                    : index == nLevel || Random.Shared.Next(4) == 0);
            if (isTarget)
            {
                sequence[index] = sequence[index - nLevel];
                continue;
            }

            var nextWord = wordPool[Random.Shared.Next(wordPool.Length)];
            while (index >= nLevel
                && string.Equals(nextWord, sequence[index - nLevel], StringComparison.OrdinalIgnoreCase))
            {
                nextWord = wordPool[Random.Shared.Next(wordPool.Length)];
            }
            sequence[index] = nextWord;
        }

        return sequence;
    }

    private static int[] CreateFocusPositionSequence(
        int totalSteps,
        int nLevel,
        int gridSize,
        IReadOnlyCollection<int> configuredTargetIndices)
    {
        var targetIndices = configuredTargetIndices.ToHashSet();
        if (targetIndices.Count > 0)
            return CreateConfiguredFocusPositions(totalSteps, nLevel, gridSize, targetIndices);
        var sequence = new int[totalSteps];
        var positionCount = gridSize * gridSize;

        for (var index = 0; index < sequence.Length; index++)
        {
            bool AllowsPosition(int position) => index == 0
                || position != sequence[index - 1]
                || (nLevel == 1 && (index < 2 || sequence[index - 1] != sequence[index - 2]));
            var isTarget = index >= nLevel
                && (index == nLevel || Random.Shared.Next(4) == 0);
            if (isTarget && !AllowsPosition(sequence[index - nLevel]))
                isTarget = false;
            if (isTarget)
            {
                sequence[index] = sequence[index - nLevel];
                continue;
            }

            var candidates = Enumerable.Range(1, positionCount)
                .Where(position => AllowsPosition(position)
                    && (index < nLevel || position != sequence[index - nLevel])
                    // Keep the first eligible target possible after the warm-up.
                    && (nLevel == 1 || index != nLevel - 1 || position != sequence[0]))
                .ToArray();
            sequence[index] = candidates[Random.Shared.Next(candidates.Length)];
        }

        return sequence;
    }

    private static int[] CreateConfiguredFocusPositions(int totalSteps, int nLevel, int gridSize, HashSet<int> targets)
    {
        if (targets.Any(index => index < nLevel || index >= totalSteps))
            throw new InvalidOperationException("N-back konum hedefleri uyaran dizisinin dışında.");

        // Target-linked positions share a root. Reserve different values for all
        // neighbouring roots before choosing random positions, including future targets.
        var roots = new int[totalSteps];
        var neighbours = Enumerable.Range(0, totalSteps).Select(_ => new HashSet<int>()).ToArray();
        for (var index = 0; index < totalSteps; index++)
            roots[index] = targets.Contains(index) ? roots[index - nLevel] : index;

        void RequireDifferent(int first, int second)
        {
            first = roots[first]; second = roots[second];
            if (first == second)
                throw new InvalidOperationException("N-back konum hedefleri ardışık tekrar sınırıyla çelişiyor.");
            neighbours[first].Add(second); neighbours[second].Add(first);
        }
        for (var index = 1; index < totalSteps; index++)
        {
            if (nLevel > 1 || (index > 1 && targets.Contains(index - 1)))
                RequireDifferent(index, index - 1);
            if (index >= nLevel && !targets.Contains(index))
                RequireDifferent(index, index - nLevel);
        }

        var sequence = new int[totalSteps];
        for (var index = 0; index < totalSteps; index++)
        {
            if (roots[index] != index) { sequence[index] = sequence[roots[index]]; continue; }
            var excluded = neighbours[index].Where(root => root < index).Select(root => sequence[root]).ToHashSet();
            var candidates = Enumerable.Range(1, gridSize * gridSize).Where(position => !excluded.Contains(position)).ToArray();
            // At most N earlier roots are still reachable; a 3x3 grid has spare positions for N <= 5.
            sequence[index] = candidates[Random.Shared.Next(candidates.Length)];
        }
        return sequence;
    }

    private static bool IsFocusTarget(SessionState state, string channel, int index)
    {
        var nLevel = Math.Max(1, state.FocusNLevel);
        if (index < nLevel)
            return false;
        if (channel == "position")
            return state.PositionSequence[index] == state.PositionSequence[index - nLevel];
        return string.Equals(
            state.WordSequence[index],
            state.WordSequence[index - nLevel],
            StringComparison.OrdinalIgnoreCase);
    }

    private static string[] FocusChannels(SessionState state) =>
        state.FocusMode.Equals("dual", StringComparison.OrdinalIgnoreCase)
            ? ["position", "word"]
            : state.FocusMode.Equals("word", StringComparison.OrdinalIgnoreCase)
                ? ["word"]
                : ["position"];

    private static bool IsFocusExercise(SessionState state) =>
        IsFocusExercise(state.ExerciseTypeName) || IsFocusEngineType(state.EngineType);

    private static bool IsTachistoscope(string typeName, string engineType, JsonElement config)
    {
        if (typeName.Equals("Tachistoscope", StringComparison.OrdinalIgnoreCase)) return true;
        if (typeName.Equals("RSVP", StringComparison.OrdinalIgnoreCase)) return false;
        var nested = ReadObject(config, "engineConfig");
        var mode = ReadString(nested, "mode") ?? ReadString(config, "mode");
        var type = ReadString(nested, "engineType") ?? ReadString(config, "engineType") ?? engineType;
        return type.Equals("text_stream", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(mode, "rsvp", StringComparison.OrdinalIgnoreCase);
    }

    private static void InvalidateTachistoscopePresentations(ExerciseSession session)
    {
        var cache = JsonSerializer.SerializeToNode(ParseJsonOrEmpty(session.ProcessedActionsJson), JsonOptions)!.AsObject();
        foreach (var item in cache.ToArray())
        {
            if (item.Value?["feedbackData"]?["stimulus"] is not null)
                cache.Remove(item.Key);
        }
        session.SetProcessedActions(cache.ToJsonString());
    }

    // The whole level-5 vocabulary (about 1,300 words in production) must fit: an alphabetical cut would drop late letters.
    private const int MaxTachistoscopeVocabulary = 3000;

    private async Task<TachistoscopeState> CreateTachistoscopeAsync(JsonElement config, int difficulty,
        Guid? ageGroupId, CancellationToken cancellationToken)
    {
        var timing = ReadObject(config, "timing");
        var content = ReadObject(config, "content");
        var adaptive = ReadObject(config, "adaptive");
        var type = (ReadString(content, "type") ?? "word").ToLowerInvariant();
        var level = Math.Clamp(difficulty, 1, 5);
        var duration = Math.Clamp(ReadPositiveInt(config, "displayDurationMs")
            ?? ReadPositiveInt(timing, "durationMs") ?? 500, 50, 5000);
        var min = Math.Clamp(ReadPositiveInt(adaptive, "minDurationMs") ?? 50, 50, 5000);
        var max = Math.Clamp(ReadPositiveInt(adaptive, "maxDurationMs") ?? Math.Max(1000, duration), min, 5000);
        var state = new TachistoscopeState
        {
            ContentType = type,
            Count = Math.Clamp(ReadPositiveInt(config, "totalStimuli") ?? ReadPositiveInt(content, "count") ?? 20, 1, 500),
            DisplayDurationMs = Math.Clamp(duration, min, max),
            InitialDurationMs = Math.Clamp(duration, min, max),
            MinDurationMs = min, MaxDurationMs = max,
            AdaptiveEnabled = ReadProperty(adaptive, "enabled").ValueKind != JsonValueKind.False,
            TargetLength = ReadPositiveInt(content, "length")
                ?? (type == "letter" ? level : type == "number" ? level + 2 : level * 2 + 1)
        };
        if (type is not ("word" or "phrase" or "number" or "letter"))
            throw new ArgumentException("Takistoskop içerik türü word, phrase, number veya letter olmalıdır.");
        var customItems = ReadStringArray(content, "items").Select(item => item.Trim())
            .Where(item => item.Length is > 0 and <= 100).Distinct().Take(500).ToArray();
        if (string.Equals(ReadString(content, "source"), "custom", StringComparison.OrdinalIgnoreCase))
        {
            if (customItems.Length == 0) throw new ArgumentException("Takistoskop özel içerik listesi boş olamaz.");
            state.Pool = customItems;
            state.Source = "custom";
            // Explicit custom content must never be replaced with generated numbers or letters.
            state.ContentType = type;
        }
        else if (type is "word" or "phrase")
        {
            // content.maxVocabularyLevel keeps the pool to everyday words whatever the exercise level:
            // difficulty comes from display time and length, not from vocabulary difficulty.
            var vocabularyLevel = Math.Min(level, Math.Clamp(ReadPositiveInt(content, "maxVocabularyLevel") ?? level, 1, 5));
            var words = await db.VocabularyItems.AsNoTracking()
                .Where(item => !item.IsDeleted && item.DifficultyLevel <= vocabularyLevel
                    && (item.TargetAgeGroupId == null || item.TargetAgeGroupId == ageGroupId))
                .OrderBy(item => item.Word).Select(item => item.Word).Take(MaxTachistoscopeVocabulary).ToListAsync(cancellationToken);
            state.Pool = words.Select(word => word.Trim()).Where(word => word.Length is >= 2 and <= 20
                && word.All(char.IsLetter) && !TachistoscopeWordExclusions.IsExcluded(word)).Distinct().ToArray();
            state.Source = state.Pool.Length > 0 ? "vocabulary_items" : "default_pool";
            if (state.Pool.Length == 0) state.Pool = [.. TachistoscopeContent.DefaultWords];
            if (type == "phrase")
            {
                // Live test 19.11.2026: meaningful phrases from TachistoscopePhrases instead of random word pairs; the
                // session's order is fixed by a stored seed and every length in the adaptive range is covered.
                var phraseLength = state.TargetLength;
                var minimum = ReadPositiveInt(adaptive, "minLength") ?? phraseLength;
                var maximum = Math.Max(minimum, ReadPositiveInt(adaptive, "maxLength") ?? phraseLength);
                state.ContentSeed = Random.Shared.Next();
                state.Pool = TachistoscopePhrases.Pool(state.ContentSeed.Value, minimum, maximum);
                state.Source = "phrase_list";
            }
        }
        if (state.Pool.Length > 0)
            state.TargetLength = Math.Clamp(state.TargetLength, state.Pool.Min(word => word.Length), state.Pool.Max(word => word.Length));
        var maximumLength = state.Pool.Length > 0 ? state.Pool.Max(word => word.Length) : 12;
        state.MinTargetLength = Math.Clamp(ReadPositiveInt(adaptive, "minLength") ?? state.TargetLength, 1, maximumLength);
        state.MaxTargetLength = Math.Clamp(ReadPositiveInt(adaptive, "maxLength") ?? maximumLength, state.MinTargetLength, maximumLength);
        state.TargetLength = Math.Clamp(state.TargetLength, state.MinTargetLength, state.MaxTargetLength);
        state.InitialTargetLength = state.TargetLength;
        return state;
    }

    private static ExerciseActionValidationResponse PresentTachistoscope(SessionState state, ExerciseActionRequest request, DateTime now)
    {
        var tachistoscope = state.Tachistoscope;
        if (tachistoscope is null || request.Index != tachistoscope.Round || tachistoscope.Round >= tachistoscope.Count)
            return Invalid("Takistoskop turu geçerli değil. Egzersizi yeniden başlatın.");
        if (tachistoscope.PresentedAt is null)
        {
            tachistoscope.ExpectedStimulus = tachistoscope.SelectStimulus();
            tachistoscope.PresentedAt = now;
        }
        return Valid("Takistoskop uyaranı hazır.", tachistoscope.Round, feedbackData: JsonSerializer.SerializeToElement(new
        {
            round = tachistoscope.Round, stimulus = tachistoscope.ExpectedStimulus,
            displayDurationMs = tachistoscope.DisplayDurationMs, targetLength = tachistoscope.TargetLength,
            isPractice = tachistoscope.AssessmentProtocol?.IsPractice(tachistoscope.Round) == true
        }, JsonOptions));
    }

    private static ExerciseActionValidationResponse AnswerTachistoscope(ExerciseSession session, SessionState state,
        ExerciseActionRequest request, DateTime now)
    {
        var tachistoscope = state.Tachistoscope;
        if (tachistoscope is null || request.Index != tachistoscope.Round || tachistoscope.PresentedAt is null
            || tachistoscope.ExpectedStimulus.Length == 0 || request.Answer is null || request.Answer.Length > 100)
            return Invalid("Yanıt bekleyen geçerli bir Takistoskop turu yok.");
        var elapsed = (now - tachistoscope.PresentedAt.Value).TotalMilliseconds;
        if (elapsed < tachistoscope.DisplayDurationMs)
            return Invalid("Takistoskop gösterimi bitmeden yanıt gönderilemez.");
        var correct = tachistoscope.Record(tachistoscope.ExpectedStimulus, request.Answer,
            (int)Math.Clamp(elapsed - tachistoscope.DisplayDurationMs, 0, int.MaxValue));
        if (!tachistoscope.Trials.Last().IsPractice) session.Advance(correct);
        tachistoscope.ExpectedStimulus = string.Empty;
        tachistoscope.PresentedAt = null;
        return Valid(session.AssessmentAttemptId.HasValue ? "Yanıt kaydedildi." : correct ? "Doğru." : "Yanlış.",
            tachistoscope.Round, isCompleted: tachistoscope.Round >= tachistoscope.Count,
            isCorrect: session.AssessmentAttemptId.HasValue ? null : correct,
            feedbackData: JsonSerializer.SerializeToElement(new
            {
                round = tachistoscope.Round, displayDurationMs = tachistoscope.DisplayDurationMs,
                targetLength = tachistoscope.TargetLength,
                trial = session.AssessmentAttemptId.HasValue ? null : tachistoscope.Trials.Last()
            }, JsonOptions));
    }

    private static int? ReadGridTimeLimit(JsonElement config)
    {
        var timing = ReadObject(config, "timing");
        var milliseconds = ReadPositiveInt(timing, "maxReadingTimeMs");
        return ReadPositiveInt(config, "timeLimitSeconds")
            ?? ReadPositiveInt(config, "timeLimit")
            ?? ReadPositiveInt(ReadObject(config, "rules"), "timeLimit")
            ?? ReadPositiveInt(timing, "timeLimitSec")
            ?? (milliseconds.HasValue ? (int)Math.Ceiling(milliseconds.Value / 1000d) : null);
    }

    private static bool IsTimedOut(ExerciseSession session, SessionState state, DateTime now) =>
        !IsErrorAnalysis(state) && !IsTargetHunt(state) && !IsWordPairs(state) && !IsScanning(state) && !IsSkimming(state) && !(state.TimingStartsOnAction && !state.TimingStartedAt.HasValue)
        && session.IsTimedOut(now, state.TimingStartedAt, state.TimingPausedSecondsBeforeStart);

    private static void EnsureTimingStarted(
        ExerciseSession session,
        SessionState state,
        DateTime now)
    {
        if (state.TimingStartedAt.HasValue)
            return;

        state.TimingStartedAt = now.ToUniversalTime();
        state.TimingPausedSecondsBeforeStart = Math.Max(0, session.TotalPausedSeconds);
        // Idle time before the session clock started lies outside the measured time.
        state.IdleExcessMilliseconds = 0;
    }

    private static int GetTimingPausedSeconds(ExerciseSession session, SessionState state) =>
        state.TimingStartedAt.HasValue
            ? Math.Max(0, session.TotalPausedSeconds - Math.Max(0, state.TimingPausedSecondsBeforeStart))
            : Math.Max(0, session.TotalPausedSeconds);

    private static DateTime GetTimingStartTime(
        ExerciseSession session,
        SessionState state,
        DateTime now) =>
        state.TimingStartedAt
        ?? (state.TimingStartsOnAction ? now : session.StartTime);

    private static decimal? CalculateReadingWpm(SessionState state, int fallbackSeconds)
    {
        if (state.ComprehensionMode == "learning" || !SupportsServerReadingMeasurement(state)) return null;
        var seconds = state.ReadingPausedMilliseconds.HasValue
            ? (decimal)Math.Max(0, (state.ReadingEndTime!.Value - state.ReadingStartTime!.Value).TotalMilliseconds
                - state.ReadingPausedMilliseconds.Value - state.ReadingIdleExcessMilliseconds) / 1000m
            : fallbackSeconds;
        return SpeedReadingExerciseSessionRules.CalculateValidatedRawWpm(state.WordCount, seconds);
    }

    private static bool SupportsServerReadingMeasurement(SessionState state) =>
        state.Tachistoscope is null && IsReadingExerciseFlow(state)
        && !IsEngineType(state.EngineType, "exam_simulation")
        && !IsVocabularyState(state)
        && !IsFocusExercise(state)
        && !IsVisualizationExercise(state.ExerciseTypeName) && !IsEngineType(state.EngineType, "visualization")
        && !state.ReadingIncomplete
        && !IsEngineType(state.EngineType, "subvocalization_reduction")
        && state.EngineType is not ("word_highlight" or "text_stream" or "text_fade" or "regression_reduction" or "scan_find" or "scanning" or "skimming")
        && state.ReadingStartTime.HasValue
        && state.ReadingEndTime.HasValue;

    private async Task<decimal> MeasuredReadingSpeedAsync(Guid studentId, CancellationToken cancellationToken)
    {
        if (studentId == Guid.Empty)
            return 0;
        // Only measured readings of a whole text (placement test included); other exercise types do not measure reading speed.
        var latest = await db.ReadingSessions.AsNoTracking()
            .Where(item => item.UserId == studentId && item.IsMeasured && !item.IsRejected && item.CalculatedWpm > 0)
            .OrderByDescending(item => item.CompletedAt)
            .Take(5)
            .Select(item => (decimal)item.CalculatedWpm)
            .ToListAsync(cancellationToken);
        return latest.Count == 0 ? 0 : latest.Average();
    }

    private static bool IsPacedHighlight(SessionState state) =>
        ExerciseConfigurationRules.NormalizeEngineType(state.EngineType) == "word_highlight"
        && (state.ExerciseTypeName.Equals("Chunking", StringComparison.OrdinalIgnoreCase)
            || state.ExerciseTypeName.Equals("SpeedReading", StringComparison.OrdinalIgnoreCase));

    private static bool IsWordGrouping(string exerciseTypeName, string exerciseEngineType, JsonElement effectiveConfig, JsonElement config) =>
        ExerciseConfigurationRules.IsWordGrouping(exerciseTypeName, exerciseEngineType,
            ReadString(effectiveConfig, "mode") ?? ReadString(config, "mode"));

    private static bool IsTextFade(SessionState state) =>
        ExerciseConfigurationRules.NormalizeEngineType(state.EngineType) == "text_fade";

    private static decimal DisplayPace(SessionState state) =>
        IsTextFade(state) ? state.FadeDisplayPaceWpm : state.GroupingDisplayPaceWpm;

    private static bool HasFocusStimulus(SessionState state) =>
        state.FocusMode.Equals("word", StringComparison.OrdinalIgnoreCase)
            ? state.WordSequence.Length >= state.TotalSteps
            : state.FocusMode.Equals("dual", StringComparison.OrdinalIgnoreCase)
                ? state.PositionSequence.Length >= state.TotalSteps
                    && state.WordSequence.Length >= state.TotalSteps
                : state.PositionSequence.Length >= state.TotalSteps;

    private static bool IsFocusExercise(string exerciseTypeName) =>
        exerciseTypeName.Contains("focus", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("attention", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("fixation", StringComparison.OrdinalIgnoreCase);

    private static bool IsFocusEngineType(string engineType)
    {
        try
        {
            return ExerciseConfigurationRules.NormalizeEngineType(engineType) is
                "focus" or "attention_training" or "motion_path";
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsObservationOnlyMotionPath(SessionState state) =>
        IsEngineType(state.EngineType, "motion_path");

    private static bool IsValidatedFixation(SessionState state) =>
        IsEngineType(state.EngineType, "motion_path") && state.FixationPeripheralCount > 0;

    private static bool IsEngineType(string engineType, string expectedEngineType)
    {
        try
        {
            return ExerciseConfigurationRules.NormalizeEngineType(engineType)
                .Equals(expectedEngineType, StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsAdaptiveFluency(SessionState state) => state.AdaptiveEnabled;

    private static bool IsAdaptiveFluency(string exerciseTypeName, JsonElement config)
    {
        if (exerciseTypeName.Contains("adaptivefluency", StringComparison.OrdinalIgnoreCase)
            || exerciseTypeName.Contains("adaptive fluency", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ReadString(config, "engineType"), "adaptive_fluency", StringComparison.OrdinalIgnoreCase))
            return true;
        var nestedConfig = ReadObject(config, "engineConfig");
        return string.Equals(ReadString(nestedConfig, "engineType"), "adaptive_fluency", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAdaptiveFluency(
        string exerciseTypeName,
        string exerciseEngineType,
        JsonElement config) =>
        string.Equals(exerciseEngineType, "adaptive_fluency", StringComparison.OrdinalIgnoreCase)
        || IsAdaptiveFluency(exerciseTypeName, config);

    private static SessionQuestion CloneQuestion(SessionQuestion question) => new()
    {
        QuestionId = question.QuestionId,
        QuestionText = question.QuestionText,
        OptionA = question.OptionA,
        OptionB = question.OptionB,
        OptionC = question.OptionC,
        OptionD = question.OptionD,
        CorrectAnswer = question.CorrectAnswer,
        Explanation = question.Explanation,
        BloomLevel = question.BloomLevel,
        DifficultyLevel = question.DifficultyLevel,
        OrderIndex = question.OrderIndex,
        QuestionType = question.QuestionType
    };

    private static JsonElement AdaptiveFeedback(SessionState state) => JsonSerializer.SerializeToElement(new
    {
        stage = state.AdaptiveStage,
        targetWpm = state.AdaptiveTargetWpm,
        purpose = state.AdaptiveStage is 1 or 2 && state.AdaptivePurposes.Length >= state.AdaptiveStage
            ? state.AdaptivePurposes[state.AdaptiveStage - 1]
            : state.AdaptiveStage == 3 ? "Yeni metinde hızınızı ve anlamanızı koruyun." : "Başlangıç düzeyinizi ölçün.",
        baselineComprehension = state.AdaptiveBaselineComprehension,
        transferComprehension = state.AdaptiveTransferComprehension,
        transferGainPercent = state.AdaptiveTransferGainPercent,
        completed = state.AdaptiveCompleted,
        stageResults = state.AdaptiveStageResults
    }, JsonOptions);

    private static bool IsVisualExpansionExercise(string exerciseTypeName) =>
        exerciseTypeName.Contains("visualexpansion", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("visual expansion", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("görsel genişleme", StringComparison.OrdinalIgnoreCase);

    private static bool IsVisualExpansionExercise(SessionState state) =>
        IsVisualExpansionExercise(state.ExerciseTypeName)
        || IsEngineType(state.EngineType, "visual_expansion");

    private static bool IsVisualizationExercise(string exerciseTypeName) =>
        exerciseTypeName.Contains("visualization", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("visualisation", StringComparison.OrdinalIgnoreCase);

    private static bool IsVocabularyState(SessionState state) =>
        state.VocabularyWords.Count > 0 || state.ExerciseTypeName.Contains("vocabulary", StringComparison.OrdinalIgnoreCase)
        || state.EngineType.Equals("vocabulary_builder", StringComparison.OrdinalIgnoreCase);

    private static bool IsVocabularyExercise(string exerciseTypeName, JsonElement config) =>
        exerciseTypeName.Contains("vocabulary", StringComparison.OrdinalIgnoreCase)
        || exerciseTypeName.Contains("kelime", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ReadString(config, "engineType"), "vocabulary_builder", StringComparison.OrdinalIgnoreCase);

    private static bool IsGridExercise(string exerciseTypeName, JsonElement config)
    {
        if (exerciseTypeName.Contains("schulte", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ReadString(config, "engineType"), "grid_interaction", StringComparison.OrdinalIgnoreCase))
            return true;

        var nestedConfig = ReadObject(config, "engineConfig");
        return string.Equals(ReadString(nestedConfig, "engineType"), "grid_interaction", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<List<VocabularyWordState>> LoadVocabularyWordsAsync(
        JsonElement config,
        Guid? profileAgeGroupId,
        int exerciseDifficultyLevel,
        Guid studentId,
        string mode,
        CancellationToken cancellationToken)
    {
        var vocabulary = ReadObject(config, "vocabulary");
        var configuredIds = ReadGuidArray(config, "vocabularyItemIds")
            .Concat(ReadGuidArray(vocabulary, "itemIds"))
            .Distinct()
            .ToArray();

        var query = db.VocabularyItems.AsNoTracking()
            .Where(item => !item.IsDeleted
                && (item.TargetAgeGroupId == null
                    || (profileAgeGroupId.HasValue && item.TargetAgeGroupId == profileAgeGroupId.Value)));
        var progressQuery = db.UserVocabularyProgresses.AsNoTracking().Where(p => p.UserId == studentId && !p.IsDeleted);
        if (mode == "review") {
            var now = DateTime.UtcNow;
            query = query.Where(item => progressQuery.Where(p => p.VocabularyItemId == item.Id)
                .OrderByDescending(p => p.CreatedAt).Select(p => (DateTime?)p.NextReviewDate).FirstOrDefault() <= now);
        }
        if (configuredIds.Length > 0)
        {
            var items = await query.Where(item => Enumerable.Contains(configuredIds, item.Id))
                .ToListAsync(cancellationToken);
            var byId = items.ToDictionary(item => item.Id);
            var selected = configuredIds
                .Where(byId.ContainsKey)
                .Select(id => ToVocabularyWordState(byId[id]))
                .ToList();
            if (mode != "review" && ReadBoolean(vocabulary, "requireFullPool") == true
                && selected.Count != Math.Clamp(ReadPositiveInt(vocabulary, "count") ?? 10, 1, 50))
                throw new InvalidOperationException("Seçilen kelime listesi çalışma için gereken kelime sayısını karşılamıyor.");
            await ApplyVocabularyBoxesAsync(selected, studentId, cancellationToken);
            return selected;
        }

        var category = ReadString(vocabulary, "category");
        var difficulty = ReadPositiveInt(vocabulary, "difficultyLevel") ?? exerciseDifficultyLevel;
        var count = Math.Clamp(ReadPositiveInt(vocabulary, "count") ?? 10, 1, 50);
        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(item => item.Category == category.Trim());
        if (difficulty is >= 1 and <= 5)
            query = query.Where(item => item.DifficultyLevel == difficulty);

        if (mode != "review" && ReadBoolean(vocabulary, "requireFullPool") == true)
        {
            // Exclude ambiguous pairs before random selection so pool sufficiency cannot depend on shuffle order.
            var eligible = query;
            query = query.Where(item => eligible.Count(other => other.Word.Trim().ToLower() == item.Word.Trim().ToLower()) == 1
                && eligible.Count(other => other.Definition.Trim().ToLower() == item.Definition.Trim().ToLower()) == 1);
        }

        // Prefer less-used words for this student; randomize ties without transferring the entire pool.
        var candidates = await query.OrderBy(item => db.ExerciseSessionAnswers.Count(answer => answer.QuestionId == item.Id
                && db.ExerciseSessions.Any(session => session.Id == answer.SessionId && session.StudentId == studentId)))
            .ThenBy(_ => EF.Functions.Random()).Take(500).ToListAsync(cancellationToken);
        if (mode == "quiz" || ReadBoolean(config, "learnThenQuiz") == true) {
            var seenWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenDefinitions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            candidates = candidates.Where(item => !seenWords.Contains(item.Word) && !seenDefinitions.Contains(item.Definition)
                && seenWords.Add(item.Word) && seenDefinitions.Add(item.Definition)).ToList();
        }
        var selectedWords = candidates.Take(count)
            .Select(ToVocabularyWordState)
            .ToList();
        if (mode != "review" && ReadBoolean(vocabulary, "requireFullPool") == true && selectedWords.Count < count)
            throw new InvalidOperationException($"Bu çalışma için {count} benzersiz kelime gerekiyor; uygun kelime havuzu yetersiz.");
        await ApplyVocabularyBoxesAsync(selectedWords, studentId, cancellationToken);
        return selectedWords;
    }

    private async Task ApplyVocabularyBoxesAsync(List<VocabularyWordState> words, Guid studentId, CancellationToken cancellationToken)
    {
        var ids = words.Select(w => w.Id).ToList();
        var progress = await db.UserVocabularyProgresses.AsNoTracking().Where(p => p.UserId == studentId && !p.IsDeleted && ids.Contains(p.VocabularyItemId)).ToListAsync(cancellationToken);
        foreach (var word in words) word.Box = progress.Where(p => p.VocabularyItemId == word.Id).OrderByDescending(p => p.CreatedAt).FirstOrDefault()?.Box ?? 1;
    }

    private static VocabularyWordState ToVocabularyWordState(VocabularyItem item) => new()
    {
        Id = item.Id,
        Word = item.Word,
        Definition = item.Definition,
        ExampleSentence = item.ExampleSentence,
        Synonyms = item.Synonyms,
        Antonyms = item.Antonyms,
        Category = item.Category,
        DifficultyLevel = item.DifficultyLevel
    };

    private async Task<List<VisualizationSceneState>> LoadVisualizationScenesAsync(
        Guid exerciseId,
        JsonElement config,
        int difficultyLevel,
        Guid? profileAgeGroupId,
        Guid studentId,
        CancellationToken cancellationToken)
    {
        var nested = ReadObject(config, "engineConfig");
        var sceneConfig = ReadProperty(nested, "scenes").ValueKind == JsonValueKind.Array ? nested : config;
        var configuredScenes = ReadVisualizationScenes(sceneConfig, difficultyLevel, profileAgeGroupId);
        if (configuredScenes.Count > 0)
            return await SelectVisualizationScenesAsync(configuredScenes, studentId, exerciseId, cancellationToken);

        var scenes = await db.VisualizationScenes.AsNoTracking()
            .Where(item => item.ExerciseId == exerciseId
                && !item.IsDeleted
                && item.DifficultyLevel == difficultyLevel
                && (!profileAgeGroupId.HasValue
                    || item.TargetAgeGroupId == null
                    || item.TargetAgeGroupId == profileAgeGroupId.Value))
            .OrderBy(item => item.DisplayOrder)
            .ToListAsync(cancellationToken);
        if (scenes.Count == 0)
            return [];

        var sceneIds = scenes.Select(item => item.Id).ToHashSet();
        var questions = await db.VisualizationQuestions.AsNoTracking()
            .Where(item => sceneIds.Contains(item.SceneId) && !item.IsDeleted)
            .OrderBy(item => item.DisplayOrder)
            .ToListAsync(cancellationToken);
        var questionsByScene = questions
            .GroupBy(item => item.SceneId)
            .ToDictionary(group => group.Key, group => group.ToList());

        var available = scenes.Select(scene => new VisualizationSceneState
        {
            SceneId = scene.Id.ToString("D"),
            Description = scene.Description,
            ImageUrl = scene.ImageUrl,
            Duration = scene.Duration,
            DisplayOrder = scene.DisplayOrder,
            Questions = questionsByScene.GetValueOrDefault(scene.Id, [])
                .Select(question => new VisualizationQuestionState
                {
                    QuestionId = question.Id,
                    QuestionText = question.QuestionText,
                    Options = ParseOptions(question.OptionsJson).ToList(),
                    CorrectAnswer = question.CorrectAnswer,
                    QuestionType = question.QuestionType,
                    DisplayOrder = question.DisplayOrder,
                    HintText = question.HintText
                })
                .ToList()
        }).ToList();
        return await SelectVisualizationScenesAsync(available, studentId, exerciseId, cancellationToken);
    }

    private async Task<List<VisualizationSceneState>> SelectVisualizationScenesAsync(
        List<VisualizationSceneState> scenes, Guid studentId, Guid exerciseId, CancellationToken cancellationToken)
    {
        if (scenes.Count <= 3) return scenes;
        // A bounded, owner/exercise-scoped history prevents loading a student's entire training history.
        var snapshots = await db.ExerciseSessions.AsNoTracking()
            .Where(session => session.StudentId == studentId && session.ExerciseId == exerciseId)
            .OrderByDescending(session => session.StartTime).ThenByDescending(session => session.Id)
            .Take(200).Select(session => session.SessionDataJson).ToListAsync(cancellationToken);
        var usage = new Dictionary<string, (int Count, int Recency)>(StringComparer.Ordinal);
        for (var index = 0; index < snapshots.Count; index++)
        {
            var previous = ReadProperty(ParseJsonOrEmpty(snapshots[index]), "visualizationScenes");
            if (previous.ValueKind != JsonValueKind.Array) continue;
            foreach (var id in previous.EnumerateArray().Select(scene => ReadString(scene, "sceneId"))
                .Where(id => id is not null).Distinct())
            {
                var seen = usage.GetValueOrDefault(id!, (Count: 0, Recency: int.MaxValue));
                usage[id!] = (seen.Count + 1, Math.Min(seen.Recency, index));
            }
        }
        var selected = scenes.DistinctBy(scene => scene.SceneId)
            .OrderBy(scene => usage.GetValueOrDefault(scene.SceneId).Count)
            .ThenByDescending(scene => usage.GetValueOrDefault(scene.SceneId, (Count: 0, Recency: int.MaxValue)).Recency)
            .ThenBy(_ => Random.Shared.Next()).Take(3).OrderBy(_ => Random.Shared.Next()).ToList();
        for (var index = 0; index < selected.Count; index++) selected[index].DisplayOrder = index;
        return selected;
    }

    private static List<VisualizationSceneState> ReadVisualizationScenes(JsonElement config, int difficultyLevel, Guid? profileAgeGroupId)
    {
        var scenesElement = ReadProperty(config, "scenes");
        if (scenesElement.ValueKind != JsonValueKind.Array)
            scenesElement = ReadProperty(config, "Scenes");
        if (scenesElement.ValueKind != JsonValueKind.Array)
            return [];

        var scenes = new List<VisualizationSceneState>();
        foreach (var scene in scenesElement.EnumerateArray())
        {
            if (scene.ValueKind != JsonValueKind.Object)
                continue;
            var levelMetadata = ReadProperty(scene, "difficultyLevel");
            if (levelMetadata.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)
                && (levelMetadata.ValueKind != JsonValueKind.Number || !levelMetadata.TryGetInt32(out var sceneLevel)
                    || sceneLevel is < 1 or > 5 || sceneLevel != difficultyLevel))
                continue;
            var ageMetadata = ReadProperty(scene, "targetAgeGroupId");
            if (ageMetadata.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)
                && (ageMetadata.ValueKind != JsonValueKind.String || !Guid.TryParse(ageMetadata.GetString(), out var sceneAgeGroup)
                    || sceneAgeGroup == Guid.Empty || (profileAgeGroupId.HasValue && sceneAgeGroup != profileAgeGroupId.Value)))
                continue;
            var description = ReadString(scene, "description")?.Trim();
            if (string.IsNullOrWhiteSpace(description))
                continue;

            var questions = new List<VisualizationQuestionState>();
            var questionsElement = ReadProperty(scene, "questions");
            if (questionsElement.ValueKind != JsonValueKind.Array)
                questionsElement = ReadProperty(scene, "Questions");
            if (questionsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var question in questionsElement.EnumerateArray())
                {
                    var questionId = ReadString(question, "questionId") ?? ReadString(question, "id");
                    if (!Guid.TryParse(questionId, out var parsedQuestionId))
                        continue;
                    questions.Add(new VisualizationQuestionState
                    {
                        QuestionId = parsedQuestionId,
                        QuestionText = ReadString(question, "questionText") ?? ReadString(question, "text") ?? string.Empty,
                        Options = ReadStringArray(question, "options").ToList(),
                        CorrectAnswer = ReadString(question, "correctAnswer") ?? string.Empty,
                        QuestionType = ReadString(question, "questionType") ?? "detail",
                        DisplayOrder = ReadPositiveInt(question, "displayOrder") ?? questions.Count,
                        HintText = ReadString(question, "hintText")
                    });
                }
            }

            scenes.Add(new VisualizationSceneState
            {
                SceneId = ReadString(scene, "sceneId") ?? ReadString(scene, "id") ?? Guid.NewGuid().ToString("D"),
                Description = description,
                ImageUrl = ReadString(scene, "imageUrl"),
                Duration = ReadPositiveInt(scene, "duration") ?? 30,
                DisplayOrder = ReadPositiveInt(scene, "displayOrder") ?? scenes.Count,
                Steps = ReadStringArray(scene, "steps").ToList(),
                StepDurationMs = ReadPositiveInt(scene, "stepDurationMs") ?? 3000,
                Questions = questions
            });
        }

        return scenes.OrderBy(item => item.DisplayOrder).ToList();
    }

    private static SessionQuestion ToSessionQuestion(VisualizationQuestionState question) => new()
    {
        QuestionId = question.QuestionId,
        QuestionText = question.QuestionText,
        OptionA = question.Options.ElementAtOrDefault(0) ?? string.Empty,
        OptionB = question.Options.ElementAtOrDefault(1) ?? string.Empty,
        OptionC = question.Options.ElementAtOrDefault(2) ?? string.Empty,
        OptionD = question.Options.ElementAtOrDefault(3) ?? string.Empty,
        CorrectAnswer = SpeedReading.Domain.Visualization.VisualizationQuestion.ResolveAnswerKey(question.Options, question.CorrectAnswer) ?? string.Empty,
        BloomLevel = 1,
        DifficultyLevel = 1,
        OrderIndex = question.DisplayOrder
    };

    private static JsonElement ReadProperty(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return default;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return default;
    }

    private static string[] ParseOptions(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
            return [];
        try
        {
            using var document = JsonDocument.Parse(optionsJson);
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString() ?? string.Empty)
                    .ToArray()
                : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static JsonElement BuildFocusFeedback(SessionState state) =>
        JsonSerializer.SerializeToElement(new
        {
            hits = state.FocusResponses.Count(item => item.IsCorrect && !item.IsMiss),
            misses = state.FocusResponses.Count(item => item.IsMiss),
            falseAlarms = state.FocusResponses.Count(item => !item.IsCorrect && !item.IsMiss)
        }, JsonOptions);

    private static bool IsAssessmentSessionConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.UniqueViolation
        && string.Equals(
            postgres.ConstraintName,
            "ux_exercise_sessions_assessment_exercise",
            StringComparison.Ordinal);

    private static bool IsExerciseSessionCompletionConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.UniqueViolation
        && postgres.ConstraintName is
            "ix_exercise_session_results_session_id"
            or "pk_reading_sessions"
            or "ix_reading_session_answers_session_id_question_id"
            or "ix_exercise_session_answers_session_id_question_id"
            or "ix_user_gamification_user_id"
            or "ix_user_achievements_user_id_achievement_id_is_deleted";

    private static bool IsActionConflict(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.UniqueViolation
        && postgres.ConstraintName is
            "ix_exercise_session_answers_session_id_question_id"
            or "ix_user_gamification_user_id"
            or "ix_user_achievements_user_id_achievement_id_is_deleted";

    private static List<SessionAnswer> ResolveAnswers(
        ExerciseSession session,
        SessionState state,
        IReadOnlyList<ExerciseQuestionAnswer>? submittedAnswers)
    {
        if (submittedAnswers is null)
            return state.Answers;

        var questionMap = state.Questions.ToDictionary(item => item.QuestionId);
        var ids = submittedAnswers.Select(item => item.QuestionId).ToList();
        if (ids.Count != ids.Distinct().Count())
            throw new BusinessRuleException("ExerciseSession.QuestionRepeated", "Bir soru yalnız bir kez cevaplanabilir.");

        var resolved = submittedAnswers.Select(answer =>
        {
            if (!questionMap.TryGetValue(answer.QuestionId, out var question))
                throw new BusinessRuleException("ExerciseSession.QuestionForeign", "Gönderilen soru bu alıştırmaya ait değil.");
            var normalizedAnswer = NormalizeCompletedAnswer(answer.Answer);
            return new SessionAnswer
            {
                QuestionId = question.QuestionId,
                Answer = normalizedAnswer,
                IsCorrect = string.Equals(normalizedAnswer, question.CorrectAnswer.Trim(), StringComparison.OrdinalIgnoreCase),
                TimeSpentSeconds = Math.Max(answer.TimeSpentSeconds, 0),
                BloomLevel = question.BloomLevel,
                OrderIndex = question.OrderIndex,
                QuestionType = question.QuestionType
            };
        }).ToList();

        var merged = state.Answers.ToList();
        foreach (var answer in resolved)
        {
            var existing = state.Answers.SingleOrDefault(item => item.QuestionId == answer.QuestionId);
            if (existing is not null)
            {
                if (!string.Equals(existing.Answer.Trim(), answer.Answer, StringComparison.OrdinalIgnoreCase))
                    throw new BusinessRuleException("ExerciseSession.AnswerLocked", "Kaydedilen bir cevap değiştirilemez.");
                continue;
            }

            session.RecordAnswer(
                answer.QuestionId,
                answer.Answer,
                answer.IsCorrect,
                answer.TimeSpentSeconds,
                answer.BloomLevel,
                answer.QuestionType);
            merged.Add(answer);
        }

        return merged;
    }

    private static string? NormalizeOptionAnswer(string? answer)
    {
        var normalized = answer?.Trim().ToUpperInvariant();
        return normalized is "A" or "B" or "C" or "D" ? normalized : null;
    }

    private static string NormalizeCompletedAnswer(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)
            || answer.Trim().Equals(TimeoutAnswer, StringComparison.OrdinalIgnoreCase))
            return TimeoutAnswer;

        return NormalizeOptionAnswer(answer)
            ?? throw new ArgumentException("Cevap A, B, C veya D olmalıdır.", nameof(answer));
    }

    /// <summary>H21: one accuracy for the result, the stored XP and the result screen.</summary>
    private static decimal ResultAccuracy(ExerciseSession session, SessionState state) =>
        IsTargetHunt(state) ? TargetHuntAccuracy(state)
            : IsWordPairs(state) ? WordPairsAccuracy(state)
            : IsErrorAnalysis(state) ? ErrorAnalysisAccuracy(state)
            : IsScanning(state) ? ScanningAccuracy(state)
            : SpeedReadingExerciseSessionRules.CalculateResultAccuracy(session.CorrectCount, session.IncorrectCount,
                IsAdaptiveFluency(state) ? state.AdaptiveTransferComprehension : null);

    private static bool IsSelfReportedVocabulary(SessionState state) =>
        IsVocabularyState(state) && state.VocabularyWords.Count > 0 && state.VocabularyMode != "quiz";

    private static bool IsFreeReadingPractice(SessionState state) =>
        IsEngineType(state.EngineType, "free_reading") && state.ReadingPurpose == "practice";

    private static SpeedReading.Application.ExerciseSessions.ExerciseSessionResult ToResult(
        SpeedReading.Domain.Sessions.ExerciseSessionResult result,
        ExerciseSession session,
        SessionState state,
        decimal? score = null,
        int? xp = null,
        string? feedback = null,
        IReadOnlyList<string>? unlockedBadges = null,
        bool leveledUp = false,
        int? newLevel = null) =>
        new(
            session.Id,
            result.StudentId,
            result.ExerciseId,
            session.CorrectCount,
            session.IncorrectCount,
            result.IsMeasured ? ResultAccuracy(session, state) : null,
            result.TimeSpentSeconds,
            result.IsMeasured ? score ?? result.Score : null,
            IsVocabularyState(state) || IsScanning(state) || IsFocusExercise(state) || IsVisualizationExercise(state.ExerciseTypeName) || IsEngineType(state.EngineType, "visualization") || result.WordsRead == 0 ? null : result.WordsRead,
            !IsVocabularyState(state) && !IsScanning(state) && !IsFocusExercise(state) && !IsVisualizationExercise(state.ExerciseTypeName) && !IsEngineType(state.EngineType, "visualization") && (result.IsMeasured || IsFreeReadingPractice(state)) && result.RawWpm > 0 ? result.RawWpm : null,
            result.IsMeasured && state.Questions.Count > 0 ? result.ComprehensionScore : null,
            !state.AssessmentTextReviewAllowed && !IsVocabularyState(state) && !IsScanning(state) && !IsFocusExercise(state) && !IsVisualizationExercise(state.ExerciseTypeName) && !IsEngineType(state.EngineType, "visualization") && result.IsMeasured && result.RawWpm > 0 ? result.WeightedKdp : null,
            // H19 (audit 30.10.2026): report the XP actually credited (stored with the result), never a recomputed amount.
            xp ?? (result.CountsForGamification == true ? result.GamificationXp ?? 0
                : result.CountsForGamification == false ? 0
                : result.IsMeasured && !state.ReadingIncomplete && !result.IsAssessmentMode
                    ? SpeedReadingExerciseSessionRules.CalculateXp(
                        score ?? result.Score,
                        ResultAccuracy(session, state),
                        result.TimeSpentSeconds)
                    : 0),
            unlockedBadges ?? [],
            leveledUp,
            newLevel,
            SerializePublicState(state, completedResult: true),
            feedback ?? (score.HasValue ? "Egzersiz tamamlandı." : "Bu oturum daha önce tamamlandı."),
            null,
            result.IsMeasured ? nameof(SpeedReadingMeasurementStatus.Measured) : nameof(SpeedReadingMeasurementStatus.NotMeasured));

    private static bool TryGetCachedAction(
        string processedActionsJson,
        Guid? actionId,
        out ExerciseActionValidationResponse? response)
    {
        response = null;
        if (actionId is not { } id || id == Guid.Empty || string.IsNullOrWhiteSpace(processedActionsJson))
            return false;
        try
        {
            var actions = JsonSerializer.Deserialize<Dictionary<Guid, ExerciseActionValidationResponse>>(
                processedActionsJson,
                JsonOptions);
            return actions is not null && actions.TryGetValue(id, out response);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string RecordCachedAction(
        string processedActionsJson,
        Guid actionId,
        ExerciseActionValidationResponse response)
    {
        Dictionary<Guid, ExerciseActionValidationResponse> actions;
        try
        {
            actions = JsonSerializer.Deserialize<Dictionary<Guid, ExerciseActionValidationResponse>>(
                processedActionsJson,
                JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            actions = [];
        }

        actions.Remove(actionId);
        actions[actionId] = response;
        // Review H4 (finding 22): retries come seconds after the original action; keeping the latest answers is
        // enough and stops the row from growing with every step of a long exercise.
        if (actions.Count > MaxCachedActions)
            actions = actions.Skip(actions.Count - MaxCachedActions).ToDictionary(item => item.Key, item => item.Value);
        return JsonSerializer.Serialize(actions, JsonOptions);
    }

    private const int MaxCachedActions = 50;

    private static SessionState DeserializeState(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new SessionState();
        var state = JsonSerializer.Deserialize<SessionState>(json, JsonOptions) ?? new SessionState();
        if (state.Tachistoscope is { } tachistoscope)
        {
            using var document = JsonDocument.Parse(json);
            var saved = ReadObject(document.RootElement, "tachistoscope");
            if (ReadProperty(saved, "minTargetLength").ValueKind == JsonValueKind.Undefined)
                tachistoscope.MinTargetLength = tachistoscope.InitialTargetLength;
            if (ReadProperty(saved, "maxTargetLength").ValueKind == JsonValueKind.Undefined)
                tachistoscope.MaxTargetLength = tachistoscope.ContentType is "number" or "letter" && tachistoscope.Source != "custom"
                    ? 12 : tachistoscope.Pool.Select(item => item.Length).DefaultIfEmpty(tachistoscope.TargetLength).Max();
        }
        return state;
    }

    private static AssessmentContentSnapshot DeserializeAssessmentSnapshot(string? json)
        => AssessmentContentSnapshotRules.DeserializeRequired(json);

    private static JsonElement ParseJsonOrEmpty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return JsonSerializer.SerializeToElement(new { }, JsonOptions);
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(new { }, JsonOptions);
        }
    }

    private static JsonElement ToPublicJson(SessionState state) => SerializePublicState(state, completedResult: false);

    private static JsonElement SerializePublicState(SessionState state, bool completedResult)
    {
        var json = JsonSerializer.SerializeToNode(state, JsonOptions)!.AsObject();
        if (IsVocabularyState(state)) json["vocabularyCurrentWordIndex"] = state.VocabularyMode == "learning" && state.VocabularyLearnThenQuiz
            ? state.VocabularyLearnedIds.Count : state.Answers.Count;
        if (state.Tachistoscope is { } tachistoscope)
        {
            json["tachistoscope"] = JsonSerializer.SerializeToNode(new
            {
                tachistoscope.Round, tachistoscope.Count, tachistoscope.ContentType, tachistoscope.Source,
                tachistoscope.DisplayDurationMs, tachistoscope.InitialDurationMs, tachistoscope.TargetLength,
                tachistoscope.AdaptiveEnabled,
                tachistoscope.AssessmentProtocol,
                correctCount = state.IsAssessmentMode ? (int?)null : tachistoscope.Trials.Count(trial => trial.IsCorrect),
                incorrectCount = state.IsAssessmentMode ? (int?)null : tachistoscope.Trials.Count(trial => !trial.IsCorrect),
                // Result screen (decision 26.11.2026): the shortest display and the longest stimulus answered correctly.
                shortestCorrectDurationMs = state.IsAssessmentMode ? null : tachistoscope.ShortestCorrectDurationMs,
                longestCorrectLength = state.IsAssessmentMode ? null : tachistoscope.LongestCorrectLength,
                trials = !state.IsAssessmentMode && tachistoscope.Round == tachistoscope.Count ? tachistoscope.Trials : []
            }, JsonOptions);
        }
        var result = JsonSerializer.SerializeToElement(json, JsonOptions);
        var sanitized = JsonSerializer.SerializeToNode(state.IsAssessmentMode
            ? SpeedReadingContentSecurity.SanitizeFocusAssessmentJson(result)
            : RemoveAssessmentKeys(result), JsonOptions)!.AsObject();
        if (completedResult && !state.IsAssessmentMode && (IsEngineType(state.EngineType, "reading_comprehension") || IsEngineType(state.EngineType, "exam_simulation")))
        {
            sanitized["questions"] = JsonSerializer.SerializeToNode(state.Questions, JsonOptions);
            sanitized["answers"] = JsonSerializer.SerializeToNode(state.Answers, JsonOptions);
        }
        // The player reads the visual expansion round count from "rounds". Send the session's own count so a
        // session that started before a catalog change still finishes with the rounds the server expects.
        if (IsVisualExpansionExercise(state)) sanitized["rounds"] = state.TotalSteps;
        if (IsVisualExpansionExercise(state) && state.VisualExpansionProtocolVersion is not (1 or 2))
        {
            sanitized.Remove("visualExpansionRoundResults");
            sanitized.Remove("visualExpansionMaxPresentedDistance");
            sanitized.Remove("visualExpansionAverageResponseTimeMs");
        }
        if (completedResult && IsVisualExpansionExercise(state) && state.VisualExpansionProtocolVersion is 1 or 2)
        {
            var targetRounds = state.VisualExpansionRoundResults
                .Where(round => !round.IsPractice && round.Distance >= state.VisualExpansionTargetDegrees).ToArray();
            var correctRounds = targetRounds.Where(round => round.IsCorrect).ToArray();
            sanitized["visualExpansionTargetSummary"] = JsonSerializer.SerializeToNode(new {
                targetDistance = state.VisualExpansionTargetDegrees,
                targetReached = targetRounds.Length > 0,
                targetRounds = targetRounds.Length,
                targetCorrectRounds = correctRounds.Length,
                targetAccuracy = targetRounds.Length == 0 ? (int?)null : (int)Math.Round(correctRounds.Length * 100d / targetRounds.Length),
                shortestCorrectDisplayDurationMs = correctRounds.Length == 0 ? (int?)null : correctRounds.Min(round => round.DisplayDurationMs)
            }, JsonOptions);
        }
        // H21: the result screen shows the server's final focus counts (including misses added at completion).
        if (completedResult && IsFocusExercise(state) && !state.IsAssessmentMode && state.FocusCompleted)
            sanitized["focusSummary"] = JsonSerializer.SerializeToNode(BuildFocusFeedback(state), JsonOptions);
        sanitized.Remove("visualExpansionPreviousStimuli");
        if (state.IsAssessmentMode) sanitized.Remove("visualExpansionRoundResults");
        if (completedResult && state.AssessmentProtocol is { } plan)
        {
            sanitized["assessmentBlockResults"] = JsonSerializer.SerializeToNode(
                Enumerable.Range(0, 3).Select(block => {
                    var correct = state.Tachistoscope is { } tach
                        ? tach.Trials.Skip(plan.PracticeRounds + block * plan.RoundsPerBlock).Take(plan.RoundsPerBlock).Count(trial => trial.IsCorrect)
                        : state.VisualExpansionRoundResults.Skip(plan.PracticeRounds + block * plan.RoundsPerBlock).Take(plan.RoundsPerBlock).Count(round => round.IsCorrect);
                    return new { block = block + 1, value = plan.BlockValues[block], rounds = plan.RoundsPerBlock,
                        correct, accuracy = Math.Round(correct * 100m / plan.RoundsPerBlock, 1) };
                }), JsonOptions);
        }
        sanitized.Remove("fixationPreviousStimuli");
        if (IsValidatedFixation(state) && state.FixationProtocolVersion is not (1 or 2))
            sanitized.Remove("fixationRoundResults");
        if (!state.IsAssessmentMode && state.Tachistoscope is { } completed && completed.Round == completed.Count)
            sanitized["tachistoscope"]!["trials"] = JsonSerializer.SerializeToNode(completed.Trials, JsonOptions);
        if (IsErrorAnalysis(state) && state.ErrorAnalysisCompleted)
            sanitized["errorAnalysisErrors"] = JsonSerializer.SerializeToNode(state.ErrorAnalysisErrors, JsonOptions);
        return JsonSerializer.SerializeToElement(sanitized, JsonOptions);
    }

    private static JsonElement RemoveAssessmentKeys(JsonElement element) =>
        SpeedReadingContentSecurity.SanitizeAssessmentJson(element);

    private static int? ReadPositiveInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.TryGetInt32(out var value)
                && value > 0)
                return value;
        }
        return null;
    }

    private static int? ReadNonNegativeInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.TryGetInt32(out var value) && value >= 0)
                return value;
        return null;
    }

    private static bool? ReadBoolean(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in element.EnumerateObject())
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return property.Value.GetBoolean();
        return null;
    }

    private static JsonElement ReadObject(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return default;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Object)
                return property.Value;
        }
        return default;
    }

    private static string? ReadString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }
        return null;
    }

    private static decimal? ReadDecimal(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.TryGetDecimal(out var value))
                return value;
        }
        return null;
    }

    private static Guid? ReadGuid(JsonElement element, string propertyName)
    {
        var value = ReadString(element, propertyName);
        return Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;
    }

    private static Guid[] ReadGuidArray(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return [];
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array)
            {
                return property.Value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String
                        && Guid.TryParse(item.GetString(), out _))
                    .Select(item => Guid.Parse(item.GetString()!))
                    .Where(item => item != Guid.Empty)
                    .ToArray();
            }
        }
        return [];
    }

    private static Guid? ReadGuid(
        IReadOnlyDictionary<string, JsonElement>? values,
        string propertyName)
    {
        if (values is null)
            return null;
        var pair = values.FirstOrDefault(item => item.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
        return pair.Value.ValueKind == JsonValueKind.String
            && Guid.TryParse(pair.Value.GetString(), out var id)
            && id != Guid.Empty
            ? id
            : null;
    }

    private static bool? ReadBoolean(
        IReadOnlyDictionary<string, JsonElement>? values,
        string propertyName)
    {
        if (values is null)
            return null;
        var pair = values.FirstOrDefault(item => item.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
        return pair.Value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? pair.Value.GetBoolean()
            : null;
    }

    private static string? ReadString(
        IReadOnlyDictionary<string, JsonElement>? values,
        string propertyName)
    {
        if (values is null)
            return null;
        var pair = values.FirstOrDefault(item => item.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
        return pair.Value.ValueKind == JsonValueKind.String ? pair.Value.GetString() : null;
    }

    private static int[] ReadIntArray(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return [];
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array)
                return property.Value.EnumerateArray()
                    .Where(item => item.TryGetInt32(out _))
                    .Select(item => item.GetInt32())
                    .ToArray();
        }
        return [];
    }

    private static string[] ReadStringArray(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return [];
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array)
                return property.Value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString() ?? string.Empty)
                    .ToArray();
        }
        return [];
    }

    private static string[] SplitWords(string content) =>
        content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int CountWords(string content) => SplitWords(content).Length;

    private static string? SerializeOptional(Dictionary<string, JsonElement>? values) =>
        values is null ? null : JsonSerializer.Serialize(values, JsonOptions);

    private static ExerciseActionValidationResponse Valid(
        string message,
        int? nextStep = null,
        string? nextWord = null,
        bool isCompleted = false,
        bool? isCorrect = null,
        decimal? currentWpm = null,
        JsonElement? feedbackData = null) =>
        new(true, message, null, nextStep, nextWord, isCompleted, isCorrect, null, null, currentWpm, feedbackData);

    private static ExerciseActionValidationResponse Invalid(string message) =>
        new(false, message, null, null, null, false, false, null, null, null, null);

    private sealed record VisualExpansionRoundState(int Round, int Distance, int DisplayDurationMs, int ResponseTimeMs, bool IsCorrect, bool IsPractice = false);
    private sealed record FixationRoundState(int Round, int HoldMs, int ResponseTimeMs, bool IsCorrect);

    private sealed partial class SessionState
    {
        public Guid ExerciseId { get; set; }
        public string ExerciseTypeName { get; set; } = string.Empty;
        public string EngineType { get; set; } = string.Empty;
        public bool IsAssessmentMode { get; set; }
        public Guid? ReadingTextId { get; set; }
        public string ReadingTextTitle { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public int WordCount { get; set; }
        public List<ErrorAnalysisWord> ErrorAnalysisWords { get; set; } = [];
        public List<ErrorAnalysisError> ErrorAnalysisErrors { get; set; } = [];
        public HashSet<int> ErrorAnalysisSelected { get; set; } = [];
        public List<int> ErrorAnalysisFound { get; set; } = [];
        public List<int> ErrorAnalysisFalseAlarms { get; set; } = [];
        public int ErrorAnalysisHints { get; set; }
        public bool ErrorAnalysisCompleted { get; set; }
        public long ErrorAnalysisElapsedMs { get; set; }
        public int DifficultyLevel { get; set; }
        public int TotalSteps { get; set; }
        public int CurrentWordIndex { get; set; }
        public TachistoscopeState? Tachistoscope { get; set; }
        public int? CurrentNumber { get; set; }
        public int GridSize { get; set; }
        public int[][]? Grid { get; set; }
        public int? TimeLimitSeconds { get; set; }
        public bool TimingStartsOnAction { get; set; }
        public DateTime? TimingStartedAt { get; set; }
        public int TimingPausedSecondsBeforeStart { get; set; }
        /// <summary>The last exercise step, pause, resume or completion the server saw for this session.</summary>
        public DateTime? LastActivityAt { get; set; }
        /// <summary>Idle time beyond the cap since the session clock started; not counted as study time.</summary>
        public long IdleExcessMilliseconds { get; set; }
        /// <summary>The part of it that fell into the open reading phase; not counted in the reading time or speed.</summary>
        public long ReadingIdleExcessMilliseconds { get; set; }
        /// <summary>The part of it that fell into a running focus exercise.</summary>
        public long FocusIdleExcessMilliseconds { get; set; }
        /// <summary>When the focus exercise was finished; its recorded time ends here.</summary>
        public DateTime? FocusEndTime { get; set; }
        public DateTime? ReadingStartTime { get; set; }
        public DateTime? ReadingEndTime { get; set; }
        public bool ReadingIncomplete { get; set; }
        public bool ScanningTimedOut { get; set; }
        public string TextStreamMode { get; set; } = string.Empty;
        public int TrackingDurationSeconds { get; set; }
        public int RsvpProtocolVersion { get; set; }
        public int SkimmingProtocolVersion { get; set; }
        public int SkimmingInspectionMs { get; set; }
        public int RsvpDisplayDurationMs { get; set; }
        public int RsvpGapMs { get; set; }
        public int RsvpFixationMs { get; set; }
        public decimal RsvpDisplayPaceWpm { get; set; }
        public int RsvpPresentedWords { get; set; }
        public decimal RsvpCompletionPercent { get; set; }
        public int GroupingChunkSize { get; set; }
        public int GroupingVersion { get; set; }
        public List<GroupingBoundary> GroupingChunks { get; set; } = [];
        public decimal FadeDisplayPaceWpm { get; set; }
        public int FadeLagMs { get; set; }
        public decimal FadeCompletionPercent { get; set; }
        public decimal GroupingDisplayPaceWpm { get; set; }
        public decimal GroupingCompletionPercent { get; set; }
        public string? ReadingPurpose { get; set; }
        public string? ComprehensionMode { get; set; }
        public int ComprehensionProtocolVersion { get; set; }
        public bool AssessmentTextReviewAllowed { get; set; }
        public AssessmentBlockProtocol? AssessmentProtocol { get; set; }
        public DateTime? ReadingPausedAt { get; set; }
        public int ReadingPausedSeconds { get; set; }
        public long? ReadingPausedMilliseconds { get; set; }
        public int ReadingMinimumMs { get; set; }
        public Guid? ExamQuestionId { get; set; }
        public DateTime? ExamQuestionStartedAt { get; set; }
        public int ExamPausedSecondsAtStart { get; set; }
        public int ExamQuestionTimeSeconds { get; set; } = 60;
        public int ExamProtocolVersion { get; set; }
        public int ExamReadingTimeMs { get; set; }
        public int ReadingMaximumMs { get; set; }
        public decimal? FinalWpm { get; set; }
        public decimal? ComprehensionScore { get; set; }
        public decimal? WeightedKdp { get; set; }
        public bool AdaptiveEnabled { get; set; }
        public int AdaptiveStage { get; set; }
        public DateTime? AdaptiveStageStartedAt { get; set; }
        public int AdaptivePausedSecondsAtStart { get; set; }
        public bool AdaptiveAwaitingQuestions { get; set; }
        public bool AdaptiveCompleted { get; set; }
        public decimal AdaptiveIncreaseThreshold { get; set; }
        public decimal AdaptiveMaintainThreshold { get; set; }
        public decimal AdaptiveSupportThreshold { get; set; }
        public decimal AdaptiveIncreasePercent { get; set; }
        public decimal AdaptiveDecreasePercent { get; set; }
        public decimal AdaptiveSupportDecreasePercent { get; set; }
        public decimal AdaptiveMinimumComprehension { get; set; }
        public decimal? AdaptiveTargetWpm { get; set; }
        public decimal? AdaptiveBaselineComprehension { get; set; }
        public decimal? AdaptiveTransferComprehension { get; set; }
        public decimal? AdaptiveTransferGainPercent { get; set; }
        public Guid? AdaptiveTransferTextId { get; set; }
        public string AdaptiveTransferTitle { get; set; } = string.Empty;
        public string AdaptiveTransferContent { get; set; } = string.Empty;
        public int AdaptiveTransferWordCount { get; set; }
        public string[] AdaptivePurposes { get; set; } = [];
        public List<SessionQuestion> AdaptivePrimaryQuestions { get; set; } = [];
        public List<SessionQuestion> AdaptiveTransferQuestions { get; set; } = [];
        public List<SessionAnswer> AdaptiveBaselineAnswers { get; set; } = [];
        public List<AdaptiveStageResult> AdaptiveStageResults { get; set; } = [];
        public string[] Words { get; set; } = [];
        public string FocusMode { get; set; } = "position";
        public int FocusNLevel { get; set; } = 1;
        public int FocusSpeedMs { get; set; } = 1500;
        public DateTime? FocusStartTime { get; set; }
        public DateTime? FocusPausedAt { get; set; }
        public long FocusPausedMilliseconds { get; set; }
        public long FocusPausedMillisecondsAtPresentation { get; set; }
        public int[] PositionSequence { get; set; } = [];
        public string[] WordSequence { get; set; } = [];
        public int FocusPresentedIndex { get; set; } = -1;
        public DateTime? FocusPresentedAt { get; set; }
        public int FocusPausedSecondsAtPresentation { get; set; }
        public int[] PositionTargetIndices { get; set; } = [];
        public int[] WordTargetIndices { get; set; } = [];
        public int? FocusLastPositionIndex { get; set; }
        public int? FocusLastWordIndex { get; set; }
        public List<FocusResponse> FocusResponses { get; set; } = [];
        public bool FocusCompleted { get; set; }
        public string VisualExpansionStimulusType { get; set; } = "letter";
        public int VisualExpansionProtocolVersion { get; set; }
        public int VisualExpansionConsecutiveCorrect { get; set; }
        public string[] VisualExpansionPreviousStimuli { get; set; } = [];
        public List<VisualExpansionRoundState> VisualExpansionRoundResults { get; set; } = [];
        public int VisualExpansionMaxPresentedDistance { get; set; }
        public int VisualExpansionAverageResponseTimeMs { get; set; }
        public long VisualExpansionPausedMilliseconds { get; set; }
        public DateTime? VisualExpansionPausedAt { get; set; }
        public string VisualExpansionPattern { get; set; } = "horizontal";
        public int VisualExpansionDisplayDurationMs { get; set; } = 250;
        public int VisualExpansionStartDegrees { get; set; } = 4;
        public int VisualExpansionTargetDegrees { get; set; } = 30;
        public int VisualExpansionCurrentDegrees { get; set; } = 4;
        public int VisualExpansionRound { get; set; }
        public string[] VisualExpansionExpectedStimuli { get; set; } = [];
        public DateTime? VisualExpansionPresentedAt { get; set; }
        public int VisualExpansionPausedSecondsAtPresentation { get; set; }
        public int FixationPeripheralCount { get; set; }
        public int FixationProtocolVersion { get; set; }
        public int FixationHoldMs { get; set; } = 2_000;
        public int FixationRound { get; set; }
        public string[] FixationExpectedStimuli { get; set; } = [];
        public DateTime? FixationPresentedAt { get; set; }
        public DateTime? FixationPausedAt { get; set; }
        public long FixationPausedMilliseconds { get; set; }
        public List<FixationRoundState> FixationRoundResults { get; set; } = [];
        public string[] FixationPreviousStimuli { get; set; } = [];
        public List<SessionQuestion> Questions { get; set; } = [];
        public List<SessionAnswer> Answers { get; set; } = [];
        public List<ScanningRound> ScanningRounds { get; set; } = [];
        public int CurrentRound { get; set; }
        public bool ScanningCaseSensitive { get; set; }
        public bool ScanningFindAny { get; set; }
        public long? ScanningElapsedMs { get; set; }
        public List<VisualizationSceneState> VisualizationScenes { get; set; } = [];
        public string VocabularyMode { get; set; } = "learning";
        public bool VocabularyLearnThenQuiz { get; set; }
        public List<Guid> VocabularyLearnedIds { get; set; } = [];
        public string VocabularyQuizType { get; set; } = "mixed";
        public List<VocabularyWordState> VocabularyWords { get; set; } = [];
        public Dictionary<string, JsonElement>? CustomData { get; set; }
    }

    private sealed class AdaptiveStageResult
    {
        public int Stage { get; set; }
        public decimal Wpm { get; set; }
        public int ReadingSeconds { get; set; }
    }

    private sealed class VisualizationSceneState
    {
        public string SceneId { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public int Duration { get; set; }
        public int DisplayOrder { get; set; }
        public List<string> Steps { get; set; } = [];
        public int StepDurationMs { get; set; } = 3000;
        public List<VisualizationQuestionState> Questions { get; set; } = [];
    }

    private sealed class VisualizationQuestionState
    {
        public Guid QuestionId { get; set; }
        public string QuestionText { get; set; } = string.Empty;
        public List<string> Options { get; set; } = [];
        public string CorrectAnswer { get; set; } = string.Empty;
        public string QuestionType { get; set; } = "detail";
        public int DisplayOrder { get; set; }
        public string? HintText { get; set; }
    }

    private sealed class VocabularyWordState
    {
        public int Box { get; set; } = 1;
        public Guid Id { get; set; }
        public string Word { get; set; } = string.Empty;
        public string Definition { get; set; } = string.Empty;
        public string? ExampleSentence { get; set; }
        public string? Synonyms { get; set; }
        public string? Antonyms { get; set; }
        public string Category { get; set; } = string.Empty;
        public int DifficultyLevel { get; set; }
        public string QuestionType { get; set; } = "word";
    }

    private sealed class SessionQuestion
    {
        public Guid QuestionId { get; set; }
        public string QuestionText { get; set; } = string.Empty;
        public string OptionA { get; set; } = string.Empty;
        public string OptionB { get; set; } = string.Empty;
        public string OptionC { get; set; } = string.Empty;
        public string OptionD { get; set; } = string.Empty;
        public string CorrectAnswer { get; set; } = string.Empty;
        public string? Explanation { get; set; }
        public int BloomLevel { get; set; }
        public int DifficultyLevel { get; set; }
        public int OrderIndex { get; set; }
        public int QuestionType { get; set; }
    }

    private sealed class SessionAnswer
    {
        public Guid QuestionId { get; set; }
        public string Answer { get; set; } = string.Empty;
        public bool IsCorrect { get; set; }
        public int TimeSpentSeconds { get; set; }
        public int BloomLevel { get; set; }
        public int OrderIndex { get; set; }
        public int QuestionType { get; set; }
    }

    private sealed class FocusResponse
    {
        public string Channel { get; set; } = string.Empty;
        public int Index { get; set; }
        public bool IsCorrect { get; set; }
        public bool IsMiss { get; set; }
    }
}
