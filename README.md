# AutoMigration — Standalone SQL-First Database Migrator (.NET 10)

Standalone CLI & Dockerized database migration engine supporting **PostgreSQL** and **Oracle** with **SHA-256 immutability**, **Built-in Schema Drift Detection**, **SQLFluff linting**, **Destructive SQL Guard**, and **Jenkins DinD Trunk-Based CI/CD**.

---

## 1. Architecture Overview

- **Runtime**: `.NET 10` (`AutoMigration.Core` + `AutoMigration.Cli`)
- **Execution Engine**: DbUp (`dbup-postgresql` + `dbup-oracle`) with custom `schema_migration_history` journal (`SHA-256` checksums, `script_type`, `--target-version`)
- **Dual-Track Migrations**:
  - `migrations/postgres/` — New application track (PostgreSQL 17+)
  - `migrations/oracle/` — Legacy application track (Oracle 23 Free / Oracle DB)
- **Built-in Drift Engine**: Compares Target DB against a clean Ephemeral DB migrated from Git at the exact `V_current` version (zero paid-license dependencies).

---

## 2. SQL Naming Conventions & Rules

Only top-level `.sql` files inside `versioned/` and `repeatable/` are discovered. Stray `.sql` files in `migrations/<provider>/` fail validation immediately.

| Type                 | Folder          | Pattern                                     | Example                        | Execution Semantics                                                                                                                        |
| :------------------- | :-------------- | :------------------------------------------ | :----------------------------- | :----------------------------------------------------------------------------------------------------------------------------------------- |
| **Versioned**  | `versioned/`  | `^V(\d+(?:[._]\d+)*)__([a-z0-9_]+)\.sql$` | `V001__init_core_tables.sql` | Runs **once** in natural version order (`V2` < `V10`). **Immutable** after applied (modifying triggers checksum mismatch). |
| **Repeatable** | `repeatable/` | `^R__([a-z0-9_]+)\.sql$`                  | `R__01_views_summary.sql`    | Runs **after** versioned scripts in alphabetical order. Re-runs automatically whenever its normalized SHA-256 changes.               |

> **Checksum Normalization**: Line endings are normalized (`\r\n` → `\n`) and trailing whitespace is trimmed before hashing, ensuring identical SHA-256 checksums across Windows and Linux.

---

## 3. SQL Linting & Destructive SQL Guard

### 3.1. Destructive SQL Guard (`validate`)

`AutoMigration.Cli validate` enforces `lint/safety-rules.yml` by blocking high-risk statements unless explicitly approved in the script:

- `SAFETY001`: `DROP TABLE`
- `SAFETY002`: `TRUNCATE`
- `SAFETY003`: `ALTER TABLE ... DROP COLUMN` / `DROP (...)`
- `SAFETY004`: `DROP SCHEMA` / `DROP DATABASE`

To approve an intentional destructive change, add the ticket annotation anywhere in the SQL file:

```sql
-- @allow-destructive: JIRA-1234
DROP TABLE legacy_temp_audit;
```

### 3.2. SQLFluff Linting (via Docker)

Dialect-specific configurations live in `lint/.sqlfluff-postgres` and `lint/.sqlfluff-oracle`:

```powershell
# Lint PostgreSQL scripts
docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --config /work/lint/.sqlfluff-postgres /work/migrations/postgres

# Lint Oracle scripts (--ignore parsing avoids false failures on PL/SQL blocks and GENERATED AS IDENTITY)
docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --ignore parsing --config /work/lint/.sqlfluff-oracle /work/migrations/oracle
```

---

## 4. Running Locally

### 4.1. Start Local Databases

```powershell
docker compose -f docker-compose.local.yml up -d
```

### 4.2. CLI Commands

Connection strings can be passed via `--connection` (or `--target-connection` / `--ephemeral-connection`) or via environment variables (`AUTOMIGRATION_CONNECTION_STRING`, `AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING`, `AUTOMIGRATION_POSTGRES_CONNECTION_STRING`, `AUTOMIGRATION_ORACLE_CONNECTION_STRING`).

```powershell
# 1. Validate naming, ordering, and destructive SQL rules (no DB required)
dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/postgres
dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/oracle

# 2. Check migration status
dotnet run --project src/AutoMigration.Cli -- status `
  --provider postgres `
  --connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" `
  --scripts-path ./migrations/postgres

# 3. Apply pending migrations
dotnet run --project src/AutoMigration.Cli -- migrate `
  --provider postgres `
  --connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" `
  --scripts-path ./migrations/postgres `
  --applied-by "local-dev"

# 4. Run Drift Check against an Ephemeral DB
dotnet run --project src/AutoMigration.Cli -- drift-check `
  --provider postgres `
  --target-connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" `
  --ephemeral-connection "Host=localhost;Port=5439;Database=ephemeraldb;Username=appuser;Password=apppass" `
  --scripts-path ./migrations/postgres `
  --report-path ./drift-report.md
