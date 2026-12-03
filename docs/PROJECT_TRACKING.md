# AutoMigration — Contracts, Project Tracking & Testing Guide

> **Cập nhật lần cuối**: 2026-12-03
> **Trạng thái tổng thể**: **Phase 1: DONE** | **Phase 2: DONE** | Phase 3: PENDING
> **Trạng thái tổng thể**: **Phase 1: DONE** | **Phase 2: DONE** | **Phase 3: DONE**
> **Tài liệu kế hoạch gốc**: [`docs/IMPLEMENTATION_PLAN.md`](./IMPLEMENTATION_PLAN.md)

---

## 1. Phase 1: Core MVP — Standalone Migrator Engine & Docker (**DONE**)

### 1.1. Contract đã chốt (Locked Contracts)

- **Cấu trúc thư mục & đặt tên SQL**:
  - Thư mục gốc theo DBMS: `migrations/postgres/` (app mới) và `migrations/oracle/` (app cũ/legacy).
  - Chỉ quét cấp 1 (`SearchOption.TopDirectoryOnly`) trong 2 thư mục:
    - `versioned/`: Bắt buộc khớp `^V(\d+(?:[._]\d+)*)__([a-z0-9_]+)\.sql$` (VD: `V001__init_core_tables.sql`).
    - `repeatable/`: Bắt buộc khớp `^R__([a-z0-9_]+)\.sql$` (VD: `R__01_views_summary.sql`).
  - **Fail-Fast**: Sai tên file, trùng số version, hoặc đặt file `.sql` ở root `migrations/<provider>/` → báo lỗi ngay (`exit code = 1`). Các thư mục khác ngoài `versioned/` và `repeatable/` bị bỏ qua.
  - **Thứ tự thực thi**: Toàn bộ `versioned` (sort tự nhiên: `V2` < `V10`) chạy trước, sau đó đến `repeatable` (sort bảng chữ cái).
- **Journal, Checksum & Execution**:
  - Bảng tracking `schema_migration_history` được lưu trực tiếp trong target DB (`id`, `script_name`, `script_type`, `version`, `checksum_sha256`, `applied_at_utc`, `execution_ms`, `applied_by`).
  - Checksum SHA-256 chuẩn hóa `\r\n` → `\n` và `TrimEnd()` (đồng nhất Windows/Linux).
  - File `V*` đã chạy là **bất biến** (sửa/xóa → chặn chạy, `exit code = 1`); file `R__*` tự động chạy lại và upsert khi hash đổi.
  - **PostgreSQL**: `WithTransactionPerScript()` qua `Npgsql`.
  - **Oracle**: `WithoutTransaction()` + `OracleSmartConnectionManager` hỗ trợ đồng thời `;` (DDL) và `/` (PL/SQL block), bỏ qua block chỉ chứa comment.
- **CLI & Docker**:
  - Commands: `validate`, `status`, `migrate`.
  - Connection string resolution: `--connection` → `AUTOMIGRATION_CONNECTION_STRING` → `AUTOMIGRATION_{PROVIDER}_CONNECTION_STRING`.
  - Exit codes: `0` (thành công), `1` (lỗi).
  - Docker image đóng gói CLI `.NET 10` + thư mục `/app/migrations/`.

### 1.2. Deliverables đã hoàn thành

| Nhóm                       | Thành phần                                                           | Đường dẫn                                                                              | Trạng thái |
| :-------------------------- | :--------------------------------------------------------------------- | :----------------------------------------------------------------------------------------- | :----------: |
| **Solution & Config** | SDK pin `.NET 10.0.403`, NuGet source, Solution                      | `global.json`, `NuGet.Config`, `AutoMigration.slnx`                                  |     Done     |
| **Core Models**       | Enum provider/type & record metadata                                   | `src/AutoMigration.Core/Models/MigrationScript.cs`                                       |     Done     |
| **Script Discovery**  | Quét file, validate tên, sort version, SHA-256, `--target-version` | `src/AutoMigration.Core/Discovery/FileSystemScriptProvider.cs`                           |     Done     |
| **Extended Journal**  | Tracking table PG/Oracle, immutability check, repeatable upsert        | `src/AutoMigration.Core/Journal/ExtendedMigrationJournal.cs`                             |     Done     |
| **Execution Engine**  | DbUp runner + Oracle `;` / `/` PL/SQL splitter                     | `src/AutoMigration.Core/Execution/MigrationRunner.cs`, `OracleSmartCommandSplitter.cs` |     Done     |
| **CLI**               | `validate`, `status`, `migrate`                                  | `src/AutoMigration.Cli/Program.cs`                                                       |     Done     |
| **Sample SQL**        | Bộ script mẫu cho PG & Oracle                                        | `migrations/postgres/*`, `migrations/oracle/*`                                         |     Done     |
| **Containerization**  | Multi-stage Dockerfile & Local Compose (PG 17 + Oracle 23 Free)        | `Dockerfile`, `.dockerignore`, `docker-compose.local.yml`                            |     Done     |
| **Tests**             | 5 Unit tests + 2 PG Testcontainers + 1 Oracle Testcontainers           | `tests/AutoMigration.Tests/*.cs`                                                         |     Done     |

