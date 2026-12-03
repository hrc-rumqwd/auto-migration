# AutoMigration — Phase 1 Contract & Project Tracking

> **Cập nhật lần cuối**: 2026-12-02  
> **Trạng thái tổng thể**: **Phase 1: DONE** | Phase 2: PENDING | Phase 3: PENDING  
> **Tài liệu kế hoạch gốc**: [`docs/IMPLEMENTATION_PLAN.md`](./IMPLEMENTATION_PLAN.md)

---

## 1. Contract đã chốt cho Phase 1 (Locked Contracts)

### 1.1. Contract cấu trúc thư mục & đặt tên SQL
- Thư mục gốc chứa script: `migrations/<provider>/` (`postgres` cho ứng dụng mới, `oracle` cho ứng dụng cũ/legacy).
- Chỉ 2 thư mục con ở cấp 1 được quét (`SearchOption.TopDirectoryOnly`):
  - `versioned/`: Bắt buộc khớp regex `^V(\d+(?:[._]\d+)*)__([a-z0-9_]+)\.sql$` (VD: `V001__init_core_tables.sql`).
  - `repeatable/`: Bắt buộc khớp regex `^R__([a-z0-9_]+)\.sql$` (VD: `R__01_views_summary.sql`).
- **Quy tắc Fail-Fast**:
  - Đặt file `.sql` sai quy ước tên trong `versioned/` hoặc `repeatable/`, trùng số version, hoặc đặt file `.sql` trực tiếp ở root `migrations/<provider>/` → **Báo lỗi ngay (`exit code = 1`)**.
  - Các thư mục khác ngoài `versioned/` và `repeatable/` hiện **không được consume** (bị bỏ qua).
- **Thứ tự thực thi**: Toàn bộ `versioned` (sắp xếp tự nhiên theo số phiên bản, VD: `V2` < `V10`) chạy trước, sau đó đến `repeatable` (theo thứ tự bảng chữ cái).

### 1.2. Contract Journal, Checksum & Execution
- **Bảng tracking**: `schema_migration_history` (tự động khởi tạo nếu chưa có):
  - Các cột: `id`, `script_name`, `script_type` (`Versioned` | `Repeatable`), `version`, `checksum_sha256`, `applied_at_utc`, `execution_ms`, `applied_by`.
- **Chuẩn hóa Checksum**: Tính SHA-256 sau khi chuẩn hóa `\r\n` → `\n` và `TrimEnd()`, đảm bảo hash đồng nhất giữa Windows và Linux/Docker.
- **Tính bất biến (Immutability)**: Mọi file `V*` đã ghi nhận trong `schema_migration_history` nếu bị sửa hoặc xóa khỏi repo → **Chặn chạy toàn bộ pipeline (`exit code = 1`)**.
- **Repeatable (`R__*`)**: Chỉ chạy lại khi file mới hoặc `checksum_sha256` thay đổi, và thực hiện upsert (`ON CONFLICT` trên PostgreSQL / `MERGE INTO` trên Oracle) vào `schema_migration_history`.
- **Đặc thù DBMS**:
  - **PostgreSQL**: Chạy `WithTransactionPerScript()` qua `Npgsql`.
  - **Oracle**: Chạy `WithoutTransaction()` (do Oracle implicit commit DDL) kết hợp `OracleSmartConnectionManager` hỗ trợ song song `;` cho DDL thông thường, `/` trên dòng riêng cho PL/SQL block, và tự động bỏ qua block chỉ chứa comment.

### 1.3. Contract CLI & Docker
- **Commands**:
  - `validate --scripts-path <path> [--target-version <ver>]`
  - `status --provider <postgres|oracle> --scripts-path <path> [--connection <conn>]`
  - `migrate --provider <postgres|oracle> --scripts-path <path> [--connection <conn>] [--target-version <ver>] [--applied-by <actor>]`
- **Secret / Connection Resolution**: Ưu tiên `--connection`, sau đó đến `AUTOMIGRATION_CONNECTION_STRING`, rồi `AUTOMIGRATION_POSTGRES_CONNECTION_STRING` / `AUTOMIGRATION_ORACLE_CONNECTION_STRING`.
- **Exit Codes**: `0` (thành công), `1` (lỗi validate / checksum mismatch / lỗi thực thi SQL / thiếu tham số). *(Phase 2 sẽ bổ sung `exit code = 2` cho trạng thái phát hiện Drift).*
- **Docker Image**: Đóng gói binary `.NET 10` + thư mục `migrations/` vào `/app/migrations/` với `ENTRYPOINT ["dotnet", "/app/AutoMigration.Cli.dll"]`.

---

## 2. Những gì đã thực hiện trong Phase 1

| Nhóm | Thành phần | Đường dẫn | Trạng thái |
| :--- | :--- | :--- | :---: |
| **Solution & Config** | SDK pin `.NET 10.0.403`, NuGet source, Solution | `global.json`, `NuGet.Config`, `AutoMigration.slnx` | Done |
| **Core Models** | Enum provider/type & record metadata | `src/AutoMigration.Core/Models/MigrationScript.cs` | Done |
| **Script Discovery** | Quét file, validate tên, sort version, SHA-256, `--target-version` | `src/AutoMigration.Core/Discovery/FileSystemScriptProvider.cs` | Done |
| **Extended Journal** | Tracking table PG/Oracle, immutability check, repeatable upsert | `src/AutoMigration.Core/Journal/ExtendedMigrationJournal.cs` | Done |
| **Execution Engine** | DbUp runner + Oracle `;` / `/` PL/SQL splitter | `src/AutoMigration.Core/Execution/MigrationRunner.cs`, `OracleSmartCommandSplitter.cs` | Done |
| **CLI** | `validate`, `status`, `migrate` | `src/AutoMigration.Cli/Program.cs` | Done |
| **Sample SQL** | Bộ script mẫu `V001`, `V002`, `R__01`, `R__02` cho PG & Oracle | `migrations/postgres/*`, `migrations/oracle/*` | Done |
| **Containerization** | Multi-stage Dockerfile & Local Compose (PG 17 + Oracle 23 Free) | `Dockerfile`, `.dockerignore`, `docker-compose.local.yml` | Done |
| **Tests** | 5 Unit tests + 2 PG Testcontainers + 1 Oracle Testcontainers | `tests/AutoMigration.Tests/*.cs` | Done |