```

### 4.3. Automated Tests

```powershell
dotnet test AutoMigration.slnx -c Release
```

*(Integration tests use Testcontainers and require a running Docker daemon.)*

### 4.4. Build & Run via Docker

```powershell
docker build -t auto-migration:local .
docker run --rm auto-migration:local validate --scripts-path /app/migrations/postgres
docker run --rm auto-migration:local validate --scripts-path /app/migrations/oracle
```

---

## 5. Handling Schema Drift

`drift-check` exits with:

- **`0`**: `NO DRIFT` — Target DB matches Git at `V_current`. Safe to proceed with `migrate`.
- **`2`**: `DRIFT DETECTED` — Out-of-band manual changes were found. Deployment is blocked and `drift-report.md` is archived as a Jenkins artifact.
- **`1`**: Operational or connection error.

### Remediation Workflow when Drift is Detected

1. Download `drift-report-<env>-<provider>.md` from the Jenkins build artifacts.
2. Inspect each item (`MissingInTarget`, `ExtraInTarget`, `Modified`):
   - **Accidental manual change on Target DB**: Revert the manual change on the Target DB (or restore from backup) so it matches Git.
   - **Intentional hotfix applied directly on Target DB**: Capture the change into a new versioned migration script (`Vxxx__reconcile_<reason>.sql`) and apply/baseline appropriately so Git and Target DB converge.
3. Re-run the pipeline stage to verify `drift-check` returns `0`.

---

## 6. Jenkins CI/CD Pipeline (`Jenkinsfile` & `jenkins/`)

The pipeline implements a **Branch-per-Environment + Immutable Image** workflow on Docker-in-Docker (DinD) agents with dedicated, self-contained Jenkinsfiles per database provider:

| File | Scope | Deploy Branches |
| :--- | :--- | :--- |
| `Jenkinsfile` (root) | Automatic router — selects the matching file in `jenkins/` by `AUTOMIG_DB_PROVIDER` or branch name | Delegated to target file |
| `jenkins/Jenkinsfile.postgres` | **PostgreSQL only** (self-contained, can be used directly as Jenkins Script Path) | `dev`/`develop`, `staging`/`stage`, `uat`, `prod`/`production`/`main`/`master` |
| `jenkins/Jenkinsfile.oracle` | **Oracle only** (self-contained, can be used directly as Jenkins Script Path) | `dev`/`develop`, `staging`/`stage`, `uat`, `prod`/`production`/`main`/`master` |
| `jenkins/Jenkinsfile.all` | **Dual-track PostgreSQL + Oracle** (self-contained, default fallback) | `dev`/`develop`, `staging`/`stage`, `uat`, `prod`/`production`/`main`/`master` |

- **Pull Requests**: `SQLFluff Lint` → `Static Validate + Safety Guard` → `Ephemeral DB Dry-Run & Idempotency`.
- **Environment Branches (Branch-per-Environment)**: Build & push `<registry>/auto-migration:<git-sha>` (when `AUTOMIG_REGISTRY` is set), then deploy **only** to the environment matching the branch (`drift-check` archiving `drift-report-*.md`, followed by `migrate`):
  - `dev` / `develop` → **Dev** (automatic, no approval)
  - `staging` / `stage` → **Staging** (Manual Approval, 7-day timeout)
  - `uat` → **UAT** (Manual Approval, 7-day timeout)
  - `prod` / `production` / `main` / `master` → **Prod** (Manual Approval + `BACKUP_CONFIRMED` checkbox, 7-day timeout)
  - Providers whose `db-conn-<provider>-<env>` credential is not configured are automatically `[SKIP]`ped.

### Selecting a Database Track in Jenkins

You can choose the target database track in **either** of two ways:

1. **Keep Script Path = `Jenkinsfile` (Root Router)**:
   - Set Jenkins environment variable `AUTOMIG_DB_PROVIDER` to `postgres`, `oracle`, or `all` (highest priority), **or**
   - Use branch naming conventions: `postgres`, `postgres/*`, `pg/*`, `*-postgres` → `jenkins/Jenkinsfile.postgres`; `oracle`, `oracle/*`, `ora/*`, `*-oracle` → `jenkins/Jenkinsfile.oracle`; other branches (`main`, `master`) → `jenkins/Jenkinsfile.all`.
2. **Direct Script Path**: Point a Jenkins Pipeline / Multibranch job's **Script Path** directly to `jenkins/Jenkinsfile.postgres`, `jenkins/Jenkinsfile.oracle`, or `jenkins/Jenkinsfile.all`.

### Required Jenkins Credentials

Configure the following credentials in **Manage Jenkins → Credentials** before enabling the pipeline:

| Credential ID                | Jenkins Kind           | Description                                                        |
| :--------------------------- | :--------------------- | :----------------------------------------------------------------- |
| `docker-registry-creds`    | Username with password | Registry login for pushing `<registry>/auto-migration:<git-sha>` |
| `db-conn-postgres-dev`     | Secret text            | Target PostgreSQL connection string for **Dev**              |
| `db-conn-oracle-dev`       | Secret text            | Target Oracle connection string for **Dev**                  |
| `db-conn-postgres-staging` | Secret text            | Target PostgreSQL connection string for **Staging**          |
| `db-conn-oracle-staging`   | Secret text            | Target Oracle connection string for **Staging**              |
| `db-conn-postgres-uat`     | Secret text            | Target PostgreSQL connection string for **UAT**              |
| `db-conn-oracle-uat`       | Secret text            | Target Oracle connection string for **UAT**                  |
| `db-conn-postgres-prod`    | Secret text            | Target PostgreSQL connection string for **Prod**             |
| `db-conn-oracle-prod`      | Secret text            | Target Oracle connection string for **Prod**                 |

Optional Jenkins global/folder environment variables:

- `AUTOMIG_REGISTRY`: Container registry prefix (defaults to `registry.internal/platform`).
- `AUTOMIG_DB_PROVIDER`: Forces the root `Jenkinsfile` router to load a specific track (`postgres`, `oracle`, or `all`/`both`).
