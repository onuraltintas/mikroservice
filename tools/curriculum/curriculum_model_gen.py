"""The model spec of the curriculum schema (ADR-003).

It generated, once, CurriculumModel.cs, the initial migration 20261207130000_InitialCurriculum and its snapshot, so the
three could not disagree. From then on the model changes like any EF model: edit CurriculumModel.cs, add a migration with
the EF tools, and keep the spec below in step.

    python3 tools/curriculum/curriculum_model_gen.py --ddl-only tests/E2E/fixtures/curriculum-import/curriculum-schema.sql
regenerates the plain SQL schema the import rehearsal uses (content-packs/curriculum-import/v1/pack.test.mjs checks that
it matches the EF snapshot).
"""
import sys, os

DDL_ONLY = sys.argv[1] == "--ddl-only"
OUT = None if DDL_ONLY else sys.argv[1]
DDL_PATH = sys.argv[2] if len(sys.argv) > 2 else None
SCHEMA = "curriculum"
NS = "Curriculum.Domain"

# property kinds -> (clr type in snapshot, column type)
def col(kind, maxlen=None):
    return {
        "guid": ("Guid", "uuid"), "guid?": ("Guid?", "uuid"),
        "int": ("int", "integer"), "int?": ("int?", "integer"),
        "bool": ("bool", "boolean"), "long": ("long", "bigint"),
        "datetime": ("DateTime", "timestamp with time zone"), "datetime?": ("DateTime?", "timestamp with time zone"),
        "string": ("string", f"character varying({maxlen})"), "string?": ("string", f"character varying({maxlen})"),
        "jsonb": ("string", "jsonb"), "guid[]": ("Guid[]", "uuid[]"),
        "date": ("DateOnly", "date"), "date?": ("DateOnly?", "date"),
        "decimal": ("decimal", f"numeric({maxlen})"), "decimal?": ("decimal?", f"numeric({maxlen})"),
        "datetimeoffset?": ("DateTimeOffset?", "timestamp with time zone"),
    }[kind]

def P(name, kind, maxlen=None):
    return dict(name=name, kind=kind, maxlen=maxlen)

E = []
def entity(cls, table, props, key, indexes=(), fks=(), checks=(), seed=None, identity=False):
    E.append(dict(cls=cls, table=table, props=props, key=list(key), indexes=list(indexes), fks=list(fks), checks=list(checks), seed=seed, identity=identity))

def q(s):  # SQL identifier quoted for check constraints
    return '\\"' + s + '\\"'

entity("CurriculumExam", "exams", [P("Id","guid"), P("Code","string",10), P("Name","string",300), P("DisplayOrder","int"), P("IsActive","bool")],
       ["Id"], indexes=[(["Code"], True)], checks=[("ck_exam_order", f'{q("DisplayOrder")} >= 0')],
       seed=[dict(Id=f"f0ca1000-0000-4000-8000-{i+1:012d}", Code=c, Name=n, DisplayOrder=i, IsActive=True) for i, (c, n) in enumerate([
           ("LGS", "Liselere Geçiş Sistemi"), ("TYT", "Temel Yeterlilik Testi"), ("AYT", "Alan Yeterlilik Testleri"),
           ("YDT", "Yabancı Dil Testi"), ("TDP", "Temel Destek Paketleri")])])
entity("CurriculumVersion", "versions", [P("Id","guid"), P("Code","string",100), P("Name","string",300), P("VersionLabel","string",100),
       P("ValidFromYear","int"), P("ValidToYear","int"), P("Source","string",300), P("SourceUrl","string?",1000), P("IsPublished","bool")],
       ["Id"], indexes=[(["Code"], True)],
       checks=[("ck_version_years", f'{q("ValidFromYear")} BETWEEN 2000 AND 2200 AND {q("ValidToYear")} BETWEEN {q("ValidFromYear")} AND 2200')])
entity("CurriculumLesson", "lessons", [P("Id","guid"), P("Source","string",100), P("SourceId","string",100), P("Name","string",300),
       P("GradeNumber","int?"), P("ExamCode","string?",10), P("CurriculumVersionId","guid?"), P("IsActive","bool")],
       ["Id"], indexes=[(["Source","SourceId"], True), (["IsActive","GradeNumber","ExamCode"], False)],
       fks=[(["CurriculumVersionId"], "CurriculumVersion", "versions", False)],
       checks=[("ck_lesson_grade", f'{q("GradeNumber")} IS NULL OR {q("GradeNumber")} BETWEEN 1 AND 12')])
