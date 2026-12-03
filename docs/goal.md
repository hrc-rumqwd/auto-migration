# Kế hoạch Kiến trúc & Triển khai: Standalone Database Migrator (.NET 10)

## Mục tiêu (Goal Description)
Xây dựng một **Standalone Database Migration Project** theo hướng **SQL-first** chạy trên **.NET 10**, đóng gói bằng **Docker** và tự động hóa qua **Jenkins CI/CD** (mô hình Trunk-based):
- **DBMS hỗ trợ**: **PostgreSQL** và **Oracle**.
- **Mô hình SQL scripts**: Kết hợp **Versioned SQL** (`V001__...sql`, chạy duy nhất 1 lần, bất biến) và **Repeatable SQL** (`R__...sql`, dành cho View, Stored Procedure, Function, Trigger — tự động chạy lại khi có thay đổi nội dung).
- **Kiểm soát chất lượng & an toàn trong CI/CD**:
  1. Kiểm tra tĩnh & lint SQL (cú pháp, naming convention, chặn sửa file đã chạy, cảnh báo lệnh nguy hiểm).
  2. Chạy thử toàn bộ migration trên **DB ảo (Ephemeral DB)** cho cả PostgreSQL và Oracle.
  3. **Kiểm tra Schema Drift**: So sánh cấu trúc thực tế của DB đích (`dev`/`staging`/`uat`/`prod`) với DB ảo được dựng sạch từ Git tại cùng phiên bản đã áp dụng để phát hiện mọi thay đổi thủ công ngoài luồng (out-of-band hotfix).
  4. Đóng gói 1 **immutable Docker image** duy nhất từ nhánh `main` và promote tuần tự `dev` -> `staging` -> `uat` -> `prod` (kèm approval gate).

---

## User Review Required

