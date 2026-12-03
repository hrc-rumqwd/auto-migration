# Implementation Plan: Standalone Database Migrator (.NET 10)

> **Trạng thái**: Đã chốt scope — Chia làm **3 Phase** có đầu ra (Output) và tiêu chí kiểm chứng (Exit Criteria) rõ ràng cho từng phase.

---

## 1. Tổng quan & Scope đã chốt

- **Nền tảng**: `.NET 10` (`global.json` ghim SDK `10.0.403`, `rollForward: latestFeature`), Standalone CLI + Docker containerization + Jenkins CI/CD.
- **Định hướng**: **SQL-First** gồm **Versioned SQL** (`V001__...sql`, chạy 1 lần, bất biến) và **Repeatable SQL** (`R__...sql`, View/SP/Function/Trigger, tự chạy lại khi nội dung thay đổi).
- **DBMS hỗ trợ (Dual-Track)**:
  - `migrations/postgres/` — Dành cho phiên bản **mới** của ứng dụng (PostgreSQL).
  - `migrations/oracle/` — Dành cho phiên bản **cũ (legacy)** của ứng dụng (Oracle).
- **Execution Engine**: **DbUp (`dbup-postgresql` + `dbup-oracle`) + Custom Extended Journal** (`schema_migration_history` lưu SHA-256 checksum, `script_type`, hỗ trợ `--target-version`).
- **Drift Detection**: Built-in Schema Inspector & Diff Engine trong `.NET 10` (không phụ thuộc license trả phí cho Oracle), so sánh DB đích với DB ảo dựng sạch từ Git tại đúng phiên bản `V_current`.
- **Jenkins CI/CD**: Mô hình **Trunk-based** (build 1 immutable Docker image từ `main`, promote tuần tự `dev -> staging -> uat -> prod`), dùng **Docker-in-Docker (DinD)** để dựng DB ảo và **Jenkins Credentials** để cấp connection string.

```mermaid
flowchart LR
    P1["Phase 1: Core MVP\n(.NET 10 + DbUp + Extended Journal + Docker)"] --> P2["Phase 2: Drift Engine\n(PG & Oracle Inspector + Diff CLI)"]
    P2 --> P3["Phase 3: CI/CD & Lint\n(SQLFluff + Jenkinsfile DinD + Promote)"]
```

---

## 2. Lộ trình chi tiết 3 Phase

### Phase 1: Core MVP — Standalone Migrator Engine & Local Docker

**Mục tiêu**: Xác minh sớm khả năng chạy migration SQL-first ổn định trên **.NET 10** cho cả **PostgreSQL** và **Oracle** bằng **DbUp + Custom Extended Journal**, đóng gói được thành Docker image độc lập.

#### Deliverables (Các thành phần tạo ra)
- `global.json` & `AutoMigration.slnx` (`.NET 10` solution).
- `src/AutoMigration.Core/`:
  - `Models/MigrationScript.cs`: Chuẩn hóa metadata (`Version`, `Name`, `ScriptType`, `Sha256Checksum`, `Dialect`).
  - `Discovery/FileSystemScriptProvider.cs`: Quét và sắp xếp `versioned/V*` rồi đến `repeatable/R__*`, hỗ trợ filter `--target-version` và kiểm tra naming convention.
  - `Journal/ExtendedMigrationJournal.cs`: Bảng `schema_migration_history` cho PostgreSQL & Oracle; xác thực **SHA-256 immutability** cho `V*` và chỉ chạy lại `R__*` khi hash đổi.
  - `Execution/MigrationRunner.cs`: Chạy DbUp theo dialect (`Npgsql` transactional per-script cho PG; `Oracle.ManagedDataAccess.Core` hỗ trợ block `/` PL/SQL cho Oracle).
- `src/AutoMigration.Cli/`:
  - `Program.cs`: 3 lệnh cốt lõi: `validate`, `status`, `migrate` (nhận connection string qua CLI option hoặc biến môi trường).
- `migrations/postgres/` & `migrations/oracle/`:
  - Bộ script mẫu (`V001__init_core_tables.sql`, `V002__add_audit_columns.sql`, `R__01_views_summary.sql`, `R__02_routine_sample.sql`).