entity("CurriculumUnit", "units", [P("Id","guid"), P("Source","string",100), P("SourceId","string",100), P("LessonId","guid"),
       P("Name","string",300), P("DisplayOrder","int?"), P("IsActive","bool")],
       ["Id"], indexes=[(["Source","SourceId"], True)], fks=[(["LessonId"], "CurriculumLesson", "lessons", True)],
       checks=[("ck_unit_order", f'{q("DisplayOrder")} IS NULL OR {q("DisplayOrder")} >= 0')])
entity("CurriculumTopic", "topics", [P("Id","guid"), P("Source","string",100), P("SourceId","string",100), P("LessonId","guid"),
       P("UnitId","guid"), P("ParentId","guid?"), P("Name","string",300), P("DisplayOrder","int?"), P("IsActive","bool"),
       P("EstimatedMinutes","int?"), P("YieldWeight","int")],
       ["Id"], indexes=[(["Source","SourceId"], True), (["LessonId","IsActive","DisplayOrder"], False)],
       fks=[(["LessonId"], "CurriculumLesson", "lessons", True), (["UnitId"], "CurriculumUnit", "units", True),
            (["ParentId"], "CurriculumTopic", "topics", False)],
       checks=[("ck_topic_order", f'{q("DisplayOrder")} IS NULL OR {q("DisplayOrder")} >= 0'),
               ("ck_topic_parent", f'{q("ParentId")} IS NULL OR {q("ParentId")} <> {q("Id")}')])
entity("OfficialEdition", "official_editions", [P("Id","guid"), P("Code","string",100), P("ExamCode","string",10), P("GradeNumber","int?"),
       P("SubjectName","string",300), P("AcademicYearStart","int"), P("AcademicYearEnd","int"), P("SourceUrl","string",1000),
       P("DocumentSha256","string",64), P("ScopeEvidenceUrl","string",1000), P("PackageSha256","string",64)],
       ["Id"], indexes=[(["Code"], True)],
       checks=[("ck_edition_scope", f'({q("GradeNumber")} IS NULL OR {q("GradeNumber")} BETWEEN 1 AND 12) AND {q("AcademicYearStart")} BETWEEN 2000 AND 2200 AND {q("AcademicYearEnd")} BETWEEN {q("AcademicYearStart")} AND 2200')])
entity("OfficialTopic", "official_topics", [P("Id","guid"), P("EditionId","guid"), P("Code","string",100), P("Name","string",300),
       P("OutcomeCount","int"), P("LessonPeriods","int?")],
       ["Id"], indexes=[(["EditionId","Code"], True)], fks=[(["EditionId"], "OfficialEdition", "official_editions", True)],
       checks=[("ck_official_topic_budget", f'{q("OutcomeCount")} BETWEEN 1 AND 500 AND ({q("LessonPeriods")} IS NULL OR {q("LessonPeriods")} BETWEEN 1 AND 500)')])
entity("CurriculumOutcome", "outcomes", [P("Id","guid"), P("EditionId","guid"), P("OfficialTopicId","guid"), P("ParentOutcomeId","guid?"),
       P("Code","string",100), P("Name","string",2000), P("Notes","string",8000), P("SourcePage","int?"), P("SourceKind","string",20),
       P("SourceUrl","string?",1000), P("DisplayOrder","int"), P("IsArchived","bool")],
       ["Id"], indexes=[(["EditionId","Code"], True)],
       fks=[(["EditionId"], "OfficialEdition", "official_editions", True), (["OfficialTopicId"], "OfficialTopic", "official_topics", True),
            (["ParentOutcomeId"], "CurriculumOutcome", "outcomes", False)],
       checks=[("ck_outcome_parent", f'{q("ParentOutcomeId")} IS NULL OR {q("ParentOutcomeId")} <> {q("Id")}'),
               ("ck_outcome_source", f"({q('SourcePage')} IS NULL OR {q('SourcePage')} > 0) AND {q('DisplayOrder')} > 0 AND {q('SourceKind')} IN ('Official','ExamSkill') AND ({q('SourceKind')} <> 'Official' OR {q('SourcePage')} IS NOT NULL) AND ({q('SourceKind')} <> 'ExamSkill' OR {q('SourceUrl')} IS NOT NULL)")])
entity("OutcomeSource", "outcome_sources", [P("Id","guid"), P("OutcomeId","guid"), P("Source","string",100), P("SourceId","string",100)],
       ["Id"], indexes=[(["Source","SourceId"], True)], fks=[(["OutcomeId"], "CurriculumOutcome", "outcomes", True)])
