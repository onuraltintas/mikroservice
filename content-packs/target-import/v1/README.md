# target-import/v1

ADR-003 B2: the target catalog (university programmes, LGS schools) and the yearly score models move from Koçluk to the
curriculum service with the same ids.

1. On the Koçluk database, read-only:
   `PGOPTIONS='-c default_transaction_read_only=on' psql -X -qAt -v ON_ERROR_STOP=1 -d coaching_db -f export.sql > targets.json`
2. On the curriculum database (after the `Targets` migration):
   `psql -X -v ON_ERROR_STOP=1 -d curriculum -f import.sql < targets.json`

The import is one transaction: it inserts new rows, updates rows that differ, never deletes, and keeps nothing unless every
exported row ends up in the curriculum database unchanged. Running it again with the same file changes nothing.

Rehearsal: `CURRICULUM_IMPORT_TEST_DATABASE_URL=postgres://… node --test tests/E2E/target-import.postgres.test.mjs`.