---

## 3. Những gì đã có & được đảm bảo (Verified Guarantees)

Toàn bộ các đảm bảo dưới đây đã được kiểm chứng thực tế bằng automated test & Docker build:

- [x] **Build chuẩn .NET 10**: `dotnet build AutoMigration.slnx -c Release` thành công với `0` errors.
- [x] **Unit Tests (5/5 Passed)**:
  - Sắp xếp version tự nhiên (`V1` < `V2` < `V10`) và luôn chạy `Versioned` trước `Repeatable`.
  - Chặn tên file sai quy ước và chặn trùng version.
  - Lọc chính xác theo `--target-version`.
  - Checksum SHA-256 bất biến với khác biệt `CRLF` / `LF`.
  - `VerifyImmutability` phát hiện khi file `V*` đã chạy bị chỉnh sửa.
- [x] **Integration Tests PostgreSQL (`postgres:17-alpine` — 2/2 Passed)**:
  - Fresh migrate 4 scripts (`V001`, `V002`, `R__01`, `R__02`) thành công.
  - Re-run lần 2 đạt idempotency (`0` script chạy lại).
  - Sửa file `R__01` → chỉ `R__01` chạy lại và cập nhật checksum.
  - Sửa file `V001` đã chạy → chặn với lỗi `Checksum mismatch`.
  - Chạy `--target-version V001` → dừng đúng ở `V001`, không chạy `V002`.
- [x] **Integration Tests Oracle (`gvenzl/oracle-free:23-slim-faststart` — 1/1 Passed)**:
  - Fresh migrate 4 scripts (bao gồm cả PL/SQL function dùng `/` và DDL dùng `;`).
  - Re-run lần 2 đạt idempotency (`0` script chạy lại).
  - Sửa file PL/SQL `R__02` (kể cả thêm comment cuối file) → chỉ `R__02` chạy lại.
  - Sửa file `V001` đã chạy → chặn với lỗi `Checksum mismatch`.
- [x] **Docker Image (`auto-migration:phase1`)**: Build thành công và chạy `validate` bên trong container cho cả `/app/migrations/postgres` và `/app/migrations/oracle` (`[VALIDATE OK]`).

---

## 4. Kế hoạch tiếp theo & Bảng Tracking Tiến độ

### Phase 2: Built-in Schema Drift Detection (Tiếp theo)
- **Mục tiêu**: Phát hiện thay đổi thủ công ngoài luồng trên DB đích trước khi deploy.
- **Các đầu việc cần làm**:
  - [ ] Định nghĩa `CanonicalSchemaSnapshot` & `ISchemaInspector`.
  - [ ] Triển khai `PostgresSchemaInspector` (`pg_catalog` / `information_schema`, loại trừ `schema_migration_history`).
  - [ ] Triển khai `OracleSchemaInspector` (`USER_TABLES`, `USER_TAB_COLUMNS`, `USER_CONSTRAINTS`, `USER_INDEXES`, `USER_VIEWS`, `USER_SOURCE`, `USER_TRIGGERS`).
  - [ ] Triển khai `SchemaNormalizer` (loại bỏ tên constraint tự sinh `SYS_C*`, chuẩn hóa whitespace/casing).
  - [ ] Triển khai `SchemaDiffEngine` (xuất `MISSING_IN_TARGET`, `EXTRA_IN_TARGET`, `MODIFIED` ra Console + JSON/Markdown report).
  - [ ] Thêm lệnh CLI `drift-check` (tự đọc `V_current` từ target DB, dựng ephemeral DB đến đúng `V_current`, so sánh và trả về `exit code = 2` nếu có drift).
  - [ ] Viết Testcontainers integration tests cho kịch bản 0 false positive & phát hiện drift thật trên cả PostgreSQL và Oracle.

### Phase 3: SQL Linting, Safety Gates & Jenkins CI/CD
- **Mục tiêu**: Tự động hóa kiểm soát chất lượng & triển khai Trunk-based trên Jenkins (DinD + Jenkins Credentials).
- **Các đầu việc cần làm**:
  - [ ] Cấu hình SQLFluff (`lint/.sqlfluff-postgres`, `lint/.sqlfluff-oracle`).
  - [ ] Bổ sung Destructive SQL Guard vào `validate` (cảnh báo/chặn `DROP TABLE`, `TRUNCATE`, `DROP COLUMN` nếu thiếu `-- @allow-destructive: ...`).
  - [ ] Viết `Jenkinsfile` (PR lint + parallel DinD ephemeral dry-run -> Build & Push immutable Docker image -> Promote `dev` -> `staging` -> `uat` [approval] -> `prod` [approval], kèm `drift-check` trước mỗi môi trường và `withCredentials`).
  - [ ] Viết `README.md` hướng dẫn vận hành local, xử lý drift và danh sách Jenkins Credential IDs.