entity("TopicOutcome", "topic_outcomes", [P("TopicId","guid"), P("OutcomeId","guid"), P("IsApproved","bool"), P("IsRejected","bool"),
       P("Evidence","string",2000), P("ReviewedBy","guid?"), P("ReviewedAt","datetime?")],
       ["TopicId","OutcomeId"], fks=[(["TopicId"], "CurriculumTopic", "topics", True), (["OutcomeId"], "CurriculumOutcome", "outcomes", True)],
       checks=[("ck_topic_outcome_review_state", f'NOT ({q("IsApproved")} AND {q("IsRejected")})')])
entity("YksScope", "yks_scopes", [P("TopicId","guid"), P("ScoreType","string",10), P("TestCode","string",40), P("ExamCode","string",10),
       P("ForeignLanguage","string?",30), P("Evidence","string",2000), P("ExcludedOutcomeIds","guid[]")],
       ["TopicId","ScoreType","TestCode"], indexes=[(["ScoreType","ExamCode","ForeignLanguage"], False)],
       fks=[(["TopicId"], "CurriculumTopic", "topics", True)],
       checks=[("ck_yks_scope", f"{q('ExamCode')} IN ('TYT','AYT','YDT') AND {q('ScoreType')} IN ('TYT','SAY','EA','SOZ','DIL') AND ({q('ExamCode')} <> 'AYT' OR {q('ScoreType')} IN ('SAY','EA','SOZ')) AND (({q('ExamCode')} = 'YDT' AND {q('ScoreType')} = 'DIL' AND {q('ForeignLanguage')} IS NOT NULL AND {q('ForeignLanguage')} = 'English') OR ({q('ExamCode')} <> 'YDT' AND {q('ForeignLanguage')} IS NULL))")])
entity("EditionLessonBinding", "edition_lesson_bindings", [P("EditionId","guid"), P("LessonId","guid")],
       ["EditionId","LessonId"], fks=[(["EditionId"], "OfficialEdition", "official_editions", True), (["LessonId"], "CurriculumLesson", "lessons", True)])
# Study data that describes the curriculum (decision 07.12.2026); migration 20261207220000_StudyData. Composite foreign keys
# (shares → links and estimates) are only in the EF model; the test schema needs the columns.
entity("CurriculumExamSession", "exam_sessions", [P("Id","guid"), P("ExamId","guid"), P("Date","date"), P("Label","string",100),
       P("ApplicationStart","date?"), P("ApplicationEnd","date?")],
       ["Id"], indexes=[(["ExamId","Date"], True), (["ExamId","Label"], True)], fks=[(["ExamId"], "CurriculumExam", "exams", True)])
entity("OutcomeDurationEstimate", "outcome_duration_estimates", [P("Id","guid"), P("OutcomeId","guid"), P("Number","int"),
       P("LearningMinutes","int"), P("PracticeMinutes","int"), P("CheckMinutes","int"), P("Method","string",40), P("Confidence","string",20),
       P("Evidence","string",2000), P("ReviewedBy","guid?"), P("ReviewedAt","datetime?"), P("IsPublished","bool")],
       ["Id"], indexes=[(["OutcomeId","Number"], True)], fks=[(["OutcomeId"], "CurriculumOutcome", "outcomes", True)])
entity("TopicOutcomeShare", "topic_outcome_shares", [P("TopicId","guid"), P("OutcomeId","guid"), P("EstimateId","guid"),
       P("LearningMinutes","int"), P("PracticeMinutes","int"), P("CheckMinutes","int"), P("ScopeDescription","string",2000)],
       ["TopicId","OutcomeId","EstimateId"])
# Targets and placement (ADR-003 B2, 07.12.2026), moved from Koçluk with the same ids.
entity("TargetUniversityProgram", "target_programs", [P("Id","guid"), P("Source","string",100), P("SourceId","string",100), P("Name","string",300), P("City","string?",300), P("District","string?",300), P("ScoreType","string?",30), P("InstitutionType","string?",300), P("Language","string?",300), P("Field","string?",300), P("Quota","int?"), P("Placed","int?"), P("MinimumScore","decimal?","12,5"), P("MaximumScore","decimal?","12,5"), P("Rank","int?"), P("Percentile","decimal?","7,4"), P("Scholarship","string?",300), P("EducationType","string?",300), P("CatalogYear","int?"), P("ScoreYear","int?"), P("PlacementStage","string?",40), P("SourceUrl","string?",2000), P("UpdatedAt","datetimeoffset?"), P("IsActive","bool"), P("UniversityName","string",300), P("ProgramCode","string?",50), P("FacultyName","string?",300), P("ProgramType","string?",20)],
       ["Id"], indexes=[(['Source', 'SourceId'], True), (['ProgramCode'], True), (['IsActive', 'ScoreType'], False), (['IsActive', 'City'], False)],
       checks=[("ck_target_program_values", '("Quota" IS NULL OR "Quota" >= 0) AND ("Placed" IS NULL OR "Placed" >= 0) AND ("Rank" IS NULL OR "Rank" > 0) AND ("Percentile" IS NULL OR "Percentile" BETWEEN 0 AND 100) AND ("MinimumScore" IS NULL OR "MinimumScore" >= 0) AND ("MaximumScore" IS NULL OR "MaximumScore" >= 0) AND ("MinimumScore" IS NULL OR "MaximumScore" IS NULL OR "MinimumScore" <= "MaximumScore")'.replace('"', '\\"')), ("ck_target_program_year", '("CatalogYear" IS NULL OR "CatalogYear" BETWEEN 2026 AND 2100) AND ("ScoreYear" IS NULL OR "ScoreYear" BETWEEN 1900 AND 2100)'.replace('"', '\\"')), ("ck_target_program_degree", '"ProgramType" IS NULL OR "ProgramType" IN (\'Associate\',\'Bachelor\')'.replace('"', '\\"')), ("ck_target_program_score_type", '"ScoreType" IS NULL OR "ScoreType" IN (\'TYT\',\'SAY\',\'EA\',\'SOZ\',\'YDT\')'.replace('"', '\\"'))])
