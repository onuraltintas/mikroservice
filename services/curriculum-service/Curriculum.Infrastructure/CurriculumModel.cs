// Generated once from tools/curriculum/curriculum_model_gen.py (ADR-003). Edit this file and add EF migrations from now on.
using Curriculum.Domain;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>The curriculum tables (schema "curriculum"). Same shapes and ids as Koçluk's catalog (ADR-003).</summary>
internal static class CurriculumModel
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CurriculumExam>(entity =>
        {
            entity.ToTable("exams", table =>
            {
                table.HasCheckConstraint("ck_exam_order", "\"DisplayOrder\" >= 0");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
            entity.HasData(
                new { Id = new Guid("f0ca1000-0000-4000-8000-000000000001"), Code = "LGS", Name = "Liselere Geçiş Sistemi", DisplayOrder = 0, IsActive = true },
                new { Id = new Guid("f0ca1000-0000-4000-8000-000000000002"), Code = "TYT", Name = "Temel Yeterlilik Testi", DisplayOrder = 1, IsActive = true },
                new { Id = new Guid("f0ca1000-0000-4000-8000-000000000003"), Code = "AYT", Name = "Alan Yeterlilik Testleri", DisplayOrder = 2, IsActive = true },
                new { Id = new Guid("f0ca1000-0000-4000-8000-000000000004"), Code = "YDT", Name = "Yabancı Dil Testi", DisplayOrder = 3, IsActive = true },
                new { Id = new Guid("f0ca1000-0000-4000-8000-000000000005"), Code = "TDP", Name = "Temel Destek Paketleri", DisplayOrder = 4, IsActive = true });
        });

        modelBuilder.Entity<CurriculumVersion>(entity =>
        {
            entity.ToTable("versions", table =>
            {
                table.HasCheckConstraint("ck_version_years", "\"ValidFromYear\" BETWEEN 2000 AND 2200 AND \"ValidToYear\" BETWEEN \"ValidFromYear\" AND 2200");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.VersionLabel).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Source).HasMaxLength(300).IsRequired();
            entity.Property(x => x.SourceUrl).HasMaxLength(1000);
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<CurriculumLesson>(entity =>
        {
            entity.ToTable("lessons", table =>
            {
                table.HasCheckConstraint("ck_lesson_grade", "\"GradeNumber\" IS NULL OR \"GradeNumber\" BETWEEN 1 AND 12");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ExamCode).HasMaxLength(10);
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasIndex(x => new { x.IsActive, x.GradeNumber, x.ExamCode });
            entity.HasOne<CurriculumVersion>().WithMany().HasForeignKey(x => x.CurriculumVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CurriculumUnit>(entity =>
        {
            entity.ToTable("units", table =>
            {
                table.HasCheckConstraint("ck_unit_order", "\"DisplayOrder\" IS NULL OR \"DisplayOrder\" >= 0");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasOne<CurriculumLesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CurriculumTopic>(entity =>
        {
            entity.ToTable("topics", table =>
            {
                table.HasCheckConstraint("ck_topic_order", "\"DisplayOrder\" IS NULL OR \"DisplayOrder\" >= 0");
                table.HasCheckConstraint("ck_topic_parent", "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                table.HasCheckConstraint("ck_topic_minutes", "\"EstimatedMinutes\" IS NULL OR \"EstimatedMinutes\" BETWEEN 1 AND 4320");
                table.HasCheckConstraint("ck_topic_yield", "\"YieldWeight\" BETWEEN 1 AND 5");
            });
            entity.Property(x => x.YieldWeight).HasDefaultValue(CurriculumTopic.DefaultYieldWeight);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasIndex(x => new { x.LessonId, x.IsActive, x.DisplayOrder });
            entity.HasOne<CurriculumLesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CurriculumUnit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CurriculumTopic>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OfficialEdition>(entity =>
        {
            entity.ToTable("official_editions", table =>
            {
                table.HasCheckConstraint("ck_edition_scope", "(\"GradeNumber\" IS NULL OR \"GradeNumber\" BETWEEN 1 AND 12) AND \"AcademicYearStart\" BETWEEN 2000 AND 2200 AND \"AcademicYearEnd\" BETWEEN \"AcademicYearStart\" AND 2200");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ExamCode).HasMaxLength(10).IsRequired();
            entity.Property(x => x.SubjectName).HasMaxLength(300).IsRequired();
            entity.Property(x => x.SourceUrl).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.DocumentSha256).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ScopeEvidenceUrl).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.PackageSha256).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<OfficialTopic>(entity =>
        {
            entity.ToTable("official_topics", table =>
            {
                table.HasCheckConstraint("ck_official_topic_budget", "\"OutcomeCount\" BETWEEN 1 AND 500 AND (\"LessonPeriods\" IS NULL OR \"LessonPeriods\" BETWEEN 1 AND 500)");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.HasIndex(x => new { x.EditionId, x.Code }).IsUnique();
            entity.HasOne<OfficialEdition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CurriculumOutcome>(entity =>
        {
            entity.ToTable("outcomes", table =>
            {
                table.HasCheckConstraint("ck_outcome_parent", "\"ParentOutcomeId\" IS NULL OR \"ParentOutcomeId\" <> \"Id\"");
                table.HasCheckConstraint("ck_outcome_source", "(\"SourcePage\" IS NULL OR \"SourcePage\" > 0) AND \"DisplayOrder\" > 0 AND \"SourceKind\" IN ('Official','ExamSkill') AND (\"SourceKind\" <> 'Official' OR \"SourcePage\" IS NOT NULL) AND (\"SourceKind\" <> 'ExamSkill' OR \"SourceUrl\" IS NOT NULL)");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.Notes).HasMaxLength(8000).IsRequired();
            entity.Property(x => x.SourceKind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.SourceUrl).HasMaxLength(1000);
            entity.HasIndex(x => new { x.EditionId, x.Code }).IsUnique();
            entity.HasOne<OfficialEdition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OfficialTopic>().WithMany().HasForeignKey(x => x.OfficialTopicId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CurriculumOutcome>().WithMany().HasForeignKey(x => x.ParentOutcomeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OutcomeSource>(entity =>
        {
            entity.ToTable("outcome_sources");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasOne<CurriculumOutcome>().WithMany().HasForeignKey(x => x.OutcomeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TopicOutcome>(entity =>
        {
            entity.ToTable("topic_outcomes", table =>
            {
                table.HasCheckConstraint("ck_topic_outcome_review_state", "NOT (\"IsApproved\" AND \"IsRejected\")");
            });
            entity.HasKey(x => new { x.TopicId, x.OutcomeId });
            entity.Property(x => x.Evidence).HasMaxLength(2000).IsRequired();
            entity.HasOne<CurriculumTopic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CurriculumOutcome>().WithMany().HasForeignKey(x => x.OutcomeId).OnDelete(DeleteBehavior.Restrict);
        });

        // Study data that describes the curriculum (decision 07.12.2026), moved from Koçluk with the same ids.
        modelBuilder.Entity<CurriculumExamSession>(entity =>
        {
            entity.ToTable("exam_sessions", table =>
            {
                table.HasCheckConstraint("ck_exam_session_application",
                    "(\"ApplicationStart\" IS NULL) = (\"ApplicationEnd\" IS NULL) AND (\"ApplicationEnd\" IS NULL OR (\"ApplicationStart\" <= \"ApplicationEnd\" AND \"ApplicationEnd\" < \"Date\"))");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Label).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => new { x.ExamId, x.Date }).IsUnique();
            entity.HasIndex(x => new { x.ExamId, x.Label }).IsUnique();
            entity.HasOne<CurriculumExam>().WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OutcomeDurationEstimate>(entity =>
        {
            entity.ToTable("outcome_duration_estimates", table =>
            {
                table.HasCheckConstraint("ck_outcome_minutes",
                    "\"LearningMinutes\" >= 0 AND \"PracticeMinutes\" >= 0 AND \"CheckMinutes\" >= 0 AND (\"LearningMinutes\"::bigint + \"PracticeMinutes\" + \"CheckMinutes\") BETWEEN 1 AND 4320 AND \"Number\" > 0");
                table.HasCheckConstraint("ck_outcome_review",
                    "\"Method\" IN ('OfficialBudgetDraft','ReviewedStudy') AND \"Confidence\" IN ('Low','Medium','High') AND (\"Method\" <> 'ReviewedStudy' OR (\"ReviewedBy\" IS NOT NULL AND \"ReviewedAt\" IS NOT NULL)) AND (NOT \"IsPublished\" OR \"Method\" = 'ReviewedStudy')");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasAlternateKey(x => new { x.Id, x.OutcomeId });
            entity.HasIndex(x => new { x.OutcomeId, x.Number }).IsUnique();
            entity.Ignore(x => x.TotalMinutes);
            entity.Property(x => x.Method).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Confidence).HasMaxLength(20).IsRequired();
            entity.Property(x => x.Evidence).HasMaxLength(2000).IsRequired();
            entity.HasOne<CurriculumOutcome>().WithMany().HasForeignKey(x => x.OutcomeId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TopicOutcomeShare>(entity =>
        {
            entity.ToTable("topic_outcome_shares", table =>
            {
                table.HasCheckConstraint("ck_topic_outcome_share_minutes",
                    "\"LearningMinutes\" >= 0 AND \"PracticeMinutes\" >= 0 AND \"CheckMinutes\" >= 0 AND (\"LearningMinutes\"::bigint + \"PracticeMinutes\" + \"CheckMinutes\") BETWEEN 1 AND 4320");
            });
            entity.HasKey(x => new { x.TopicId, x.OutcomeId, x.EstimateId });
            entity.Ignore(x => x.TotalMinutes);
            entity.Property(x => x.ScopeDescription).HasMaxLength(2000).IsRequired();
            entity.HasOne<TopicOutcome>().WithMany().HasForeignKey(x => new { x.TopicId, x.OutcomeId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<OutcomeDurationEstimate>().WithMany().HasForeignKey(x => new { x.EstimateId, x.OutcomeId })
                .HasPrincipalKey(x => new { x.Id, x.OutcomeId }).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<YksScope>(entity =>
        {
            entity.ToTable("yks_scopes", table =>
            {
                table.HasCheckConstraint("ck_yks_scope", "\"ExamCode\" IN ('TYT','AYT','YDT') AND \"ScoreType\" IN ('TYT','SAY','EA','SOZ','DIL') AND (\"ExamCode\" <> 'AYT' OR \"ScoreType\" IN ('SAY','EA','SOZ')) AND ((\"ExamCode\" = 'YDT' AND \"ScoreType\" = 'DIL' AND \"ForeignLanguage\" IS NOT NULL AND \"ForeignLanguage\" = 'English') OR (\"ExamCode\" <> 'YDT' AND \"ForeignLanguage\" IS NULL))");
            });
            entity.HasKey(x => new { x.TopicId, x.ScoreType, x.TestCode });
            entity.Property(x => x.ScoreType).HasMaxLength(10).IsRequired();
            entity.Property(x => x.TestCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.ExamCode).HasMaxLength(10).IsRequired();
            entity.Property(x => x.ForeignLanguage).HasMaxLength(30);
            entity.Property(x => x.Evidence).HasMaxLength(2000).IsRequired();
            entity.HasIndex(x => new { x.ScoreType, x.ExamCode, x.ForeignLanguage });
            entity.HasOne<CurriculumTopic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EditionLessonBinding>(entity =>
        {
            entity.ToTable("edition_lesson_bindings");
            entity.HasKey(x => new { x.EditionId, x.LessonId });
            entity.HasOne<OfficialEdition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<CurriculumLesson>().WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Restrict);
        });

        // Targets and placement (ADR-003 B2, 07.12.2026): moved from Koçluk with the same ids.
        modelBuilder.Entity<TargetUniversityProgram>(entity =>
        {
            entity.ToTable("target_programs", table =>
            {
                table.HasCheckConstraint("ck_target_program_values", "(\"Quota\" IS NULL OR \"Quota\" >= 0) AND (\"Placed\" IS NULL OR \"Placed\" >= 0) AND (\"Rank\" IS NULL OR \"Rank\" > 0) AND (\"Percentile\" IS NULL OR \"Percentile\" BETWEEN 0 AND 100) AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" >= 0) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" >= 0) AND (\"MinimumScore\" IS NULL OR \"MaximumScore\" IS NULL OR \"MinimumScore\" <= \"MaximumScore\")");
                table.HasCheckConstraint("ck_target_program_year", "(\"CatalogYear\" IS NULL OR \"CatalogYear\" BETWEEN 2026 AND 2100) AND (\"ScoreYear\" IS NULL OR \"ScoreYear\" BETWEEN 1900 AND 2100)");
                table.HasCheckConstraint("ck_target_program_degree", "\"ProgramType\" IS NULL OR \"ProgramType\" IN ('Associate','Bachelor')");
                table.HasCheckConstraint("ck_target_program_score_type", "\"ScoreType\" IS NULL OR \"ScoreType\" IN ('TYT','SAY','EA','SOZ','YDT')");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.City).HasMaxLength(300);
            entity.Property(x => x.District).HasMaxLength(300);
            entity.Property(x => x.ScoreType).HasMaxLength(30);
            entity.Property(x => x.InstitutionType).HasMaxLength(300);
            entity.Property(x => x.Language).HasMaxLength(300);
            entity.Property(x => x.Field).HasMaxLength(300);
            entity.Property(x => x.MinimumScore).HasPrecision(12, 5);
            entity.Property(x => x.MaximumScore).HasPrecision(12, 5);
            entity.Property(x => x.Percentile).HasPrecision(7, 4);
            entity.Property(x => x.Scholarship).HasMaxLength(300);
            entity.Property(x => x.EducationType).HasMaxLength(300);
            entity.Property(x => x.PlacementStage).HasMaxLength(40);
            entity.Property(x => x.SourceUrl).HasMaxLength(2000);
            entity.Property(x => x.UniversityName).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ProgramCode).HasMaxLength(50);
            entity.Property(x => x.FacultyName).HasMaxLength(300);
            entity.Property(x => x.ProgramType).HasMaxLength(20);
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasIndex(x => x.ProgramCode).IsUnique().HasFilter("\"ProgramCode\" IS NOT NULL AND \"IsActive\" = TRUE");
            entity.HasIndex(x => new { x.IsActive, x.ScoreType });
            entity.HasIndex(x => new { x.IsActive, x.City });
        });

        modelBuilder.Entity<TargetSchool>(entity =>
        {
            entity.ToTable("target_schools", table =>
            {
                table.HasCheckConstraint("ck_target_school_values", "(\"Quota\" IS NULL OR \"Quota\" >= 0) AND (\"Placed\" IS NULL OR \"Placed\" >= 0) AND (\"Rank\" IS NULL OR \"Rank\" > 0) AND (\"Percentile\" IS NULL OR \"Percentile\" BETWEEN 0 AND 100) AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" >= 0) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" >= 0) AND (\"MinimumScore\" IS NULL OR \"MaximumScore\" IS NULL OR \"MinimumScore\" <= \"MaximumScore\")");
                table.HasCheckConstraint("ck_target_school_year", "(\"CatalogYear\" IS NULL OR \"CatalogYear\" BETWEEN 2026 AND 2100) AND (\"ScoreYear\" IS NULL OR \"ScoreYear\" BETWEEN 1900 AND 2100)");
                table.HasCheckConstraint("ck_target_school", "\"City\" IS NOT NULL AND \"District\" IS NOT NULL AND \"ScoreType\" = 'LGS' AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" <= 500) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" <= 500)");
                table.HasCheckConstraint("ck_target_school_location_pair", "(\"ProvinceId\" IS NULL AND \"DistrictId\" IS NULL) OR (\"ProvinceId\" IS NOT NULL AND \"DistrictId\" IS NOT NULL)");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Source).HasMaxLength(100).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(300).IsRequired();
            entity.Property(x => x.City).HasMaxLength(300);
            entity.Property(x => x.District).HasMaxLength(300);
            entity.Property(x => x.ScoreType).HasMaxLength(30);
            entity.Property(x => x.InstitutionType).HasMaxLength(300);
            entity.Property(x => x.Language).HasMaxLength(300);
            entity.Property(x => x.Field).HasMaxLength(300);
            entity.Property(x => x.MinimumScore).HasPrecision(12, 5);
            entity.Property(x => x.MaximumScore).HasPrecision(12, 5);
            entity.Property(x => x.Percentile).HasPrecision(7, 4);
            entity.Property(x => x.Scholarship).HasMaxLength(300);
            entity.Property(x => x.EducationType).HasMaxLength(300);
            entity.Property(x => x.PlacementStage).HasMaxLength(40);
            entity.Property(x => x.SourceUrl).HasMaxLength(2000);
            entity.Property(x => x.ProvinceId).HasMaxLength(20);
            entity.Property(x => x.DistrictId).HasMaxLength(20);
            entity.HasIndex(x => new { x.Source, x.SourceId }).IsUnique();
            entity.HasIndex(x => new { x.IsActive, x.City, x.District });
        });

        modelBuilder.Entity<ScoreModel>(entity =>
        {
            entity.ToTable("score_models", table =>
            {
                table.HasCheckConstraint("ck_score_model_type", "\"ScoreType\" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')");
                table.HasCheckConstraint("ck_score_model_year", "\"Year\" BETWEEN 2018 AND 2100");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.ScoreType).HasMaxLength(10).IsRequired();
            entity.Property(x => x.BaseScore).HasPrecision(8, 3);
            entity.Property(x => x.DiplomaWeight).HasPrecision(6, 4);
            entity.Property(x => x.CoefficientsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.RanksJson).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.UncertaintyShare).HasPrecision(6, 4);
            entity.Property(x => x.UncertaintyCap).HasPrecision(8, 3);
            entity.HasIndex(x => new { x.ScoreType, x.Year }).IsUnique();
        });

        modelBuilder.Entity<ScoreModelVersion>(entity =>
        {
            entity.ToTable("score_model_versions", table =>
            {
                table.HasCheckConstraint("ck_score_model_version_type", "\"ScoreType\" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')");
                table.HasCheckConstraint("ck_score_model_version_action", "\"Action\" IN ('Upload', 'Restore', 'Delete')");
                table.HasCheckConstraint("ck_score_model_version_year", "\"Year\" BETWEEN 2018 AND 2100");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.ScoreType).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(10).IsRequired();
            entity.Property(x => x.BaseScore).HasPrecision(8, 3);
            entity.Property(x => x.DiplomaWeight).HasPrecision(6, 4);
            entity.Property(x => x.CoefficientsJson).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.RanksJson).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.UncertaintyShare).HasPrecision(6, 4);
            entity.Property(x => x.UncertaintyCap).HasPrecision(8, 3);
            entity.Property(x => x.FileSha256).HasMaxLength(64);
            entity.Property(x => x.Reason).HasMaxLength(500);
            entity.HasIndex(x => new { x.Year, x.ScoreType, x.CreatedAt });
            entity.HasIndex(x => x.UploadId);
        });

        modelBuilder.Entity<TargetAuditEntry>(entity =>
        {
            entity.ToTable("target_audit", table =>
            {
                table.HasCheckConstraint("ck_target_audit_kind", "\"Kind\" IN ('Program', 'School', 'ScoreModel')");
            });
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Action).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            entity.Property(x => x.EntityId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            entity.Property(x => x.Before).HasMaxLength(64);
            entity.Property(x => x.After).HasMaxLength(64);
            entity.HasIndex(x => new { x.Kind, x.EntityId, x.At });
            entity.HasIndex(x => x.At);
        });

        modelBuilder.Entity<CurriculumChangeSet>(entity =>
        {
            entity.ToTable("change_sets");
            entity.HasKey(x => x.Sequence);
            entity.Property(x => x.Summary).HasMaxLength(500).IsRequired();
            entity.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
        });
    }
}