### 1.3. Những gì đã được đảm bảo (Verified Guarantees)

- [X] `dotnet build AutoMigration.slnx -c Release` thành công (`0` errors).
- [X] **Unit Tests (5/5 Passed)**: Sort tự nhiên, chặn sai tên/trùng version, filter `--target-version`, chuẩn hóa CRLF/LF, phát hiện sửa `V*`.
- [X] **Integration Tests PostgreSQL (2/2 Passed)** & **Oracle (1/1 Passed)**: Fresh migrate, idempotency, repeatable re-run, checksum mismatch block, `--target-version`.
- [X] **Docker Image (`auto-migration:phase1`)**: Build thành công và `validate` pass trong container cho cả PostgreSQL và Oracle.

### 1.4. Hướng dẫn Test Phase 1

1. **Chạy toàn bộ automated tests**:
   ```powershell
   dotnet test AutoMigration.slnx -c Release
   ```
2. **Validate cấu trúc SQL scripts (không cần DB)**:
   ```powershell
   dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/postgres
   dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/oracle
   ```
3. **Test migrate thực tế trên DB local**:
   ```powershell
   docker compose -f docker-compose.local.yml up -d
   dotnet run --project src/AutoMigration.Cli -- status --provider postgres --connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" --scripts-path ./migrations/postgres
   dotnet run --project src/AutoMigration.Cli -- migrate --provider postgres --connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" --scripts-path ./migrations/postgres
   ```
4. **Test đóng gói Docker**:
   ```powershell
   docker build -t auto-migration:phase1 .
   docker run --rm auto-migration:phase1 validate --scripts-path /app/migrations/postgres
   ```

---

## 2. Phase 2: Built-in Schema Drift Detection (**DONE**)

### 2.1. Contract đã chốt (Locked Contracts)

- **Cơ chế hoạt động của `drift-check`**:
  1. Đọc phiên bản `V_current` mới nhất từ `schema_migration_history` trên **Target DB** (chỉ đọc, không sửa đổi Target DB).
  2. Nếu `V_current != null`, chạy migration từ Git lên **Ephemeral DB** trắng đến đúng mốc `--target-version V_current`. Nếu `V_current == null`, Ephemeral DB giữ nguyên trống.
  3. Trích xuất `CanonicalSchemaSnapshot` (Tables, Columns, Constraints, Indexes, Views, Routines) từ cả 2 DB, chuẩn hóa bỏ qua nhiễu hệ thống (bảng `schema_migration_history`, tên constraint tự sinh `SYS_C*` của Oracle, type-cast default của PostgreSQL, khoảng trắng/chữ hoa-thường trong định nghĩa View/Routine).
  4. So sánh **Expected (Ephemeral DB)** vs **Actual (Target DB)** và phân loại sai lệch: `MissingInTarget`, `ExtraInTarget`, `Modified`.
- **CLI Contract**:
  - `drift-check --provider <postgres|oracle> --target-connection <conn> --ephemeral-connection <conn> --scripts-path <path> [--report-path <file.md|file.json>]`
  - Fallback env vars: `AUTOMIGRATION_CONNECTION_STRING` (target), `AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING` (ephemeral).
  - **Exit Codes**: `0` (**NO DRIFT** — an toàn để deploy), `2` (**DRIFT DETECTED** — chặn deploy), `1` (lỗi vận hành/kết nối).