entity("TargetSchool", "target_schools", [P("Id","guid"), P("Source","string",100), P("SourceId","string",100), P("Name","string",300), P("City","string?",300), P("District","string?",300), P("ScoreType","string?",30), P("InstitutionType","string?",300), P("Language","string?",300), P("Field","string?",300), P("Quota","int?"), P("Placed","int?"), P("MinimumScore","decimal?","12,5"), P("MaximumScore","decimal?","12,5"), P("Rank","int?"), P("Percentile","decimal?","7,4"), P("Scholarship","string?",300), P("EducationType","string?",300), P("CatalogYear","int?"), P("ScoreYear","int?"), P("PlacementStage","string?",40), P("SourceUrl","string?",2000), P("UpdatedAt","datetimeoffset?"), P("IsActive","bool"), P("ProvinceId","string?",20), P("DistrictId","string?",20)],
       ["Id"], indexes=[(['Source', 'SourceId'], True), (['IsActive', 'City', 'District'], False)],
       checks=[("ck_target_school_values", '("Quota" IS NULL OR "Quota" >= 0) AND ("Placed" IS NULL OR "Placed" >= 0) AND ("Rank" IS NULL OR "Rank" > 0) AND ("Percentile" IS NULL OR "Percentile" BETWEEN 0 AND 100) AND ("MinimumScore" IS NULL OR "MinimumScore" >= 0) AND ("MaximumScore" IS NULL OR "MaximumScore" >= 0) AND ("MinimumScore" IS NULL OR "MaximumScore" IS NULL OR "MinimumScore" <= "MaximumScore")'.replace('"', '\\"')), ("ck_target_school_year", '("CatalogYear" IS NULL OR "CatalogYear" BETWEEN 2026 AND 2100) AND ("ScoreYear" IS NULL OR "ScoreYear" BETWEEN 1900 AND 2100)'.replace('"', '\\"')), ("ck_target_school", '"City" IS NOT NULL AND "District" IS NOT NULL AND "ScoreType" = \'LGS\' AND ("MinimumScore" IS NULL OR "MinimumScore" <= 500) AND ("MaximumScore" IS NULL OR "MaximumScore" <= 500)'.replace('"', '\\"')), ("ck_target_school_location_pair", '("ProvinceId" IS NULL AND "DistrictId" IS NULL) OR ("ProvinceId" IS NOT NULL AND "DistrictId" IS NOT NULL)'.replace('"', '\\"'))])
entity("ScoreModel", "score_models", [P("Id","guid"), P("Year","int"), P("ScoreType","string",10), P("BaseScore","decimal","8,3"), P("DiplomaWeight","decimal","6,4"), P("CoefficientsJson","jsonb"), P("RanksJson","jsonb"), P("UncertaintyShare","decimal","6,4"), P("UncertaintyCap","decimal?","8,3"), P("ImportedByUserId","guid"), P("ImportedAt","datetime"), P("CreatedAt","datetime"), P("UpdatedAt","datetime?")],
       ["Id"], indexes=[(['ScoreType', 'Year'], True)],
       checks=[("ck_score_model_type", '"ScoreType" IN (\'LGS\', \'TYT\', \'SAY\', \'EA\', \'SOZ\', \'DIL\', \'P1\', \'P2_TUR\', \'P2_IMAT\', \'P2_FEN\', \'P2_SOS\', \'P2_TDE\', \'P2_TAR\', \'P2_COG\', \'P2_MAT\', \'P2_FIZ\', \'P2_KIM\', \'P2_BIO\', \'P2_REH\', \'P2_SINIF\', \'P2_OKUL\', \'P2_BED\', \'P2_OZEL\', \'P2_16\', \'P2_17\')'.replace('"', '\\"')), ("ck_score_model_year", '"Year" BETWEEN 2018 AND 2100'.replace('"', '\\"'))])
