"""Writes content-packs/curriculum-import/v1/{export,import}.sql from one table list (ADR-003, step 2).

    python3 tools/curriculum/curriculum_import_gen.py content-packs/curriculum-import/v1

Change the list here, regenerate, and run the pack tests; the SQL files are not edited by hand.
"""
import sys, os
OUT = sys.argv[1]

# (json key, coaching source table, curriculum table, [(column, sql type)], key columns, coaching select override)
T = [
 ("exams", "study_catalog_exams", "exams", [("Id","uuid"),("Code","varchar"),("Name","varchar"),("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("versions", "curriculum_versions", "versions", [("Id","uuid"),("Code","varchar"),("Name","varchar"),("VersionLabel","varchar"),("ValidFromYear","integer"),
   ("ValidToYear","integer"),("Source","varchar"),("SourceUrl","varchar"),("IsPublished","boolean")], ["Id"]),
 ("lessons", "study_catalog_lessons", "lessons", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("Name","varchar"),("GradeNumber","integer"),
   ("ExamCode","varchar"),("CurriculumVersionId","uuid"),("IsActive","boolean")], ["Id"]),
 ("units", "study_catalog_units", "units", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("LessonId","uuid"),("Name","varchar"),
   ("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("topics", "study_catalog_topics", "topics", [("Id","uuid"),("Source","varchar"),("SourceId","varchar"),("LessonId","uuid"),("UnitId","uuid"),
   ("ParentId","uuid"),("Name","varchar"),("DisplayOrder","integer"),("IsActive","boolean")], ["Id"]),
 ("officialEditions", "official_curriculum_editions", "official_editions", [("Id","uuid"),("Code","varchar"),("ExamCode","varchar"),("GradeNumber","integer"),
   ("SubjectName","varchar"),("AcademicYearStart","integer"),("AcademicYearEnd","integer"),("SourceUrl","varchar"),("DocumentSha256","varchar"),
   ("ScopeEvidenceUrl","varchar"),("PackageSha256","varchar")], ["Id"]),
 ("officialTopics", "official_curriculum_topics", "official_topics", [("Id","uuid"),("EditionId","uuid"),("Code","varchar"),("Name","varchar"),
   ("OutcomeCount","integer"),("LessonPeriods","integer")], ["Id"]),
 ("outcomes", "study_catalog_outcomes", "outcomes", [("Id","uuid"),("EditionId","uuid"),("OfficialTopicId","uuid"),("ParentOutcomeId","uuid"),("Code","varchar"),
   ("Name","varchar"),("Notes","varchar"),("SourcePage","integer"),("SourceKind","varchar"),("SourceUrl","varchar"),("DisplayOrder","integer"),
   ("IsArchived","boolean")], ["Id"]),
 ("outcomeSources", "study_catalog_outcome_sources", "outcome_sources", [("Id","uuid"),("OutcomeId","uuid"),("Source","varchar"),("SourceId","varchar")], ["Id"]),
 ("topicOutcomes", "study_catalog_topic_outcomes", "topic_outcomes", [("TopicId","uuid"),("OutcomeId","uuid"),("IsApproved","boolean"),("IsRejected","boolean"),
   ("Evidence","varchar"),("ReviewedBy","uuid"),("ReviewedAt","timestamptz")], ["TopicId","OutcomeId"]),
 ("yksScopes", "study_catalog_yks_scopes", "yks_scopes", [("TopicId","uuid"),("ScoreType","varchar"),("TestCode","varchar"),("ExamCode","varchar"),
   ("ForeignLanguage","varchar"),("Evidence","varchar"),("ExcludedOutcomeIds","uuid[]")], ["TopicId","ScoreType","TestCode"]),
 ("editionLessonBindings", "official_curriculum_lesson_bindings", "edition_lesson_bindings", [("EditionId","uuid"),("LessonId","uuid")], ["EditionId","LessonId"]),
]
q = lambda c: f'"{c}"'

# ---------------- export.sql ----------------
X = ["-- content-packs/curriculum-import/v1/export.sql (ADR-003, step 2: the first import).",
     "-- Run on the Koçluk database, read-only. Prints the curriculum-owned part of the Koçluk catalog as ONE line of JSON,",
     "-- with every record's Koçluk id. Koçluk-only data (topic minutes and yield weight, duration estimates and shares,",
     "-- exam sessions, targets, score models) is not exported.",
     "--   PGOPTIONS='-c default_transaction_read_only=on' psql -X -qAt -v ON_ERROR_STOP=1 -d coaching_db -f export.sql > curriculum-catalog.json",
     "\\set ON_ERROR_STOP on",
     "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;",
     "SELECT jsonb_build_object(",
     "  'format', 'curriculum-import/v1',"]
parts = []
for key, src, _dst, cols, keys in T:
    sel = ", ".join("NULL::uuid AS \"ParentOutcomeId\"" if c == "ParentOutcomeId" else q(c) for c, _ in cols)
    order = ", ".join(f'x.{q(k)}' for k in keys)
    parts.append(f"  '{key}', (SELECT coalesce(jsonb_agg(to_jsonb(x) ORDER BY {order}), '[]'::jsonb)\n" +
                 f"    FROM (SELECT {sel} FROM coaching.{src}) x)")
X.append(",\n".join(parts))
X.append(")::text;")
X.append("COMMIT;")
open(os.path.join(OUT, "export.sql"), "w").write("\n".join(X) + "\n")