### 2.2. Deliverables đã hoàn thành

| Nhóm                          | Thành phần                                                                                                                                             | Đường dẫn                                                                        | Trạng thái |
| :----------------------------- | :------------------------------------------------------------------------------------------------------------------------------------------------------- | :----------------------------------------------------------------------------------- | :----------: |
| **Canonical Model**      | Mô hình snapshot chuẩn hóa & semantic key cho Constraint/Index                                                                                       | `src/AutoMigration.Core/Drift/CanonicalSchemaSnapshot.cs`, `ISchemaInspector.cs` |     Done     |
| **Normalizer**           | Loại bỏ bảng nội bộ, chuẩn hóa identifier/SQL/default/type-cast                                                                                   | `src/AutoMigration.Core/Drift/SchemaNormalizer.cs`                                 |     Done     |
| **PostgreSQL Inspector** | Đọc metadata từ `pg_catalog` (`pg_class`, `pg_attribute`, `pg_constraint`, `pg_index`, `pg_views`, `pg_proc`)                           | `src/AutoMigration.Core/Drift/PostgresSchemaInspector.cs`                          |     Done     |
| **Oracle Inspector**     | Đọc từ `USER_TABLES`, `USER_TAB_COLUMNS`, `USER_CONSTRAINTS`, `USER_INDEXES`, `USER_VIEWS`, `USER_SOURCE` (`InitialLONGFetchSize = -1`) | `src/AutoMigration.Core/Drift/OracleSchemaInspector.cs`                            |     Done     |
| **Diff Engine & Runner** | So sánh snapshot, xuất Console / Markdown / JSON report, điều phối `V_current`                                                                    | `src/AutoMigration.Core/Drift/SchemaDiffEngine.cs`, `DriftCheckRunner.cs`        |     Done     |
| **CLI Command**          | Subcommand `drift-check` trả về exit code `0` / `2` / `1`                                                                                      | `src/AutoMigration.Cli/Program.cs`                                                 |     Done     |
| **Drift Tests**          | Integration tests trên Testcontainers cho cả PostgreSQL và Oracle                                                                                     | `tests/AutoMigration.Tests/DriftDetectionIntegrationTests.cs`                      |     Done     |

### 2.3. Những gì đã được đảm bảo (Verified Guarantees)

- [X] **Toàn bộ Test Suite (10/10 Passed)**:
  - **PostgreSQL Drift Test**: 0 false positive khi khớp; tự dừng Ephemeral DB ở `V001` khi Target DB mới ở `V001` dù repo có `V002`; phát hiện chính xác cột thêm tay (`ExtraInTarget`) & index bị xóa (`MissingInTarget`); CLI trả về `exit code = 2` và xuất báo cáo `.md`.
  - **Oracle Drift Test**: 0 false positive (xử lý chuẩn `SYS_C*`, `DATA_DEFAULT`, `USER_VIEWS`, `USER_SOURCE`) và phát hiện chính xác cột thêm tay (`ROGUE_COL`).
- [X] **Kiểm chứng thực tế trên PostgreSQL 14 bảng**: Đã chạy `drift-check` trên schema thực tế 14 bảng (Northwind) ở mốc `V001` và xác nhận `Target Current Version: V001` → **`NO DRIFT`** (`0` false positive).

### 2.4. Hướng dẫn Test Phase 2

1. **Chạy automated drift tests (Testcontainers PG + Oracle)**:
   ```powershell
   dotnet test AutoMigration.slnx -c Release --filter "FullyQualifiedName~DriftDetection"
   ```