> [!IMPORTANT]
> **Quyết định chọn thư viện cốt lõi: DbUp (mở rộng Custom Journal) so với Grate / Evolve / FluentMigrator**
>
> Vì dự án cần hỗ trợ đồng thời **PostgreSQL và Oracle** trên **.NET 10**, đồng thời yêu cầu **Versioned + Repeatable + Checksum + Schema Drift Detection**, đề xuất kiến trúc chọn **DbUp (`dbup-postgresql` + `dbup-oracle`) làm execution engine**, kết hợp viết một lớp mỏng (~200 dòng C#) cho:
> 1. **Extended Journal (`schema_migration_history`)**: Lưu `script_type` (`Versioned` / `Repeatable`), `checksum_sha256`, `execution_ms`, `applied_by` — giúp phát hiện ngay nếu ai đó sửa file `V*` cũ và tự động chạy lại file `R__*` khi hash đổi.
> 2. **Built-in Schema Drift Detector**: Tự đọc metadata trực tiếp từ `pg_catalog`/`information_schema` (PostgreSQL) và `USER_*` Data Dictionary (Oracle) để so sánh DB thật với DB ảo.
>
> **Lý do chọn hướng này**:
> - **Không tốn phí license**: Các công cụ thương mại như Flyway Teams / Liquibase Pro / Atlas Pro đều tính phí cho tính năng Oracle Drift Detection.
> - **100% Native .NET 10**: Không cần cài thêm JVM trong Docker image, ảnh gọn nhẹ, khởi động nhanh.
> - **Xử lý chuẩn đặc thù Oracle vs PostgreSQL**: Hỗ trợ phân tách lệnh PL/SQL (`/`), `CREATE OR REPLACE PACKAGE`, cũng như sự khác biệt lớn là **PostgreSQL hỗ trợ Transactional DDL** trong khi **Oracle tự động implicit COMMIT sau mỗi lệnh DDL**.
>
> *Nếu bạn ưu tiên ít code custom nhất cho phần chạy script và chấp nhận cấu trúc thư mục cố định (`up/`, `views/`, `sprocs/`, `functions/`), ta có thể thay DbUp bằng **Grate** — phần Drift Detector và CI/CD pipeline vẫn giữ nguyên.*

> [!WARNING]
> **Lưu ý về cơ chế Drift Detection trước khi Deploy**
> Để kiểm tra drift chính xác trước khi triển khai các migration mới lên môi trường `X` (VD: `uat`), pipeline **không** so sánh DB `uat` với bản migration *mới nhất* (vì bản mới chưa chạy lên `uat`), mà thực hiện theo trình tự:
> 1. Đọc phiên bản hiện tại `V_current` đã áp dụng trên DB đích (`uat`).
> 2. Dựng DB ảo (Ephemeral DB) và chạy migration từ đầu **đến đúng mốc `V_current`**.
> 3. So sánh schema của DB ảo (`V_current`) với DB thật (`uat`). Nếu có sai khác -> **Báo lỗi DRIFT và chặn deploy** để team xử lý đồng bộ trước.
> 4. Nếu không có drift -> Tiến hành chạy tiếp các script mới (`> V_current` và `R__*` thay đổi) lên DB thật.

---

## Kiến trúc tổng thể & Luồng CI/CD

### Kiến trúc Standalone Migrator

```mermaid
flowchart LR
    CLI["AutoMigration.Cli (.NET 10)"] --> Validate["validate (Naming, Checksum, Syntax)"]
    CLI --> Migrate["migrate (Versioned + Repeatable)"]
    CLI --> Drift["drift-check (Target DB vs Ephemeral DB)"]
    CLI --> Status["status (Pending & Applied Scripts)"]

    Migrate --> PgEngine["DbUp PostgreSQL (Npgsql)"]
    Migrate --> OraEngine["DbUp Oracle (Oracle.ManagedDataAccess.Core)"]

    Drift --> PgIntro["PgSchemaInspector (pg_catalog)"]
    Drift --> OraIntro["OraSchemaInspector (USER_* views)"]

    PgEngine --> PG[(PostgreSQL)]
    OraEngine --> ORA[(Oracle DB)]
    PgIntro --> PG
    OraIntro --> ORA
```

### Luồng Jenkins CI/CD (Trunk-based)

```mermaid
flowchart TD
    PR["Pull Request / Commit to main"] --> Lint["1. Static Check & SQLFluff Lint (PG + Oracle)"]
    Lint --> DryRun["2. Ephemeral DB Dry-Run (postgres:17-alpine + gvenzl/oracle-free)"]
    DryRun --> Idem["3. Re-run Check (Idempotency cho Repeatable SQL)"]
    Idem --> BuildImg["4. Build & Push Immutable Docker Image (tag: git-sha)"]

    BuildImg --> DevDrift["5a. Drift Check (Dev vs Ephemeral@DevVersion)"]
    DevDrift --> DevDeploy["5b. Migrate Dev (Auto)"]

    DevDeploy --> StgDrift["6a. Drift Check (Staging vs Ephemeral@StgVersion)"]
    StgDrift --> StgDeploy["6b. Migrate Staging (Auto/Gate)"]

    StgDeploy --> UatApprove{"Manual Approval (UAT)"}
    UatApprove --> UatDrift["7a. Drift Check (UAT)"]
    UatDrift --> UatDeploy["7b. Migrate UAT"]

    UatDeploy --> ProdApprove{"Manual Approval (PROD) + Backup Verify"}
    ProdApprove --> ProdDrift["8a. Drift Check (PROD)"]
    ProdDrift --> ProdDeploy["8b. Migrate PROD"]
```

---

## Các quyết định kiến trúc đã chốt (Confirmed Scope)

- **PostgreSQL & Oracle (Dual-Track)**:
  - `migrations/postgres/`: Dành cho phiên bản mới của ứng dụng.
  - `migrations/oracle/`: Dành cho phiên bản cũ (legacy) của ứng dụng.
  - CLI và Jenkins pipeline hỗ trợ chạy độc lập hoặc song song cho cả 2 target (`postgres` / `oracle`) trên cùng 1 Docker image duy nhất.
- **Thư viện cốt lõi**: **DbUp (`dbup-postgresql` + `dbup-oracle`) + Custom Extended Journal** (hỗ trợ `V*` bất biến có SHA-256 checksum và `R__*` tự chạy lại khi hash thay đổi) + **Built-in Schema Drift Detector**.
- **Hạ tầng Jenkins CI/CD**: Hỗ trợ **Docker-in-Docker (DinD)** để dựng DB ảo (`postgres:17-alpine` và `gvenzl/oracle-free:23-slim-faststart`) ngay trong pipeline (cả bước dry-run PR và bước tạo baseline DB ảo cho drift-check).
- **Quản lý Secrets**: Toàn bộ connection string của từng môi trường (`dev`, `staging`, `uat`, `prod`) và từng DBMS (`postgres`, `oracle`) được quản lý và inject qua **Jenkins Credentials** (`withCredentials` -> biến môi trường, không lưu trong repo hay Docker image).

---

## Proposed Changes

Dưới đây là cấu trúc thư mục và các thành phần dự kiến sẽ được xây dựng trong workspace `c:\Workspace\sources\auto-migration` sau khi bạn duyệt kế hoạch.

### 1. Cấu trúc Solution & Cấu hình nền tảng

#### [NEW] `global.json`
Ghim phiên bản SDK `.NET 10` (`10.0.403`, `rollForward: latestFeature`) để đảm bảo build đồng nhất trên máy local (có cài nhiều bản SDK) và trên Jenkins/Docker.

#### [NEW] `AutoMigration.slnx`
Solution file chuẩn mới của .NET 10 gồm 3 project:
- `src/AutoMigration.Core`: Core abstractions, script discovery, checksum/journal, schema introspection & drift diff engine.
- `src/AutoMigration.Cli`: Console CLI (dùng `System.CommandLine`) đóng gói thành standalone binary / Docker entrypoint.
- `tests/AutoMigration.Tests`: Unit tests & Integration tests với `xUnit` + `Testcontainers.PostgreSql` + `Testcontainers.Oracle`.

---

### 2. Cấu trúc thư mục SQL Scripts (SQL-First)

#### [NEW] `migrations/`
Tổ chức rõ ràng theo target database/dialect để tách biệt hoàn toàn cú pháp PostgreSQL và Oracle:
```text
migrations/
├── postgres/
│   ├── versioned/
│   │   ├── V001__init_core_tables.sql
│   │   └── V002__add_audit_columns.sql
│   ├── repeatable/
│   │   ├── R__01_views_summary.sql
│   │   └── R__02_fn_calculate_metrics.sql
│   └── seed/                  # (Tùy chọn theo môi trường)
│       └── dev/
│           └── S001__dev_mock_data.sql
└── oracle/
    ├── versioned/
    │   ├── V001__init_core_tables.sql
    │   └── V002__add_audit_columns.sql
    ├── repeatable/
    │   ├── R__01_views_summary.sql
    │   └── R__02_pkg_metrics.sql
    └── seed/
        └── dev/
            └── S001__dev_mock_data.sql
```

**Quy ước đặt tên (Naming Convention — được enforce tự động trong CI)**:
- Versioned: `V{NNN}__{snake_case_description}.sql` (hoặc timestamp `V{YYYYMMDDHHmm}__{desc}.sql`).
- Repeatable: `R__{order}_{snake_case_description}.sql`.

---

### 3. Core Engine (`src/AutoMigration.Core`)

#### [NEW] `src/AutoMigration.Core/Models/MigrationScript.cs`
Định nghĩa metadata cho từng file SQL (`Version`, `Name`, `ScriptType`, `Content`, `Sha256Checksum`, `Dialect`).

#### [NEW] `src/AutoMigration.Core/Journal/ExtendedMigrationJournal.cs`
Triển khai `IJournal` mở rộng cho DbUp trên cả PostgreSQL và Oracle:
- Bảng tracking: `schema_migration_history` (`id`, `script_name`, `script_type`, `version`, `checksum_sha256`, `applied_at_utc`, `execution_ms`, `applied_by`).
- **Bảo vệ bất biến (Immutability Check)**: Trước khi chạy migration, đối chiếu SHA-256 của tất cả file `V*` hiện có trong repo với bảng `schema_migration_history`. Nếu có bất kỳ file nào bị chỉnh sửa sau khi đã chạy -> dừng ngay với exit code khác `0`.
- **Hỗ trợ Repeatable (`R__*`)**: Chỉ thực thi lại file `R__*` nếu chưa từng chạy hoặc `checksum_sha256` đã thay đổi; luôn chạy **sau** các file `V*` theo thứ tự chữ cái.

#### [NEW] `src/AutoMigration.Core/Execution/MigrationRunner.cs`
- Hỗ trợ `--target-version` (cần thiết cho bước dựng DB ảo đúng phiên bản `V_current` khi chạy Drift Check).
- Cấu hình transaction phù hợp từng DBMS (`WithTransactionPerScript()` cho PostgreSQL; xử lý phân tách block `/` chuẩn PL/SQL cho Oracle).
- Hỗ trợ `dry-run` / `validate` và xuất log cấu trúc (JSON/console).

#### [NEW] `src/AutoMigration.Core/Drift/ISchemaInspector.cs`
#### [NEW] `src/AutoMigration.Core/Drift/PostgresSchemaInspector.cs`
#### [NEW] `src/AutoMigration.Core/Drift/OracleSchemaInspector.cs`
#### [NEW] `src/AutoMigration.Core/Drift/SchemaDiffEngine.cs`
Bộ máy phát hiện Schema Drift nội bộ (không phụ thuộc tool trả phí):
- Trích xuất chuẩn hóa (`CanonicalSchemaSnapshot`): Tables, Columns (kiểu dữ liệu, độ dài, precision/scale, nullable, default), Primary Keys, Foreign Keys, Unique Constraints, Indexes, Views, Routines/Procedures/Functions/Triggers.
- **Bộ lọc chuẩn hóa (Normalization Rules)**:
  - Bỏ qua bảng nội bộ `schema_migration_history`.
  - Bỏ qua tên constraint tự sinh ngẫu nhiên của Oracle (`SYS_C*`) — so sánh theo định nghĩa cột/kiểu ràng buộc thay vì tên hệ thống.
  - Chuẩn hóa khoảng trắng/xuống dòng khi so sánh thân View/Procedure.
- Xuất báo cáo Diff trực quan (Console + file Markdown/JSON artifact cho Jenkins) liệt kê rõ: `MISSING_IN_TARGET`, `EXTRA_IN_TARGET`, `MODIFIED`.

---

### 4. Standalone CLI (`src/AutoMigration.Cli`)

#### [NEW] `src/AutoMigration.Cli/Program.cs`
Cung cấp 4 subcommands chuẩn hóa cho cả developer chạy local và Jenkins chạy tự động:
- `automigrate validate --provider postgres|oracle --scripts-path ./migrations/postgres`
- `automigrate status --provider ... --connection ...`
- `automigrate migrate --provider ... --connection ... [--target-version V005] [--env dev]`
- `automigrate drift-check --provider ... --target-connection ... --ephemeral-connection ... --scripts-path ...`

---

### 5. SQL Linting, Dockerization & Jenkins CI/CD

#### [NEW] `lint/.sqlfluff-postgres` & `lint/.sqlfluff-oracle`
Cấu hình **SQLFluff** riêng cho từng dialect (`postgres` và `oracle`), kết hợp script kiểm tra quy tắc an toàn (cảnh báo/chặn `DROP TABLE`, `TRUNCATE`, `ALTER COLUMN` không an toàn nếu thiếu annotation duyệt).

#### [NEW] `Dockerfile`
Multi-stage build trên `mcr.microsoft.com/dotnet/sdk:10.0` -> `mcr.microsoft.com/dotnet/runtime:10.0-alpine` (hoặc Debian slim nếu cần tương thích ICU/Oracle globalization tốt nhất), copy compiled CLI + toàn bộ thư mục `migrations/` vào image để đảm bảo **immutability** khi promote qua các môi trường.

#### [NEW] `docker-compose.local.yml`
Cung cấp môi trường local 1-lệnh gồm `postgres:17-alpine` và `gvenzl/oracle-free:23-slim-faststart` để dev test migration & drift check ngay trên máy cá nhân.

#### [NEW] `Jenkinsfile`
Pipeline khai báo hoàn chỉnh (Declarative Pipeline, chạy trên Jenkins agent có **Docker-in-Docker**) gồm:
- **PR Pipeline**: SQLFluff Lint -> Naming/Immutability Check -> Dựng Ephemeral DB (`postgres:17-alpine` + `gvenzl/oracle-free:23-slim-faststart`) -> Dry-Run & Re-run Idempotency Check (song song cho `postgres` và `oracle`).
- **Main Pipeline**: Full Validation -> Build & Push Immutable Docker Image (`<registry>/auto-migration:<git-sha>`) -> Promote tuần tự `dev` -> `staging` -> `uat` (manual approval) -> `prod` (manual approval).
  - Inject connection string qua **Jenkins Credentials** (`db-conn-postgres-{env}`, `db-conn-oracle-{env}`) thông qua `withCredentials`.
  - Trước mỗi môi trường đều tự động chạy stage `drift-check` (dựng DB ảo đến đúng `V_current` của môi trường đích rồi so sánh) trước khi cho phép `migrate`.

---

## Verification Plan

### Automated Tests
Sau khi triển khai, toàn bộ logic sẽ được xác minh tự động bằng:
```powershell
# 1. Build toàn bộ solution trên .NET 10
dotnet build AutoMigration.slnx --configuration Release

# 2. Chạy Unit Tests & Integration Tests (Testcontainers PostgreSQL + Oracle)
dotnet test AutoMigration.slnx --configuration Release --verbosity normal
```
Các kịch bản test tự động bắt buộc bao gồm:
- Chạy migration sạch từ đầu (`V*` + `R*`) trên cả PostgreSQL và Oracle.
- Chạy lại lần 2 xác nhận idempotency (0 script `V*` chạy lại; `R*` không chạy lại nếu chưa đổi hash).
- Chỉnh sửa 1 file `R*` -> xác nhận chỉ file `R*` đó chạy lại.
- Chỉnh sửa 1 file `V*` đã chạy -> xác nhận migrator **fail** với lỗi checksum mismatch.
- **Mô phỏng Drift**: Chạy tay lệnh `ALTER TABLE ... ADD COLUMN unexpected_col ...` lên DB đích -> chạy `drift-check` -> xác nhận phát hiện chính xác cột bị lệch và trả về exit code khác `0`.

### Manual Verification
1. Build Docker image local: `docker build -t auto-migration:local .`
2. Khởi chạy DB local qua `docker compose -f docker-compose.local.yml up -d`.
3. Chạy thử các lệnh `validate`, `status`, `migrate`, và `drift-check` trực tiếp từ container Docker vào cả PostgreSQL và Oracle.
4. Kiểm tra cú pháp `Jenkinsfile` và chạy thử SQLFluff container trên bộ script mẫu.
