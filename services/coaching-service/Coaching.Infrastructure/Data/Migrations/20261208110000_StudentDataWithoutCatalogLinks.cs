using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003 B3.5 (08.12.2026): the curriculum belongs to the curriculum service, so the student's data keeps the ids of lessons,
    /// topics, programmes, exam sessions and duration estimates without foreign keys to Koçluk's old copy (dropped in B4). The
    /// indexes stay. Up drops every foreign key from these tables to the copy, whatever its name, and the triggers that tied exam
    /// results to it; Down puts them back and fails if a row points at something the old copy does not have.
    /// </summary>
    public partial class StudentDataWithoutCatalogLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE link record;
                BEGIN
                    FOR link IN
                        SELECT c.conname, c.conrelid::regclass AS dependent
                        FROM pg_constraint c
                        WHERE c.contype = 'f'
                          AND c.conrelid IN ('coaching.student_course_preferences'::regclass, 'coaching.student_learning_contexts'::regclass,
                                             'coaching.student_topic_states'::regclass, 'coaching.study_plan_tasks'::regclass,
                                             'coaching.study_plan_task_outcomes'::regclass)
                          AND c.confrelid IN ('coaching.study_catalog_lessons'::regclass, 'coaching.curriculum_versions'::regclass,
                                              'coaching.study_catalog_exam_sessions'::regclass, 'coaching.study_catalog_topics'::regclass,
                                              'coaching.outcome_duration_estimates'::regclass)
                    LOOP
                        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', link.dependent, link.conname);
                    END LOOP;
                END $$;
                """);
            // Exam results named their lessons and topics in Koçluk's copy through triggers (the same link, written as code); the
            // practice exam service checks them with the curriculum service now.
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS guard_catalog_exam_history ON coaching.study_catalog_topics;
                DROP TRIGGER IF EXISTS guard_catalog_exam_history ON coaching.study_catalog_lessons;
                DROP TRIGGER IF EXISTS guard_exam_catalog_references ON coaching.exam_results;
                DROP FUNCTION IF EXISTS coaching.guard_catalog_exam_history();
                DROP FUNCTION IF EXISTS coaching.guard_exam_catalog_references();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION coaching.guard_exam_catalog_references() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE item jsonb; lesson_id uuid; topic_id uuid;
                BEGIN
                    IF NEW.lesson_answers IS NULL THEN RETURN NEW; END IF;
                    IF jsonb_typeof(NEW.lesson_answers) <> 'array' THEN
                        RAISE EXCEPTION 'Exam lesson answers must be an array' USING ERRCODE = '23514';
                    END IF;
                    FOR item IN SELECT jsonb_array_elements(NEW.lesson_answers) LOOP
                        lesson_id := COALESCE(item->>'LessonId', item->>'lessonId')::uuid;
                        topic_id := COALESCE(item->>'TopicId', item->>'topicId')::uuid;
                        PERFORM 1 FROM coaching.study_catalog_lessons WHERE "Id" = lesson_id FOR KEY SHARE;
                        IF NOT FOUND THEN
                            RAISE EXCEPTION 'Exam references a missing catalog lesson' USING ERRCODE = '23503';
                        END IF;
                        IF topic_id IS NOT NULL THEN
                            PERFORM 1 FROM coaching.study_catalog_topics
                                WHERE "Id" = topic_id AND "LessonId" = lesson_id FOR KEY SHARE;
                            IF NOT FOUND THEN
                                RAISE EXCEPTION 'Exam references a missing or mismatched catalog topic' USING ERRCODE = '23503';
                            END IF;
                        END IF;
                    END LOOP;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER guard_exam_catalog_references
                    BEFORE INSERT OR UPDATE OF lesson_answers ON coaching.exam_results
                    FOR EACH ROW EXECUTE FUNCTION coaching.guard_exam_catalog_references();

                CREATE FUNCTION coaching.guard_catalog_exam_history() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM coaching.exam_results AS result
                        CROSS JOIN LATERAL jsonb_array_elements(result.lesson_answers) AS item
                        WHERE COALESCE(item->>'LessonId', item->>'lessonId')::uuid = OLD."Id"
                            OR COALESCE(item->>'TopicId', item->>'topicId')::uuid = OLD."Id") THEN
                        RAISE EXCEPTION 'Catalog entry is referenced by exam history' USING ERRCODE = '23503';
                    END IF;
                    RETURN OLD;
                END $$;
                CREATE TRIGGER guard_catalog_exam_history BEFORE DELETE ON coaching.study_catalog_lessons
                    FOR EACH ROW EXECUTE FUNCTION coaching.guard_catalog_exam_history();
                CREATE TRIGGER guard_catalog_exam_history BEFORE DELETE ON coaching.study_catalog_topics
                    FOR EACH ROW EXECUTE FUNCTION coaching.guard_catalog_exam_history();
                """);
            migrationBuilder.AddForeignKey(name: "FK_student_course_preferences_study_catalog_lessons_LessonId", schema: "coaching", table: "student_course_preferences",
                column: "LessonId", principalSchema: "coaching", principalTable: "study_catalog_lessons", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "FK_student_learning_contexts_curriculum_versions_CurriculumVers", schema: "coaching", table: "student_learning_contexts",
                column: "CurriculumVersionId", principalSchema: "coaching", principalTable: "curriculum_versions", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "FK_student_learning_contexts_study_catalog_exam_sessions_Target", schema: "coaching", table: "student_learning_contexts",
                column: "TargetExamSessionId", principalSchema: "coaching", principalTable: "study_catalog_exam_sessions", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "FK_student_topic_states_study_catalog_topics_TopicId", schema: "coaching", table: "student_topic_states",
                column: "TopicId", principalSchema: "coaching", principalTable: "study_catalog_topics", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "FK_study_plan_tasks_study_catalog_topics_TopicId", schema: "coaching", table: "study_plan_tasks",
                column: "TopicId", principalSchema: "coaching", principalTable: "study_catalog_topics", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
            migrationBuilder.AddForeignKey(name: "FK_study_plan_task_outcomes_outcome_duration_estimates", schema: "coaching", table: "study_plan_task_outcomes",
                columns: ["EstimateId", "OutcomeId"], principalSchema: "coaching", principalTable: "outcome_duration_estimates",
                principalColumns: ["Id", "OutcomeId"], onDelete: ReferentialAction.Restrict);
        }
    }
}