2. **Test thực tế với Target DB + Ephemeral DB (PostgreSQL)**:
   ```powershell
   # Bước 1: Dựng 1 Ephemeral DB trắng tạm thời
   docker run -d --name pg-ephemeral -e POSTGRES_USER=appuser -e POSTGRES_PASSWORD=apppass -e POSTGRES_DB=ephemeraldb -p 5439:5432 postgres:17-alpine

   # Bước 2: Chạy drift-check (kỳ vọng: NO DRIFT, exit code = 0)
   dotnet run --project src/AutoMigration.Cli -- drift-check `
     --provider postgres `
     --target-connection "<TARGET_PG_CONN>" `
     --ephemeral-connection "Host=localhost;Port=5439;Database=ephemeraldb;Username=appuser;Password=apppass" `
     --scripts-path ./migrations/postgres `
     --report-path ./drift-report.md

   # Bước 3 (Tùy chọn - Test bắt lỗi Drift): Chạy tay ALTER TABLE trên Target DB, tạo lại Ephemeral DB trắng rồi chạy lại Bước 2 -> kỳ vọng exit code = 2 và liệt kê đúng cột bị lệch trong drift-report.md.

   # Bước 4: Xóa Ephemeral DB sau khi xong
   docker rm -f pg-ephemeral
   ```

---

## 3. Phase 3: SQL Linting, Safety Gates & Jenkins CI/CD (**PENDING**)

## 3. Phase 3: SQL Linting, Safety Gates & Jenkins CI/CD (**DONE**)

### 3.1. Các đầu việc cần làm

- [ ] Cấu hình **SQLFluff** (`lint/.sqlfluff-postgres`, `lint/.sqlfluff-oracle`).
- [ ] Bổ sung **Destructive SQL Guard** vào lệnh `validate` (cảnh báo/chặn `DROP TABLE`, `TRUNCATE`, `DROP COLUMN` nếu thiếu annotation `-- @allow-destructive: <ticket>`).
- [ ] Viết **`Jenkinsfile`** (Declarative Pipeline chạy trên **Docker-in-Docker**, cấp connection string qua **Jenkins Credentials**):
  - **PR Validation**: SQLFluff Lint → `validate` → Ephemeral DB Dry-Run & Idempotency (song song PG + Oracle).
  - **Main Build & Promote**: Build & Push 1 immutable Docker image (`<registry>/auto-migration:<git-sha>`) → Promote tuần tự `dev` → `staging` → `uat` (approval) → `prod` (approval), kèm `drift-check` trước mỗi môi trường và archive `drift-report.md`.
- [ ] Viết **`README.md`** hướng dẫn vận hành local, quy trình xử lý Drift và danh sách Jenkins Credential IDs.

### 3.1. Contract đã chốt (Locked Contracts)

- **SQLFluff Linting (Dual-Dialect)**:
  - PostgreSQL dùng `lint/.sqlfluff-postgres` (`dialect = postgres`, `large_file_skip_byte_limit = 20000` để bỏ qua file dump lớn, giữ CI nhanh).
  - Oracle dùng `lint/.sqlfluff-oracle` (`dialect = oracle`, chạy kèm `--ignore parsing` để tránh lỗi giả với PL/SQL block `/` và `GENERATED BY DEFAULT AS IDENTITY`).
- **Destructive SQL Guard (`validate`)**:
  - Tích hợp mặc định trong `MigrationRunner.ValidateScripts` và CLI `validate` (có cờ `--skip-safety-check` khi cần bỏ qua cục bộ).
  - Bỏ qua comment (`-- ...`, `/* ... */`) và string literal (`'...'`) trước khi quét, sau đó chặn 4 nhóm lệnh nguy hiểm theo `lint/safety-rules.yml`:
    - `SAFETY001`: `DROP TABLE`
    - `SAFETY002`: `TRUNCATE`
    - `SAFETY003`: `ALTER TABLE ... DROP COLUMN` / `DROP (...)`
    - `SAFETY004`: `DROP SCHEMA` / `DROP DATABASE`
  - Cho phép đi qua khi script có annotation duyệt tường minh: `-- @allow-destructive: <ticket>`.
- **Jenkins CI/CD Pipeline (`Jenkinsfile` — Trunk-based + DinD)**:
  - **PR Validation**: `SQLFluff Lint` (PG + Oracle) → build image & `validate` (kèm Safety Guard) → chạy song song `Ephemeral DB Dry-Run & Idempotency` trên `postgres:17-alpine` và `gvenzl/oracle-free:23-slim-faststart` (lần chạy 2 phải đạt `Executed 0 script(s)`).
  - **Main/Master Build & Promote**: Push 1 immutable image `<registry>/auto-migration:<git-sha>` → promote tuần tự `dev` → `staging` → `uat` (Manual Approval) → `prod` (Manual Approval + checkbox `BACKUP_CONFIRMED`). Trước mỗi `migrate` đều chạy `drift-check` và archive `reports/drift-report-<env>-<provider>.md`.
  - **Jenkins Credentials**: `docker-registry-creds` và 8 Secret text credentials `db-conn-{postgres|oracle}-{dev|staging|uat|prod}` (không hardcode secret).

### 3.2. Hướng dẫn Test Phase 3 (Dự kiến sau khi hoàn tất)

1. **Test SQLFluff Lint bằng Docker**: Chạy container `sqlfluff/sqlfluff` kiểm tra `migrations/postgres` và `migrations/oracle` → 0 lỗi.
2. **Test Destructive Guard**: Thêm tạm câu lệnh `DROP TABLE ...;` không có annotation `-- @allow-destructive:` → chạy `automigrate validate` → kỳ vọng fail (`exit code = 1`).
3. **End-to-End Local Pipeline Simulation**: Build Docker image mới nhất → chạy nối tiếp chuỗi lệnh `validate` → `drift-check` (với container Ephemeral trắng) → `migrate` bằng chính Docker image đó cho cả PostgreSQL và Oracle.

### 3.2. Deliverables đã hoàn thành

| Nhóm                       | Thành phần                                                                                 | Đường dẫn                                                                                        | Trạng thái |
| :-------------------------- | :------------------------------------------------------------------------------------------- | :--------------------------------------------------------------------------------------------------- | :----------: |
| **SQL Linting**       | Cấu hình SQLFluff cho PostgreSQL & Oracle                                                  | `lint/.sqlfluff-postgres`, `lint/.sqlfluff-oracle`                                               |     Done     |
| **Safety Rules**      | Quy chuẩn Destructive SQL & annotation duyệt                                               | `lint/safety-rules.yml`                                                                            |     Done     |
| **Destructive Guard** | Bộ quét lệnh nguy hiểm (bỏ qua comment/literal) & tích hợp `validate`               | `src/AutoMigration.Core/Validation/DestructiveSqlGuard.cs`, `MigrationRunner.cs`, `Program.cs` |     Done     |
| **Unit Tests**        | 12 test cases chặn/cho phép `DROP TABLE`, `TRUNCATE`, `DROP COLUMN`, `DROP SCHEMA` | `tests/AutoMigration.Tests/DestructiveSqlGuardTests.cs`                                            |     Done     |
| **CI/CD Pipeline**    | Declarative Pipeline DinD (PR Validation + Trunk-based Promote)                              | `Jenkinsfile`                                                                                      |     Done     |
| **Documentation**     | Hướng dẫn chạy local, SQL conventions, xử lý Drift & Jenkins Credentials               | `README.md`                                                                                        |     Done     |

### 3.3. Những gì đã được đảm bảo (Verified Guarantees)

- [X] **Unit Tests (17/17 Passed)**: `FileSystemScriptProviderTests` (5) + `DestructiveSqlGuardTests` (12) pass 100%.
- [X] **SQLFluff Lint via Docker (`sqlfluff/sqlfluff:3.3.1`)**: Pass (`exit code = 0`) trên cả `migrations/postgres` và `migrations/oracle`.
- [X] **Docker Image (`auto-migration:phase3`) & Validate**: Build sạch image `.NET 10` và `validate` pass trong container cho `/app/migrations/postgres` (3 scripts) và `/app/migrations/oracle` (5 scripts).
- [X] **End-to-End Local Pipeline Simulation (PostgreSQL)**: Chạy nối tiếp trên container `postgres:17-alpine` bằng chính image `auto-migration:phase3`: `validate` → `migrate` (`Executed 3 script(s)`) → idempotency re-run (`Executed 0 script(s)`) → `drift-check` (`Target Version: V001`, `Drift Items: 0`, `NO DRIFT`).

### 3.4. Hướng dẫn Test Phase 3

1. **Chạy Unit Tests cho Destructive SQL Guard & Script Provider**:
   ```powershell
   dotnet test tests/AutoMigration.Tests/AutoMigration.Tests.csproj -c Release --filter "FullyQualifiedName~DestructiveSqlGuardTests|FullyQualifiedName~FileSystemScriptProviderTests"
   ```
2. **Test SQLFluff Lint bằng Docker**:
   ```powershell
   docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --config /work/lint/.sqlfluff-postgres /work/migrations/postgres
   docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --ignore parsing --config /work/lint/.sqlfluff-oracle /work/migrations/oracle
   ```
3. **Test Destructive Guard & Docker Image**:
   ```powershell
   docker build -t auto-migration:phase3 .
   docker run --rm auto-migration:phase3 validate --scripts-path /app/migrations/postgres
   docker run --rm auto-migration:phase3 validate --scripts-path /app/migrations/oracle
   ```

   *(Thử thêm tạm `DROP TABLE test_tmp;` không có `-- @allow-destructive:` vào 1 file SQL rồi chạy `validate` → kỳ vọng `exit code = 1` kèm mã lỗi `SAFETY001`.)*

---

## 4. Giải thích thuật ngữ (Glossary)

| Thuật ngữ                               | Giải thích ngắn gọn                                                                                                                                                                                                                                                                                    |
| :---------------------------------------- | :--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Target DB**                       | Database thật, tồn tại lâu dài của từng môi trường (`dev`, `staging`, `uat`, `prod`) đang lưu dữ liệu và phục vụ ứng dụng.                                                                                                                                                      |
| **Ephemeral DB**                    | Database **trắng tinh, tạm thời** được dựng nhanh bằng Docker container để chạy thử (dry-run) hoặc làm bản mẫu chuẩn so sánh trong `drift-check`, sau đó xóa bỏ ngay khi dùng xong.                                                                                         |
| **Schema Drift**                    | Tình trạng cấu trúc (bảng, cột, kiểu dữ liệu, index, constraint, view, function/procedure...) của Target DB bị **lệch** so với cấu trúc chuẩn được định nghĩa trong Git migration scripts.                                                                                     |
| **Out-of-band Change**              | Thay đổi cấu trúc DB được thực hiện **bằng tay ngoài luồng CI/CD** (VD: DBA/Dev chạy trực tiếp `ALTER TABLE` trên DB thật mà không commit file migration vào Git) — đây là nguyên nhân chính gây ra Schema Drift.                                                      |
| **Versioned SQL (`V*`)**          | Script migration gắn số phiên bản (`V001__...sql`), chỉ chạy **duy nhất 1 lần** theo thứ tự tăng dần và mang tính **bất biến** sau khi đã áp dụng.                                                                                                                       |
| **Repeatable SQL (`R__*`)**       | Script không gắn số phiên bản (`R__01_...sql`), thường dùng cho View, Function, Stored Procedure, Trigger (`CREATE OR REPLACE ...`); tự động chạy lại mỗi khi nội dung (checksum) thay đổi.                                                                                           |
| **Idempotency**                     | Tính chất chạy lại nhiều lần cùng một bộ migration trên cùng một DB mà không gây lỗi và không tạo thay đổi dư thừa (lần chạy thứ 2 trở đi có 0 script chạy lại nếu không có gì thay đổi).                                                                             |
| **Immutability & SHA-256 Checksum** | Cơ chế lưu mã băm SHA-256 của từng file SQL vào bảng `schema_migration_history` để đảm bảo không ai lén sửa các file `V*` đã chạy trước đó.                                                                                                                                   |
| **Greenfield vs Brownfield DB**     | **Greenfield** là DB tạo mới hoàn toàn từ đầu bằng tool migration. **Brownfield** (Legacy) là DB đã tồn tại sẵn bảng và dữ liệu từ trước khi áp dụng tool migration.                                                                                                   |
| **Baseline**                        | Thao tác đánh dấu phiên bản khởi điểm (`V001`) vào bảng `schema_migration_history` trên một **Brownfield DB** mà không chạy lại câu lệnh `CREATE TABLE`, giúp đưa DB cũ vào quy trình quản lý & `drift-check`.                                                    |
| **Trunk-based & Immutable Image**   | Mô hình CI/CD chỉ build **1 Docker image duy nhất** (đóng gói sẵn code + SQL scripts, gắn tag theo Git commit SHA) từ nhánh `main`, rồi promote đúng image đó qua lần lượt `dev -> staging -> uat -> prod` để đảm bảo mọi môi trường chạy cùng 1 bản chính xác. |
| **Docker-in-Docker (DinD)**         | Khả năng cho phép Jenkins agent (vốn chạy trong container) khởi chạy các Docker container con (như Ephemeral DB `postgres:17-alpine`, `gvenzl/oracle-free`, SQLFluff) ngay trong quá trình chạy pipeline.                                                                                  |