- `Dockerfile` (multi-stage `.NET 10`, đóng gói kèm thư mục `migrations/`) & `docker-compose.local.yml` (`postgres:17-alpine` + `gvenzl/oracle-free:23-slim-faststart`).
- `tests/AutoMigration.Tests/`: Unit tests (naming, sorting, checksum) + Integration tests (Testcontainers PostgreSQL & Oracle).

#### Output & Tiêu chí nghiệm thu (Exit Criteria)
Để xác nhận Phase 1 đạt chuẩn trước khi sang Phase 2, các lệnh sau phải chạy thành công 100%:
1. `dotnet build AutoMigration.slnx -c Release` -> Build sạch, 0 errors/warnings nghiêm trọng.
2. `dotnet test AutoMigration.slnx -c Release` -> Pass toàn bộ test case:
   - [ ] Fresh migrate (`V*` + `R*`) thành công trên cả PostgreSQL và Oracle.
   - [ ] Re-run lần 2 đạt idempotency (0 script chạy lại).
   - [ ] Sửa nội dung 1 file `R__*` -> chỉ file đó chạy lại và cập nhật checksum.
   - [ ] Sửa nội dung 1 file `V*` đã chạy -> migrator **chặn và báo lỗi checksum mismatch** (exit code != 0).
   - [ ] Chạy `--target-version V001` -> chỉ áp dụng đến đúng `V001` (tiền đề bắt buộc cho Drift Check ở Phase 2).
3. `docker build -t auto-migration:phase1 .` -> Build được Docker image độc lập và chạy lệnh `validate` / `migrate` vào DB trong `docker-compose.local.yml` thành công.

---

### Phase 2: Built-in Schema Drift Detection (PostgreSQL & Oracle)

**Mục tiêu**: Xây dựng năng lực phát hiện lệch cấu trúc (out-of-band manual changes) giữa DB môi trường thực tế và DB ảo dựng từ Git tại cùng phiên bản `V_current`, đảm bảo không bị báo lỗi giả (false positive).

#### Deliverables (Các thành phần tạo ra)
- `src/AutoMigration.Core/Drift/`:
  - `CanonicalSchemaSnapshot.cs`: Mô hình schema chuẩn hóa (Tables, Columns, DataTypes, Nullability, Defaults, Primary Keys, Foreign Keys, Unique Constraints, Indexes, Views, Routines/Triggers).
  - `ISchemaInspector.cs`
  - `PostgresSchemaInspector.cs`: Đọc metadata từ `pg_catalog` & `information_schema` (loại trừ bảng `schema_migration_history`).
  - `OracleSchemaInspector.cs`: Đọc metadata từ `USER_TABLES`, `USER_TAB_COLUMNS`, `USER_CONSTRAINTS`, `USER_CONS_COLUMNS`, `USER_INDEXES`, `USER_IND_COLUMNS`, `USER_VIEWS`, `USER_SOURCE`, `USER_TRIGGERS`.
  - `SchemaNormalizer.cs`: Bộ lọc chuẩn hóa (bỏ qua tên constraint tự sinh `SYS_C*` của Oracle, chuẩn hóa whitespace/casing thân View & Routine).
  - `SchemaDiffEngine.cs`: So sánh 2 `CanonicalSchemaSnapshot` -> xuất danh sách diff (`MISSING_IN_TARGET`, `EXTRA_IN_TARGET`, `MODIFIED`) dưới dạng Console table + JSON/Markdown report.
- `src/AutoMigration.Cli/`:
  - Bổ sung lệnh `drift-check --provider postgres|oracle --target-connection ... --ephemeral-connection ... --scripts-path ... [--report-path ...]`:
    1. Đọc `V_current` từ target DB.
    2. Migrate ephemeral DB đến đúng `V_current`.
    3. So sánh schema 2 DB -> trả về exit code `0` nếu khớp, exit code `2` nếu phát hiện drift.
- `tests/AutoMigration.Tests/Drift/`: Integration tests kiểm thử drift trên cả PostgreSQL và Oracle.