entity("ScoreModelVersion", "score_model_versions", [P("Id","guid"), P("UploadId","guid"), P("Year","int"), P("ScoreType","string",10), P("Action","string",10), P("BaseScore","decimal","8,3"), P("DiplomaWeight","decimal","6,4"), P("CoefficientsJson","jsonb"), P("RanksJson","jsonb"), P("UncertaintyShare","decimal","6,4"), P("UncertaintyCap","decimal?","8,3"), P("RankRows","int"), P("FileSha256","string?",64), P("Reason","string?",500), P("ActorUserId","guid"), P("CreatedAt","datetime"), P("RestoredFromId","guid?")],
       ["Id"], indexes=[(['Year', 'ScoreType', 'CreatedAt'], False), (['UploadId'], False)],
       checks=[("ck_score_model_version_type", '"ScoreType" IN (\'LGS\', \'TYT\', \'SAY\', \'EA\', \'SOZ\', \'DIL\', \'P1\', \'P2_TUR\', \'P2_IMAT\', \'P2_FEN\', \'P2_SOS\', \'P2_TDE\', \'P2_TAR\', \'P2_COG\', \'P2_MAT\', \'P2_FIZ\', \'P2_KIM\', \'P2_BIO\', \'P2_REH\', \'P2_SINIF\', \'P2_OKUL\', \'P2_BED\', \'P2_OZEL\', \'P2_16\', \'P2_17\')'.replace('"', '\\"')), ("ck_score_model_version_action", '"Action" IN (\'Upload\', \'Restore\', \'Delete\')'.replace('"', '\\"')), ("ck_score_model_version_year", '"Year" BETWEEN 2018 AND 2100'.replace('"', '\\"'))])
entity("TargetAuditEntry", "target_audit", [P("Id","guid"), P("At","datetime"), P("By","guid"), P("Action","string",40), P("Kind","string",20),
       P("EntityId","string",100), P("Label","string",300), P("Reason","string",500), P("Before","string?",64), P("After","string?",64)],
       ["Id"], indexes=[(['Kind', 'EntityId', 'At'], False), (['At'], False)],
       checks=[("ck_target_audit_kind", '"Kind" IN (\'Program\', \'School\', \'ScoreModel\')'.replace('"', '\\"'))])
entity("CurriculumChangeSet", "change_sets", [P("Sequence","long"), P("PublishedAt","datetime"), P("PublishedBy","guid?"),
       P("Summary","string",500), P("Payload","jsonb")], ["Sequence"], identity=True)

def auto_fk_indexes(e):
    covered = [cols for cols, _ in e["indexes"]] + [e["key"]]
    result = []
    for cols, *_ in e["fks"]:
        if not any(c[:len(cols)] == cols for c in covered):
            result.append(cols)
            covered.append(cols)
    return result

def all_indexes(e):
    return [(cols, uniq) for cols, uniq in e["indexes"]] + [(cols, False) for cols in auto_fk_indexes(e)]

def cs_value(v):
    if isinstance(v, bool): return "true" if v else "false"
    if isinstance(v, int): return str(v)
    if isinstance(v, str) and len(v) == 36 and v.count("-") == 4: return f'new Guid("{v}")'
    return '"' + v + '"'

