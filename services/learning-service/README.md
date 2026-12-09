# learning-service (maxöğren)

ADR-004. The student side of the content: topic packages, access, study records, tests and scoring, progress,
assignments, notes. Content comes from the content service and the outcome tree from the curriculum service; neither is
copied here.

- Database: its own PostgreSQL, schema `learning` (`LEARNING_CONNECTION_STRING`).
- `--migrate-only` applies migrations and exits (the `learning-migrations` container).
- Health: `/health/live`, `/health/ready`.
- Gateway: `/api/learning/v1`, only where `Learning:Enabled` is true (development overlay `docker-compose.learning.yml`).

New migrations are generated in CI: push the branch to `scaffold/<name>` with `.github/ef-scaffold` naming the project
and the migration (see `.github/workflows/ef-scaffold.yml`).
