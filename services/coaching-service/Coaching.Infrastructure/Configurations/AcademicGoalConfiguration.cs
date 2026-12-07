using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Coaching.Domain.Entities;

namespace Coaching.Infrastructure.Configurations;

/// <summary>
/// AcademicGoal entity configuration
/// </summary>
public class AcademicGoalConfiguration : IEntityTypeConfiguration<AcademicGoal>
{
    public void Configure(EntityTypeBuilder<AcademicGoal> builder)
    {
        builder.ToTable("academic_goals", table =>
        {
            table.HasCheckConstraint("ck_goal_single_catalog_target", "target_university_program_id IS NULL OR target_school_id IS NULL");
            // KM1: the net limit of every practice scope is its question count, generated from PracticeExamRules.Profiles.
            table.HasCheckConstraint("ck_goal_net_target", "(target_net IS NULL AND target_practice_exam_code IS NULL) OR (target_net IS NOT NULL AND target_practice_exam_code IS NOT NULL AND target_net >= 0 AND target_net <= CASE target_practice_exam_code "
                + string.Join(" ", PracticeExamRules.Profiles.Select(p => $"WHEN '{p.Code}' THEN {p.Sections.Sum(s => s.QuestionCount)}")) + " ELSE -1 END)");
            // Paket C (#3): the student's own target scores, at most two (YKS: TYT and the field's).
            table.HasCheckConstraint("ck_goal_score_targets", "jsonb_typeof(score_targets) = 'array' AND jsonb_array_length(score_targets) <= 2");
            table.HasCheckConstraint("ck_goal_score_scale", "target_max_score IS NULL OR (target_max_score > 0 AND target_max_score <= 999.99 AND target_score IS NOT NULL AND target_score > 0 AND target_score <= target_max_score AND target_exam_type IS NOT NULL)");
        });

        builder.Property<string>("NetTargetsJson").HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.Ignore(x => x.NetTargets);
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(x => x.StudentId)
            .HasColumnName("student_id")
            .IsRequired();

        builder.Property(x => x.SetByTeacherId)
            .HasColumnName("set_by_teacher_id");

        builder.Property(x => x.InstitutionId)
            .HasColumnName("institution_id");

        builder.Property(x => x.Title)
            .HasColumnName("title")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(x => x.Description)
            .HasColumnName("description")
            .HasColumnType("text");

        builder.Property(x => x.Category)
            .HasColumnName("category")
            .HasConversion<string>()
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.TargetExamType)
            .HasColumnName("target_exam_type")
            .HasConversion<string>()
            .HasMaxLength(50);

        builder.Property(x => x.TargetSubject)
            .HasColumnName("target_subject")
            .HasMaxLength(100);

        builder.Property(x => x.TargetUniversityProgramId).HasColumnName("target_university_program_id");
        builder.Property(x => x.TargetSchoolId).HasColumnName("target_school_id");
        // ADR-003 B3.2b: the school and programme catalog is the curriculum service's; the goal keeps the target's id without a
        // database link (the curriculum never deletes a target, it switches it off).
        builder.HasIndex(x => x.TargetUniversityProgramId);
        builder.HasIndex(x => x.TargetSchoolId);

        builder.Property(x => x.TargetScore)
            .HasColumnName("target_score")
            .HasPrecision(5, 2);
        builder.Property(x => x.TargetMaxScore).HasColumnName("target_max_score").HasPrecision(5, 2);
        // Paket C (#3): the student's own target scores ([{ScoreType, Score, MaxScore}]).
        builder.Property<string>("ScoreTargetsJson").HasColumnName("score_targets").HasColumnType("jsonb").HasDefaultValue("[]").IsRequired();
        builder.Ignore(x => x.ScoreTargets);
        builder.Property(x => x.TargetPracticeExamCode).HasColumnName("target_practice_exam_code").HasMaxLength(20);
        builder.Property(x => x.TargetNet).HasColumnName("target_net").HasPrecision(5, 2);

        builder.Property(x => x.TargetDate)
            .HasColumnName("target_date");

        builder.Property(x => x.CurrentProgress)
            .HasColumnName("current_progress")
            .IsRequired();

        builder.Property(x => x.IsCompleted)
            .HasColumnName("is_completed")
            .IsRequired();

        builder.Property(x => x.CompletedAt)
            .HasColumnName("completed_at");

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at");

        builder.Property(x => x.Version)
            .IsConcurrencyToken()
            .IsRequired();

        // Indexes
        builder.HasIndex(x => x.StudentId)
            .HasDatabaseName("ix_academic_goals_student_id");

        builder.HasIndex(x => new { x.InstitutionId, x.StudentId })
            .HasDatabaseName("ix_academic_goals_institution_student");

        builder.HasIndex(x => x.IsCompleted)
            .HasDatabaseName("ix_academic_goals_is_completed");

        builder.HasIndex(x => x.TargetDate)
            .HasDatabaseName("ix_academic_goals_target_date");
    }
}