# ---------- plain SQL DDL (test fixture for the import pack rehearsal) ----------
if DDL_PATH:
    D = ['-- Generated from the same model spec as Curriculum.Infrastructure/Migrations/20261207130000_InitialCurriculum.',
         '-- Used only by tests/E2E/curriculum-import.postgres.test.mjs to rehearse the import pack without the .NET host.',
         f'CREATE SCHEMA IF NOT EXISTS {SCHEMA};']
    for e in E:
        lines = []
        for p in e["props"]:
            _, coltype = col(p["kind"], p["maxlen"])
            nn = "" if p["kind"].endswith("?") else " NOT NULL"
            ident = " GENERATED BY DEFAULT AS IDENTITY" if e["identity"] and p["name"] == e["key"][0] else ""
            lines.append(f'  "{p["name"]}" {coltype}{ident}{nn}')
        lines.append(f'  CONSTRAINT "PK_{e["table"]}" PRIMARY KEY (' + ", ".join(f'"{k}"' for k in e["key"]) + ')')
        for name, sql in e["checks"]:
            lines.append(f'  CONSTRAINT {name} CHECK ({sql.replace(chr(92) + chr(34), chr(34))})')
        for cols_, principal, ptable, _ in e["fks"]:
            lines.append(f'  CONSTRAINT "FK_{e["table"]}_{ptable}_{"_".join(cols_)}" FOREIGN KEY ("{cols_[0]}") REFERENCES {SCHEMA}.{ptable} ("Id") ON DELETE RESTRICT')
        D.append(f'CREATE TABLE {SCHEMA}.{e["table"]} (\n' + ",\n".join(lines) + "\n);")
        for cols_, uniq in all_indexes(e):
            D.append(f'CREATE {"UNIQUE " if uniq else ""}INDEX "IX_{e["table"]}_{"_".join(cols_)}" ON {SCHEMA}.{e["table"]} (' + ", ".join(f'"{c}"' for c in cols_) + ');')
        if e["seed"]:
            names = list(e["seed"][0].keys())
            vals = []
            for r in e["seed"]:
                vals.append("(" + ", ".join(("TRUE" if v else "FALSE") if isinstance(v, bool) else str(v) if isinstance(v, int) else "'" + v + "'" for v in (r[n] for n in names)) + ")")
            D.append(f'INSERT INTO {SCHEMA}.{e["table"]} (' + ", ".join(f'"{n}"' for n in names) + ") VALUES\n  " + ",\n  ".join(vals) + ";")
    open(DDL_PATH, "w").write("\n".join(D) + "\n")
    print("ddl", DDL_PATH)

if DDL_ONLY:
    sys.exit(0)

# ---------- configuration ----------
cfg = ['// Generated once from tools/curriculum/curriculum_model_gen.py (ADR-003). Edit this file and add EF migrations from now on.',
       'using Curriculum.Domain;', 'using Microsoft.EntityFrameworkCore;', '', 'namespace Curriculum.Infrastructure;', '',
       '/// <summary>The curriculum tables (schema "curriculum"). Same shapes and ids as Koçluk\'s catalog (ADR-003).</summary>',
       'internal static class CurriculumModel', '{', '    internal static void Configure(ModelBuilder modelBuilder)', '    {']
for e in E:
    cfg.append(f'        modelBuilder.Entity<{e["cls"]}>(entity =>')
    cfg.append('        {')
    if e["checks"]:
        cfg.append(f'            entity.ToTable("{e["table"]}", table =>')
        cfg.append('            {')
        for name, sql in e["checks"]:
            cfg.append(f'                table.HasCheckConstraint("{name}", "{sql}");')
        cfg.append('            });')
    else:
        cfg.append(f'            entity.ToTable("{e["table"]}");')
    if len(e["key"]) == 1:
        cfg.append(f'            entity.HasKey(x => x.{e["key"][0]});')
    else:
        cfg.append('            entity.HasKey(x => new { ' + ", ".join("x." + k for k in e["key"]) + ' });')
    for p in e["props"]:
        if p["kind"] in ("string", "string?"):
            req = ".IsRequired()" if p["kind"] == "string" else ""
            cfg.append(f'            entity.Property(x => x.{p["name"]}).HasMaxLength({p["maxlen"]}){req};')
        elif p["kind"] == "jsonb":
            cfg.append(f'            entity.Property(x => x.{p["name"]}).HasColumnType("jsonb").IsRequired();')
    for cols, uniq in e["indexes"]:
        sel = f"x.{cols[0]}" if len(cols) == 1 else "new { " + ", ".join("x." + c for c in cols) + " }"
        cfg.append(f'            entity.HasIndex(x => {sel}){".IsUnique()" if uniq else ""};')
    for cols, principal, _table, _req in e["fks"]:
        cfg.append(f'            entity.HasOne<{principal}>().WithMany().HasForeignKey(x => x.{cols[0]}).OnDelete(DeleteBehavior.Restrict);')
    if e["seed"]:
        cfg.append('            entity.HasData(')
        rows = []
        for row in e["seed"]:
            rows.append('                new { ' + ", ".join(f'{k} = {cs_value(v)}' for k, v in row.items()) + ' }')
        cfg.append(",\n".join(rows) + ");")
    cfg.append('        });')
    cfg.append('')
cfg[-1] = '    }'
cfg.append('}')
open(os.path.join(OUT, "CurriculumModel.cs"), "w").write("\n".join(cfg) + "\n")