#### Output & Tiêu chí nghiệm thu (Exit Criteria)
1. **Zero False Positives**: Dựng 2 DB giống nhau (1 target, 1 ephemeral) cùng chạy bộ script mẫu -> `drift-check` trả về exit code `0` (`NO DRIFT DETECTED`) cho cả PostgreSQL và Oracle.
2. **True Positive Detection**:
   - [ ] Chạy tay `ALTER TABLE ... ADD COLUMN rogue_col ...` trên target DB -> `drift-check` trả về exit code `2` và chỉ rõ `EXTRA_IN_TARGET` tại đúng bảng/cột.
   - [ ] Chạy tay `DROP INDEX` hoặc sửa 1 View trên target DB -> `drift-check` phát hiện chính xác `MISSING_IN_TARGET` / `MODIFIED`.
   - [ ] Khi target DB đang ở `V001` còn repo đã có `V002` -> `drift-check` tự động dựng ephemeral DB dừng ở `V001` và xác nhận không báo lệch sai do `V002`.
3. Xuất được file báo cáo `drift-report.md` / `drift-report.json` để Jenkins lưu làm build artifact.

---

### Phase 3: SQL Linting, Safety Gates & Jenkins CI/CD Pipeline

**Mục tiêu**: Hoàn thiện toàn bộ luồng tự động hóa kiểm soát chất lượng và triển khai Trunk-based trên Jenkins với Docker-in-Docker và Jenkins Credentials.

#### Deliverables (Các thành phần tạo ra)
- `lint/`:
  - `.sqlfluff-postgres` & `.sqlfluff-oracle`: Ruleset lint cú pháp riêng cho 2 dialect.
  - `safety-rules.yml` (hoặc tích hợp vào lệnh `automigrate validate`): Chặn/cảnh báo các lệnh nguy hiểm (`DROP TABLE`, `TRUNCATE`, `DROP COLUMN`) nếu thiếu annotation duyệt tường minh (VD: `-- @allow-destructive: ticket-123`).
- `Jenkinsfile` (Declarative Pipeline cho DinD):
  - **PR Validation Stages**:
    1. `SQL Lint & Static Validate` (SQLFluff PG + Oracle + `automigrate validate`).
    2. `Ephemeral DB Dry-Run & Idempotency` (chạy song song container `postgres:17-alpine` và `gvenzl/oracle-free:23-slim-faststart` -> migrate sạch -> chạy lại kiểm tra idempotency).
  - **Main Branch Build & Promote Stages**:
    1. `Build & Push Immutable Image` (`<registry>/auto-migration:<git-sha>`).
    2. `Deploy Dev` (Auto): Inject `db-conn-postgres-dev` & `db-conn-oracle-dev` từ Jenkins Credentials -> `drift-check` -> `migrate`.
    3. `Deploy Staging` (Auto/Optional Gate): Inject credentials staging -> `drift-check` -> `migrate`.
    4. `Deploy UAT` (`input` Manual Approval): Inject credentials UAT -> `drift-check` -> `migrate`.
    5. `Deploy Prod` (`input` Manual Approval + Backup confirmation checkbox): Inject credentials Prod -> `drift-check` -> `migrate`.
  - Archive `drift-report.md` làm Jenkins artifact ở mỗi bước deploy (đặc biệt khi fail drift để dev dễ điều tra).
- `README.md`: Hướng dẫn chạy local, quy ước đặt tên SQL, cách xử lý khi gặp Drift, và bảng danh sách Jenkins Credentials cần khai báo.

#### Output & Tiêu chí nghiệm thu (Exit Criteria)
1. **Lint Gate hoạt động**: Chạy SQLFluff (via Docker) trên `migrations/postgres` và `migrations/oracle` -> 0 lỗi; thử đưa 1 file SQL sai cú pháp hoặc có `DROP TABLE` không có annotation -> `validate`/lint fail đúng kỳ vọng.
2. **End-to-End Local Simulation**: Chạy mô phỏng đầy đủ chuỗi bước của Jenkins ngay trên máy local bằng Docker (build image -> chạy `validate` -> chạy `drift-check` -> chạy `migrate` cho cả Postgres và Oracle) thành công 100%.
3. **Sẵn sàng onboard Jenkins**: `Jenkinsfile` rõ ràng, không hardcode secret, liệt kê đầy đủ Credential IDs trong `README.md` để cấu hình lên Jenkins server là chạy được ngay.