# ---------------- import.sql ----------------
M = ["-- content-packs/curriculum-import/v1/import.sql (ADR-003, step 2: the first import).",
     "-- Run on the curriculum database; the export arrives on standard input:",
     "--   psql -X -v ON_ERROR_STOP=1 -d curriculum -f import.sql < curriculum-catalog.json",
     "-- One transaction. Inserts the records with their Koçluk ids and updates the ones that differ; never deletes.",
     "-- Afterwards every exported row must exist unchanged, or nothing is kept. A run that changes something records one",
     "-- baseline change set; a second run with the same file changes nothing and records none.",
     "\\set ON_ERROR_STOP on",
     "BEGIN;",
     "SET LOCAL lock_timeout = '10s';",
     "CREATE TEMP TABLE curriculum_import_doc (doc text) ON COMMIT DROP;",
     # CSV with control characters as quote and delimiter: the one JSON line arrives untouched (JSON escapes them).
     "\\copy curriculum_import_doc (doc) FROM pstdin WITH (FORMAT csv, QUOTE E'\\x01', DELIMITER E'\\x02')",
     "CREATE TEMP TABLE curriculum_import_json ON COMMIT DROP AS SELECT doc::jsonb AS j FROM curriculum_import_doc WHERE doc <> '';",
     "DO $$",
     "BEGIN",
     "  IF (SELECT count(*) FROM curriculum_import_json) <> 1",
     "     OR (SELECT j ->> 'format' FROM curriculum_import_json) IS DISTINCT FROM 'curriculum-import/v1' THEN",
     "    RAISE EXCEPTION 'curriculum-import/v1: standard input is not one curriculum-import/v1 export (run psql -f import.sql < curriculum-catalog.json)';",
     "  END IF;",
     "END $$;",
     "CREATE TEMP TABLE curriculum_import_counts (position integer, name text, exported integer, inserted integer, updated integer, matching integer) ON COMMIT DROP;",
     "LOCK TABLE " + ", ".join(f"curriculum.{dst}" for _, _, dst, _, _ in T) + " IN SHARE ROW EXCLUSIVE MODE;",
     ""]
for i, (key, _src, dst, cols, keys) in enumerate(T, 1):
    names = [c for c, _ in cols]
    coldef = ", ".join(f'{q(c)} {t}' for c, t in cols)
    nonkey = [c for c in names if c not in keys]
    src_cte = f"src AS (SELECT r.* FROM curriculum_import_json, jsonb_to_recordset(j -> '{key}') AS r({coldef}))"
    if nonkey:
        conflict = (f"ON CONFLICT ({', '.join(map(q, keys))}) DO UPDATE SET " + ", ".join(f"{q(c)} = excluded.{q(c)}" for c in nonkey) +
                    f"\n    WHERE ({', '.join('t.' + q(c) for c in nonkey)}) IS DISTINCT FROM ({', '.join('excluded.' + q(c) for c in nonkey)})")
    else:
        conflict = f"ON CONFLICT ({', '.join(map(q, keys))}) DO NOTHING"
    M.append(f"-- {i}. {dst}")
    M.append(f"WITH {src_cte},")
    M.append(f"up AS (\n  INSERT INTO curriculum.{dst} AS t ({', '.join(map(q, names))})\n  SELECT {', '.join(map(q, names))} FROM src\n  {conflict}\n  RETURNING (xmax = 0) AS inserted)")
    M.append(f"INSERT INTO curriculum_import_counts (position, name, exported, inserted, updated)\n" +
             f"SELECT {i}, '{dst}', (SELECT count(*) FROM src), count(*) FILTER (WHERE inserted), count(*) FILTER (WHERE NOT inserted) FROM up;")
    match = " AND ".join(f"t.{q(c)} IS NOT DISTINCT FROM s.{q(c)}" for c in names)
    M.append(f"WITH {src_cte}\nUPDATE curriculum_import_counts SET matching = (\n  SELECT count(*) FROM src s JOIN curriculum.{dst} t ON {match})\nWHERE name = '{dst}';")
    M.append("")
M += [
 "DO $$",
 "DECLARE row record; total_inserted integer; total_updated integer; change_set bigint;",
 "BEGIN",
 "  FOR row IN SELECT * FROM curriculum_import_counts ORDER BY position LOOP",
 "    RAISE NOTICE '%: % exported, % inserted, % updated, % matching', row.name, row.exported, row.inserted, row.updated, row.matching;",
 "    IF row.matching <> row.exported THEN",
 "      RAISE EXCEPTION 'curriculum-import/v1: %: % of % exported rows match after the import; nothing was kept', row.name, row.matching, row.exported;",
 "    END IF;",
 "  END LOOP;",
 "  SELECT sum(inserted), sum(updated) INTO total_inserted, total_updated FROM curriculum_import_counts;",
 "  IF total_inserted + total_updated > 0 THEN",
 "    INSERT INTO curriculum.change_sets (\"PublishedAt\", \"PublishedBy\", \"Summary\", \"Payload\")",
 "    VALUES (now(), NULL, 'Koçluk kataloğunun aktarımı (curriculum-import/v1)',",
 "      jsonb_build_object('kind', 'baseline', 'format', 'curriculum-import/v1', 'tables',",
 "        (SELECT jsonb_object_agg(name, jsonb_build_object('exported', exported, 'inserted', inserted, 'updated', updated)) FROM curriculum_import_counts)))",
 "    RETURNING \"Sequence\" INTO change_set;",
 "    RAISE NOTICE 'curriculum-import/v1: % inserted, % updated; change set %', total_inserted, total_updated, change_set;",
 "  ELSE",
 "    RAISE NOTICE 'curriculum-import/v1: 0 inserted, 0 updated; nothing changed';",
 "  END IF;",
 "END $$;",
 "COMMIT;",
]
open(os.path.join(OUT, "import.sql"), "w").write("\n".join(M) + "\n")
print("ok")