# ---------- snapshot / designer body ----------
def snapshot_body():
    L = []
    for e in sorted(E, key=lambda e: f'{NS}.{e["cls"]}'):
        L.append(f'            modelBuilder.Entity("{NS}.{e["cls"]}", b =>')
        L.append('                {')
        props = sorted(e["props"], key=lambda p: (0 if p["name"] in e["key"] else 1, e["key"].index(p["name"]) if p["name"] in e["key"] else 0, p["name"]))
        for p in props:
            clr, coltype = col(p["kind"], p["maxlen"])
            chain = []
            single_key = len(e["key"]) == 1 and p["name"] == e["key"][0]
            if single_key: chain.append(".ValueGeneratedOnAdd()")
            if p["kind"] in ("string", "jsonb", "guid[]"): chain.append(".IsRequired()")
            if p["maxlen"]: chain.append(f".HasMaxLength({p['maxlen']})")
            chain.append(f'.HasColumnType("{coltype}")')
            method = "PrimitiveCollection" if p["kind"] == "guid[]" else "Property"
            L.append(f'                    b.{method}<{clr}>("{p["name"]}")')
            for i, c in enumerate(chain):
                L.append("                        " + c + (";" if i == len(chain) - 1 else ""))
            L.append("")
            if single_key and e["identity"]:
                L.append(f'                    NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(b.Property<{clr}>("{p["name"]}"));')
                L.append("")
        L.append('                    b.HasKey(' + ", ".join(f'"{k}"' for k in e["key"]) + ');')
        L.append("")
        for cols, uniq in sorted(all_indexes(e), key=lambda x: x[0]):
            L.append('                    b.HasIndex(' + ", ".join(f'"{c}"' for c in cols) + ')' + ("" if uniq else ";"))
            if uniq: L.append("                        .IsUnique();")
            L.append("")
        if e["checks"]:
            L.append(f'                    b.ToTable("{e["table"]}", "{SCHEMA}", t =>')
            L.append('                        {')
            for i, (name, sql) in enumerate(sorted(e["checks"])):
                L.append(f'                            t.HasCheckConstraint("{name}", "{sql}");')
                if i < len(e["checks"]) - 1: L.append("")
            L.append('                        });')
        else:
            L.append(f'                    b.ToTable("{e["table"]}", "{SCHEMA}");')
        if e["seed"]:
            L.append("")
            L.append("                    b.HasData(")
            rows = []
            for row in e["seed"]:
                keys = ["Id"] + sorted(k for k in row if k != "Id")
                body = ",\n".join(f"                            {k} = {cs_value(row[k])}" for k in keys)
                rows.append("                        new\n                        {\n" + body + "\n                        }")
            L.append(",\n".join(rows) + ");")
        L.append('                });')
        L.append("")
    for e in sorted(E, key=lambda e: f'{NS}.{e["cls"]}'):
        if not e["fks"]: continue
        L.append(f'            modelBuilder.Entity("{NS}.{e["cls"]}", b =>')
        L.append('                {')
        for i, (cols, principal, _t, req) in enumerate(e["fks"]):
            L.append(f'                    b.HasOne("{NS}.{principal}", null)')
            L.append('                        .WithMany()')
            L.append('                        .HasForeignKey(' + ", ".join(f'"{c}"' for c in cols) + ')')
            L.append('                        .OnDelete(DeleteBehavior.Restrict)' + (";" if not req else ""))
            if req: L.append('                        .IsRequired();')
            if i < len(e["fks"]) - 1: L.append("")
        L.append('                });')
        L.append("")
    return "\n".join(L).rstrip() + "\n"

HEAD = '''﻿// <auto-generated />
using System;
using Curriculum.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
{mig}using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Curriculum.Infrastructure.Migrations
{{
    [DbContext(typeof(CurriculumDbContext))]
{attr}    partial class {cls}{base}
    {{
        {doc}protected override void {method}(ModelBuilder modelBuilder)
        {{
#pragma warning disable 612, 618
            modelBuilder
                .HasDefaultSchema("{schema}")
                .HasAnnotation("ProductVersion", "10.0.12")
                .HasAnnotation("Relational:MaxIdentifierLength", 63);

            NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

{body}#pragma warning restore 612, 618
        }}
    }}
}}
'''
MIG = "20261207130000_InitialCurriculum"
body = snapshot_body()
mig_dir = os.path.join(OUT, "Migrations")
open(os.path.join(mig_dir, "CurriculumDbContextModelSnapshot.cs"), "w").write(HEAD.format(mig="", attr="", cls="CurriculumDbContextModelSnapshot",
    base=" : ModelSnapshot", doc="", method="BuildModel", schema=SCHEMA, body=body))
open(os.path.join(mig_dir, f"{MIG}.Designer.cs"), "w").write(HEAD.format(mig="using Microsoft.EntityFrameworkCore.Migrations;\n",
    attr=f'    [Migration("{MIG}")]\n', cls="InitialCurriculum", base="", doc="/// <inheritdoc />\n        ", method="BuildTargetModel", schema=SCHEMA, body=body))

# ---------- migration ----------
def cs_type(kind):
    return {"guid": "Guid", "guid?": "Guid", "int": "int", "int?": "int", "bool": "bool", "long": "long", "datetime": "DateTime",
            "datetime?": "DateTime", "string": "string", "string?": "string", "jsonb": "string", "guid[]": "Guid[]"}[kind]

M = ['using System;', 'using Microsoft.EntityFrameworkCore.Migrations;', 'using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;', '',
     '#nullable disable', '', 'namespace Curriculum.Infrastructure.Migrations', '{', '    /// <inheritdoc />',
     '    public partial class InitialCurriculum : Migration', '    {', '        /// <inheritdoc />',
     '        protected override void Up(MigrationBuilder migrationBuilder)', '        {',
     f'            migrationBuilder.EnsureSchema(\n                name: "{SCHEMA}");', '']
for e in E:
    M.append('            migrationBuilder.CreateTable(')
    M.append(f'                name: "{e["table"]}",')
    M.append(f'                schema: "{SCHEMA}",')
    M.append('                columns: table => new')
    M.append('                {')
    cols = []
    for p in e["props"]:
        _, coltype = col(p["kind"], p["maxlen"])
        nullable = "true" if p["kind"].endswith("?") else "false"
        ml = f', maxLength: {p["maxlen"]}' if p["maxlen"] else ""
        line = f'                    {p["name"]} = table.Column<{cs_type(p["kind"])}>(type: "{coltype}"{ml}, nullable: {nullable})'
        if e["identity"] and p["name"] == e["key"][0]:
            line += '\n                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn)'
        cols.append(line)
    M.append(",\n".join(cols))
    M.append('                },')
    M.append('                constraints: table =>')
    M.append('                {')
    if len(e["key"]) == 1:
        M.append(f'                    table.PrimaryKey("PK_{e["table"]}", x => x.{e["key"][0]});')
    else:
        M.append(f'                    table.PrimaryKey("PK_{e["table"]}", x => new {{ ' + ", ".join("x." + k for k in e["key"]) + ' });')
    for name, sql in e["checks"]:
        M.append(f'                    table.CheckConstraint("{name}", "{sql}");')
    for cols_, principal, ptable, _req in e["fks"]:
        M.append('                    table.ForeignKey(')
        M.append(f'                        name: "FK_{e["table"]}_{ptable}_{"_".join(cols_)}",')
        M.append(f'                        column: x => x.{cols_[0]},')
        M.append(f'                        principalSchema: "{SCHEMA}",')
        M.append(f'                        principalTable: "{ptable}",')
        M.append('                        principalColumn: "Id",')
        M.append('                        onDelete: ReferentialAction.Restrict);')
    M.append('                });')
    M.append('')
for e in E:
    if not e["seed"]: continue
    names = list(e["seed"][0].keys())
    M.append('            migrationBuilder.InsertData(')
    M.append(f'                schema: "{SCHEMA}",')
    M.append(f'                table: "{e["table"]}",')
    M.append('                columns: new[] { ' + ", ".join(f'"{n}"' for n in names) + ' },')
    M.append('                values: new object[,]')
    M.append('                {')
    M.append(",\n".join('                    { ' + ", ".join(cs_value(r[n]) for n in names) + ' }' for r in e["seed"]))
    M.append('                });')
    M.append('')
for e in E:
    for cols_, uniq in all_indexes(e):
        M.append('            migrationBuilder.CreateIndex(')
        M.append(f'                name: "IX_{e["table"]}_{"_".join(cols_)}",')
        M.append(f'                schema: "{SCHEMA}",')
        M.append(f'                table: "{e["table"]}",')
        if len(cols_) == 1:
            M.append(f'                column: "{cols_[0]}"' + (",\n                unique: true);" if uniq else ");"))
        else:
            M.append('                columns: new[] { ' + ", ".join(f'"{c}"' for c in cols_) + ' }' + (",\n                unique: true);" if uniq else ");"))
        M.append('')
M[-1] = '        }'
M += ['', '        /// <inheritdoc />', '        protected override void Down(MigrationBuilder migrationBuilder)', '        {']
for e in reversed(E):
    M.append(f'            migrationBuilder.DropTable(\n                name: "{e["table"]}",\n                schema: "{SCHEMA}");')
    M.append('')
M[-1] = '        }'
M += ['    }', '}']
open(os.path.join(mig_dir, f"{MIG}.cs"), "w").write("\n".join(M) + "\n")
print("generated", len(E), "entities")

