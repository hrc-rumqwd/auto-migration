# AutoMigration: Tài liệu Hệ thống và Hướng dẫn Tích hợp End-to-End

`AutoMigration` là công cụ database migration độc lập theo mô hình SQL-first, viết trên `.NET 10` (`AutoMigration.Core` và `AutoMigration.Cli`) và đóng gói dưới dạng Docker image bất biến. Hệ thống hỗ trợ song song hai hệ quản trị cơ sở dữ liệu là **PostgreSQL** và **Oracle**, tích hợp sẵn cơ chế kiểm tra bất biến bằng SHA-256, phát hiện sai lệch schema (Schema Drift Detection), chặn câu lệnh phá hủy dữ liệu (Destructive SQL Guard), kiểm tra chuẩn SQL bằng SQLFluff, và pipeline CI/CD trên Jenkins theo mô hình Trunk-Based.

**Đối tượng sử dụng tài liệu này**: Backend Engineer, DevOps Engineer, và DBA tích hợp `AutoMigration` vào dự án, cấu hình Jenkins CI/CD, hoặc vận hành migration hằng ngày.

## Mục lục

1. [Phạm vi áp dụng](#1-phạm-vi-áp-dụng)
2. [Kiến trúc và thành phần hệ thống](#2-kiến-trúc-và-thành-phần-hệ-thống)
3. [Danh sách tính năng và built-in hiện có](#3-danh-sách-tính-năng-và-built-in-hiện-có)
4. [Tham chiếu CLI, biến môi trường và mã thoát](#4-tham-chiếu-cli-biến-môi-trường-và-mã-thoát)
5. [Hướng dẫn tích hợp và cấu hình End-to-End](#5-hướng-dẫn-tích-hợp-và-cấu-hình-end-to-end)
6. [Quy trình vận hành và xử lý sự cố](#6-quy-trình-vận-hành-và-xử-lý-sự-cố)
7. [Giới hạn hiện tại và lưu ý vận hành](#7-giới-hạn-hiện-tại-và-lưu-ý-vận-hành)

---

## 1. Phạm vi áp dụng

### Khi nào nên dùng AutoMigration

- Dự án quản lý thay đổi schema bằng script SQL thuần (SQL-first) lưu trong Git.
- Hệ thống cần chạy migration cho PostgreSQL, Oracle, hoặc cả hai trong cùng một quy trình CI/CD.
- Nhóm phát triển cần phát hiện thay đổi thủ công ngoài Git (schema drift) trước khi deploy mà không phụ thuộc công cụ trả phí.
- Quy trình triển khai yêu cầu đóng gói artifact bất biến (Docker image gắn tag theo Git SHA) để promote qua các môi trường `dev`, `staging`, `uat`, `prod`.

### Khi nào không nên dùng AutoMigration

- Dự án cần tạo migration tự động từ ORM model (ví dụ EF Core Code-First migrations).
- Hệ thống cần cơ chế rollback tự động (`down` migration). `AutoMigration` chỉ thực thi migration tiến lên (`forward-only`).
- Hệ thống yêu cầu kiểm tra drift trên nhiều schema PostgreSQL khác ngoài `public` (xem mục [Giới hạn hiện tại](#7-giới-hạn-hiện-tại-và-lưu-ý-vận-hành)).

---

## 2. Kiến trúc và thành phần hệ thống

### Công nghệ nền tảng

| Thành phần | Phiên bản / Thư viện | Vai trò |
| :--- | :--- | :--- |
| Runtime / SDK | `.NET 10` (`net10.0`, SDK `10.0.403`) | Chạy core library, CLI, và test suite |
| PostgreSQL Engine | `dbup-postgresql` `7.0.1` | Thực thi script PostgreSQL theo chế độ `WithTransactionPerScript()` |
| Oracle Engine | `dbup-oracle` `6.2.0` | Thực thi script Oracle theo chế độ `WithoutTransaction()` kết hợp bộ tách lệnh PL/SQL |
| CLI Framework | `System.CommandLine` `3.0.0` | Phân tích tham số và điều phối 4 lệnh con của CLI |
| SQL Linter | `sqlfluff/sqlfluff:3.3.1` (Docker) | Kiểm tra cú pháp và chuẩn trình bày SQL theo dialect PostgreSQL và Oracle |
| Automated Testing | `xUnit` `2.9.3`, `Testcontainers.PostgreSql` `4.17.0`, `Testcontainers.Oracle` `4.17.0` | Unit test và integration test trên container DB thật |

### Cấu trúc thư mục dự án

```text
auto-migration/
├── src/
│   ├── AutoMigration.Core/          # Thư viện lõi (discovery, validation, execution, journal, drift)
│   │   ├── Discovery/               # FileSystemScriptProvider: quét file, sắp xếp version, tính SHA-256
│   │   ├── Validation/              # DestructiveSqlGuard: chặn DROP/TRUNCATE khi chưa được duyệt
│   │   ├── Execution/               # MigrationRunner, OracleSmartConnectionManager
│   │   ├── Journal/                 # ExtendedMigrationJournal: quản lý bảng schema_migration_history
│   │   ├── Drift/                   # DriftCheckRunner, SchemaInspector (PG/Oracle), SchemaDiffEngine
│   │   └── Models/                  # DatabaseProvider, MigrationScript, AppliedScriptRecord
│   └── AutoMigration.Cli/           # Ứng dụng CLI (validate, status, migrate, drift-check)
├── tests/
│   └── AutoMigration.Tests/         # Unit tests và Testcontainers integration tests
├── migrations/
│   ├── postgres/
│   │   ├── versioned/               # Script chạy 1 lần, bất biến (V001__*.sql)
│   │   └── repeatable/              # Script chạy lại khi đổi nội dung (R__*.sql)
│   └── oracle/
│       ├── versioned/               # Script chạy 1 lần cho Oracle
│       └── repeatable/              # View, function, procedure, package cho Oracle
├── lint/
│   ├── .sqlfluff-postgres           # Cấu hình SQLFluff cho PostgreSQL
│   ├── .sqlfluff-oracle             # Cấu hình SQLFluff cho Oracle
│   └── safety-rules.yml             # Tài liệu mô tả 4 rule của DestructiveSqlGuard
├── jenkins/
│   ├── Jenkinsfile.postgres         # Pipeline độc lập chỉ chạy PostgreSQL
│   ├── Jenkinsfile.oracle           # Pipeline độc lập chỉ chạy Oracle
│   └── Jenkinsfile.all              # Pipeline độc lập chạy song song cả PostgreSQL + Oracle
├── scripts/
│   └── get-hash.ps1                 # Script PowerShell tính SHA-256 chuẩn hóa cho file SQL
├── Dockerfile                       # Build multi-stage image chứa CLI và toàn bộ migrations/
├── docker-compose.local.yml         # Khởi chạy PostgreSQL 17 và Oracle 23 Free tại local
└── Jenkinsfile                      # Root Router tự động chọn jenkins/Jenkinsfile.<db> theo config/branch
```

---

## 3. Danh sách tính năng và built-in hiện có

### 3.1. Quét script, đặt tên và chuẩn hóa Checksum (`FileSystemScriptProvider`)

Hệ thống chỉ quét các file `.sql` nằm trực tiếp trong hai thư mục `versioned/` và `repeatable/` bên dưới `--scripts-path`. Mọi file `.sql` đặt rời ở thư mục gốc của provider đều bị từ chối khi validate.

| Loại script | Thư mục | Biểu thức chính quy (Regex) | Ví dụ hợp lệ | Quy tắc thực thi |
| :--- | :--- | :--- | :--- | :--- |
| **Versioned** | `versioned/` | `^V(\d+(?:[._]\d+)*)__([a-z0-9_]+)\.sql$` | `V001__init_core_tables.sql`, `V1.2__add_index.sql` | Chạy duy nhất 1 lần theo thứ tự số học tự nhiên (`V2` chạy trước `V10`). Bất biến sau khi đã apply. |
| **Repeatable** | `repeatable/` | `^R__([a-z0-9_]+)\.sql$` | `R__01_views_summary.sql` | Chạy sau toàn bộ script `versioned/` theo thứ tự bảng chữ cái. Tự động chạy lại khi SHA-256 thay đổi. |

Các kiểm tra tự động khi quét script:

- **Sắp xếp version tự nhiên**: Tách chuỗi version theo `.` hoặc `_` và đệm 0 bên trái đến 12 chữ số (`PadLeft(12, '0')`).
- **Phát hiện trùng version**: Nếu hai file có cùng sort key (ví dụ `V1__a.sql` và `V001__b.sql`), hệ thống báo lỗi trùng version.
- **Lọc theo `--target-version`**: Khi chỉ định `--target-version V002` (hoặc `002`), hệ thống chỉ lấy các script `versioned` có version nhỏ hơn hoặc bằng `V002`.
- **Chuẩn hóa SHA-256**: Nội dung file được đọc bằng `UTF-8`, chuyển `\r\n` thành `\n`, cắt khoảng trắng và ký tự xuống dòng ở cuối file (`.TrimEnd()`), sau đó băm SHA-256 ra chuỗi hex chữ thường dài 64 ký tự. Cơ chế này bảo đảm checksum giống nhau giữa Windows và Linux.

### 3.2. Bảng lịch sử migration mở rộng (`ExtendedMigrationJournal`)

Hệ thống tự động tạo bảng `schema_migration_history` (PostgreSQL) hoặc `SCHEMA_MIGRATION_HISTORY` (Oracle) nếu chưa tồn tại.

| Cột | Kiểu dữ liệu (PostgreSQL) | Kiểu dữ liệu (Oracle) | Ý nghĩa |
| :--- | :--- | :--- | :--- |
| `id` | `SERIAL PRIMARY KEY` | `NUMBER GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY` | Thứ tự ghi nhận tăng dần |
| `script_name` | `VARCHAR(512) NOT NULL UNIQUE` | `VARCHAR2(512) NOT NULL UNIQUE` | Đường dẫn tương đối, ví dụ `versioned/V001__init_core_tables.sql` |
| `script_type` | `VARCHAR(20) NOT NULL` | `VARCHAR2(20) NOT NULL` | `Versioned` hoặc `Repeatable` |
| `version` | `VARCHAR(64) NULL` | `VARCHAR2(64) NULL` | Phiên bản (`V001`), `NULL` với repeatable script |
| `checksum_sha256` | `VARCHAR(64) NOT NULL` | `VARCHAR2(64) NOT NULL` | Mã SHA-256 chuẩn hóa dài 64 ký tự |
| `applied_at_utc` | `TIMESTAMP WITH TIME ZONE NOT NULL` | `TIMESTAMP NOT NULL` | Thời điểm thực thi theo UTC |
| `execution_ms` | `BIGINT NOT NULL DEFAULT 0` | `NUMBER(19) DEFAULT 0 NOT NULL` | Thời gian thực thi (ms) |
| `applied_by` | `VARCHAR(128) NOT NULL` | `VARCHAR2(128) NOT NULL` | Định danh người/pipeline chạy; mặc định là `<UserName>@<MachineName>` |

Cơ chế bảo vệ tính bất biến (`VerifyImmutability`):

- Chạy tự động trước khi thực thi bất kỳ script nào trong lệnh `migrate`, và chạy trong lệnh `status`.
- Nếu một script `Versioned` đã có trong `schema_migration_history` bị xóa khỏi Git hoặc bị thay đổi nội dung (lệch `checksum_sha256`), lệnh lập tức dừng và trả về lỗi.
- Với script `Repeatable`, khi nội dung thay đổi, hệ thống chạy lại script và cập nhật bản ghi tại chỗ (`ON CONFLICT DO UPDATE` trên PostgreSQL, `MERGE INTO` trên Oracle).

### 3.3. Bộ tách lệnh thông minh cho Oracle (`OracleSmartConnectionManager`)

ODP.NET của Oracle không chấp nhận dấu `;` ở cuối câu lệnh DDL/SQL đơn lẻ, nhưng lại yêu cầu giữ nguyên dấu `;` bên trong khối PL/SQL và tách khối PL/SQL bằng dấu `/` trên một dòng riêng. `OracleSmartConnectionManager` giải quyết tự động hai trường hợp này:

- **SQL/DDL thông thường**: Tách lệnh theo dấu `;` nằm ngoài chuỗi nháy đơn `'...'`, comment dòng `--`, và comment khối `/* ... */`; tự động bỏ dấu `;` ở cuối trước khi gửi xuống ODP.NET.
- **Khối PL/SQL**: Tự động nhận diện khi lệnh bắt đầu bằng `CREATE [OR REPLACE] [EDITIONABLE|NONEDITIONABLE] PROCEDURE|FUNCTION|PACKAGE [BODY]|TRIGGER|TYPE [BODY]`, `DECLARE`, hoặc `BEGIN`; gom toàn bộ nội dung cho đến dòng chỉ chứa ký tự `/`.
- **Bỏ qua khối rỗng**: Các đoạn chỉ chứa khoảng trắng hoặc comment sẽ không được gửi xuống database.

### 3.4. Built-in Destructive SQL Guard (`DestructiveSqlGuard`)

Khi chạy lệnh `validate`, hệ thống quét toàn bộ script SQL để chặn các câu lệnh có nguy cơ mất dữ liệu. Trước khi đối khớp regex, bộ phân tích tự động loại bỏ comment `--`, comment khối `/* ... */`, và chuỗi ký tự `'...'` (kể cả ký tự thoát `''`) để tránh cảnh báo giả.

| Rule ID | Câu lệnh bị chặn | Pattern kiểm tra |
| :--- | :--- | :--- |
| `SAFETY001` | `DROP TABLE` | `\bDROP\s+TABLE\b` |
| `SAFETY002` | `TRUNCATE` | `\bTRUNCATE\s+(?:TABLE\s+)?[A-Za-z0-9_."]+` |
| `SAFETY003` | `ALTER TABLE ... DROP COLUMN` / `DROP (...)` | `\bALTER\s+TABLE\b[^;]*\bDROP\s+(?:COLUMN\b\|\([^)]+\))` |
| `SAFETY004` | `DROP SCHEMA` / `DROP DATABASE` | `\bDROP\s+(?:SCHEMA\|DATABASE)\b` |

Để cho phép một thao tác phá hủy có chủ đích đã được duyệt, thêm chú thích chứa mã ticket vào bất kỳ vị trí nào trong file SQL:

```sql
-- @allow-destructive: JIRA-1234
DROP TABLE legacy_temp_audit;
```

> [!IMPORTANT]
> `DestructiveSqlGuard` được thực thi trong lệnh `validate` (mặc định `checkSafety = true`). Lệnh `migrate` không chạy lại guard này, do đó bước `validate` bắt buộc phải chạy ở cổng CI trước khi build và deploy.

### 3.5. Built-in Schema Drift Detection (`DriftCheckRunner`)

Hệ thống phát hiện sai lệch giữa cấu trúc thực tế của Target DB và trạng thái chuẩn từ Git mà không cần công cụ bên thứ ba:

1. Truy vấn Target DB để lấy `V_current` (version của script `Versioned` mới nhất trong `schema_migration_history` sắp theo `id DESC`).
2. Nếu Target DB đã có `V_current`, hệ thống chạy `migrate` lên một Ephemeral DB sạch (container tạm) với `--target-version V_current`.
3. Đọc cấu trúc schema chuẩn hóa (`CanonicalSchemaSnapshot`) của cả Ephemeral DB (trạng thái kỳ vọng) và Target DB (trạng thái thực tế), bỏ qua bảng nội bộ `schema_migration_history`.
4. So sánh từng đối tượng bằng `SchemaDiffEngine`, in kết quả ra console, và xuất báo cáo `.md` hoặc `.json` nếu truyền `--report-path`.

Phạm vi đối tượng được so sánh:

| Loại đối tượng | PostgreSQL (`PostgresSchemaInspector`) | Oracle (`OracleSchemaInspector`) | Quy tắc so sánh |
| :--- | :--- | :--- | :--- |
| **Table** | Bảng thường trong schema `public` (`pg_class.relkind = 'r'`) | Bảng không lồng trong `USER_TABLES` (`NESTED = 'NO'`) | Tên bảng chuẩn hóa chữ thường |
| **Column** | Tên, kiểu (`format_type`), nullable, default (`pg_attrdef`) | Tên, kiểu (`DATA_TYPE`, length/precision/scale), nullable, `DATA_DEFAULT` | Chuẩn hóa tên, bỏ dấu ngoặc bao ngoài và type cast `::...` ở default value |
| **Constraint** | `PRIMARY KEY`, `UNIQUE`, `FOREIGN KEY` (`pg_constraint`) | `P`, `U`, `R` (`USER_CONSTRAINTS` + `USER_CONS_COLUMNS`) | So sánh theo ngữ nghĩa (loại + danh sách cột + bảng/cột tham chiếu), bỏ qua tên constraint |
| **Index** | Index không thuộc constraint (`pg_index`) | Index trong `USER_INDEXES` không phải `LOB` và không gắn constraint | So sánh theo ngữ nghĩa (`UNIQUE`/`INDEX` + danh sách cột), bỏ qua tên index |
| **View** | `pg_views` trong schema `public` | `USER_VIEWS` | Gộp khoảng trắng liên tiếp, bỏ `;` và `/` cuối chuỗi, chuyển chữ thường |
| **Routine** | `FUNCTION`, `PROCEDURE` trong `public` (`pg_get_functiondef`) | `FUNCTION`, `PROCEDURE`, `PACKAGE`, `PACKAGE BODY`, `TRIGGER`, `TYPE`, `TYPE BODY` (`USER_SOURCE`) | Chuẩn hóa định nghĩa SQL tương tự View |

Phân loại sai lệch (`DriftChangeType`):

- `MissingInTarget`: Đối tượng tồn tại trong Git (Ephemeral DB) nhưng bị thiếu trên Target DB.
- `ExtraInTarget`: Đối tượng tồn tại trên Target DB nhưng không có trong Git (do tạo tay ngoài quy trình).
- `Modified`: Đối tượng có mặt ở cả hai bên nhưng khác kiểu dữ liệu, nullability, default value, hoặc nội dung định nghĩa.

### 3.6. Kiểm tra chuẩn SQL bằng SQLFluff

Thư mục `lint/` chứa sẵn cấu hình SQLFluff cho từng dialect:

- `lint/.sqlfluff-postgres`: `dialect = postgres`, `max_line_length = 160`, `large_file_skip_byte_limit = 500000`, kiểm tra đồng nhất viết hoa/thường cho keyword, identifier, function, type.
- `lint/.sqlfluff-oracle`: `dialect = oracle`, `max_line_length = 160`, `large_file_skip_byte_limit = 20000`, bỏ qua các rule xung đột với cú pháp Oracle (như `NVL`, casing cột/alias) và chạy kèm cờ `--ignore parsing` để không báo lỗi giả với khối PL/SQL và `GENERATED AS IDENTITY`.

### 3.7. Đóng gói Docker bất biến và môi trường Local

- **`Dockerfile`**: Build 2 giai đoạn (`mcr.microsoft.com/dotnet/sdk:10.0` sang `mcr.microsoft.com/dotnet/runtime:10.0`), đóng gói cả binary `AutoMigration.Cli.dll` và toàn bộ thư mục `migrations/` vào `/app/migrations/`. Entrypoint là `dotnet /app/AutoMigration.Cli.dll`.
- **`docker-compose.local.yml`**: Cung cấp nhanh 2 container local kèm healthcheck:
  - `automig-postgres-local`: `postgres:17-alpine`, port `5432`, user `appuser`, password `apppass`, database `appdb`.
  - `automig-oracle-local`: `gvenzl/oracle-free:23-slim-faststart`, port `1521`, user `appuser`, password `apppass`, service `FREEPDB1`.

### 3.8. Pipeline CI/CD trên Jenkins (`Jenkinsfile` & `jenkins/`)

Pipeline triển khai quy trình **Branch-per-Environment + Immutable Image** chạy trên agent có Docker daemon (`docker.sock`), được tổ chức thành 3 file độc lập (self-contained) trong `jenkins/` và 1 file `Jenkinsfile` ở thư mục gốc làm Router:

- `Jenkinsfile` (root): Tự động chọn file pipeline tương ứng theo thứ tự ưu tiên `AUTOMIG_DB_PROVIDER` → tên nhánh (`CHANGE_TARGET`, `CHANGE_BRANCH`, `BRANCH_NAME`) → mặc định `jenkins/Jenkinsfile.all`.
- `jenkins/Jenkinsfile.postgres`: Chỉ lint/validate/dry-run/deploy **PostgreSQL**.
- `jenkins/Jenkinsfile.oracle`: Chỉ lint/validate/dry-run/deploy **Oracle**.
- `jenkins/Jenkinsfile.all`: Chạy song song cả **PostgreSQL + Oracle** (tự động `[SKIP]` provider chưa cấu hình credential).

| Nhánh kích hoạt | Các stage thực thi | Hành vi chính |
| :--- | :--- | :--- |
| **Pull Request / Merge Request** | 1. `SQL Lint & Static Validate`<br>2. `Ephemeral DB Dry-Run & Idempotency` | Chạy SQLFluff, build image ứng viên, chạy `validate`. Sau đó tạo container DB tạm theo provider tương ứng, chạy `migrate` lần 1, rồi chạy `migrate` lần 2 và xác nhận output chứa `Executed 0 script(s)`. |
| **`dev` / `develop`** | 1. `SQL Lint & Static Validate`<br>2. `Push Immutable Image` (nếu có registry)<br>3. `Deploy DEV` | Chạy tự động (không cần duyệt) `drift-check` + `migrate` với credential `db-conn-*-dev`. |
| **`staging` / `stage`** | 1. `SQL Lint & Static Validate`<br>2. `Push Immutable Image`<br>3. `Deploy STAGING` | Chờ **Manual Approval** (timeout 7 ngày), sau đó chạy `drift-check` + `migrate` với credential `db-conn-*-staging`. |
| **`uat`** | 1. `SQL Lint & Static Validate`<br>2. `Push Immutable Image`<br>3. `Deploy UAT` | Chờ **Manual Approval** (timeout 7 ngày), sau đó chạy `drift-check` + `migrate` với credential `db-conn-*-uat`. |
| **`prod` / `production` / `main` / `master`** | 1. `SQL Lint & Static Validate`<br>2. `Push Immutable Image`<br>3. `Deploy PROD` | Chờ **Manual Approval + tích chọn `BACKUP_CONFIRMED`** (timeout 7 ngày), sau đó chạy `drift-check` + `migrate` với credential `db-conn-*-prod`. |

Các cơ chế tích hợp sẵn trong `Jenkinsfile`:

- **Cổng duyệt thủ công (Manual Approval)**: `Deploy STAGING` và `Deploy UAT` yêu cầu nhấn duyệt; `Deploy PROD` yêu cầu nhấn duyệt kèm tick xác nhận `BACKUP_CONFIRMED` (đều có giới hạn `timeout` 7 ngày).
- **Tự động bỏ qua provider chưa cấu hình**: Hàm `hasCredential` kiểm tra credential trước khi chạy (và trước cả bước `input`); nếu môi trường chưa có credential cho Oracle hoặc PostgreSQL, nhánh đó sẽ tự ghi log `[SKIP]` thay vì làm fail hoặc treo chờ duyệt.
- **Tương thích Docker-in-Docker (`docker.sock`)**: Bước SQLFluff và bước lấy file drift report dùng `docker create` + `docker cp` thay vì bind mount `-v "${WORKSPACE}:/work"`, tránh lỗi lệch đường dẫn host trên Jenkins container.
- **Dọn dẹp tự động**: Luôn xóa ephemeral container và Docker network trong block `finally`, và chạy `docker image prune -f --filter "until=24h"` sau mỗi build.

### 3.9. Script tiện ích tính Checksum (`scripts/get-hash.ps1`)

Script PowerShell hỗ trợ tính nhanh chuỗi SHA-256 chuẩn hóa 64 ký tự theo đúng thuật toán của `FileSystemScriptProvider.ComputeNormalizedSha256` và in sẵn câu lệnh `UPDATE schema_migration_history` để dùng khi cần đối soát hoặc đồng bộ checksum. Script chỉ đọc file cục bộ và không tự kết nối vào database.

---

## 4. Tham chiếu CLI, biến môi trường và mã thoát

### 4.1. Các lệnh của `AutoMigration.Cli`

#### `validate`

Kiểm tra quy tắc đặt tên, trùng version, file rời ở thư mục gốc, và Destructive SQL Guard (không cần kết nối DB).

| Tham số | Bắt buộc | Mô tả |
| :--- | :--- | :--- |
| `--scripts-path` | Có | Đường dẫn thư mục script của provider (ví dụ `./migrations/postgres`) |
| `--target-version` | Không | Giới hạn version trên (ví dụ `V002`) |

#### `status`

Hiển thị danh sách script đã apply và đang pending trên Target DB, đồng thời kiểm tra tính bất biến của các script `Versioned` đã apply.

| Tham số | Bắt buộc | Mô tả |
| :--- | :--- | :--- |
| `--provider` | Có | `postgres` hoặc `oracle` |
| `--scripts-path` | Có | Đường dẫn thư mục script của provider |
| `--connection` | Không* | Chuỗi kết nối Target DB (*bắt buộc nếu không đặt biến môi trường) |

#### `migrate`

Kiểm tra tính bất biến, sau đó thực thi các script `Versioned` chưa chạy và các script `Repeatable` chưa chạy hoặc có SHA-256 thay đổi.

| Tham số | Bắt buộc | Mô tả |
| :--- | :--- | :--- |
| `--provider` | Có | `postgres` hoặc `oracle` |
| `--scripts-path` | Có | Đường dẫn thư mục script của provider |
| `--connection` | Không* | Chuỗi kết nối Target DB (*bắt buộc nếu không đặt biến môi trường) |
| `--target-version` | Không | Chỉ chạy đến hết version chỉ định (ví dụ `V001`) |
| `--applied-by` | Không | Giá trị ghi vào cột `applied_by` trong `schema_migration_history` |

#### `drift-check`

So sánh schema giữa Target DB và Ephemeral DB được dựng từ Git tại đúng `V_current` của Target DB.

| Tham số | Bắt buộc | Mô tả |
| :--- | :--- | :--- |
| `--provider` | Có | `postgres` hoặc `oracle` |
| `--scripts-path` | Có | Đường dẫn thư mục script của provider |
| `--target-connection` | Không* | Chuỗi kết nối Target DB |
| `--ephemeral-connection` | Không* | Chuỗi kết nối Ephemeral DB sạch |
| `--report-path` | Không | Đường dẫn xuất báo cáo drift; đuôi `.json` xuất JSON, các đuôi khác (như `.md`) xuất Markdown |

### 4.2. Thứ tự ưu tiên chuỗi kết nối (Environment Variables)

CLI tự động đọc chuỗi kết nối theo thứ tự ưu tiên từ trên xuống dưới:

1. Tham số dòng lệnh (`--connection` / `--target-connection` / `--ephemeral-connection`).
2. Biến môi trường chung:
   - Target DB: `AUTOMIGRATION_CONNECTION_STRING`
   - Ephemeral DB: `AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING`
3. Biến môi trường theo provider (chỉ áp dụng cho Target DB):
   - PostgreSQL: `AUTOMIGRATION_POSTGRES_CONNECTION_STRING`
   - Oracle: `AUTOMIGRATION_ORACLE_CONNECTION_STRING`

> [!NOTE]
> File `src/AutoMigration.Cli/appsettings.json` hiện không được `Program.cs` đọc khi thực thi CLI. Luôn truyền chuỗi kết nối qua tham số CLI hoặc biến môi trường.

### 4.3. Bảng mã thoát (Exit Codes)

| Lệnh | Exit `0` | Exit `1` | Exit `2` |
| :--- | :--- | :--- | :--- |
| `validate` | Toàn bộ script hợp lệ và an toàn | Sai tên file, trùng version, file rời, hoặc vi phạm `SAFETY001`-`SAFETY004` | Không dùng |
| `status` | Truy vấn thành công, không lệch checksum | Lỗi kết nối, thiếu tham số, hoặc lệch checksum script `Versioned` | Không dùng |
| `migrate` | Thực thi thành công (kể cả khi `Executed 0 script(s)`) | Lỗi validate, lệch checksum, lỗi kết nối, hoặc lỗi SQL khi chạy script | Không dùng |
| `drift-check` | `NO DRIFT` (Target DB khớp với Git tại `V_current`) | Lỗi kết nối, lỗi cấu hình, hoặc lỗi khi migrate lên Ephemeral DB | `DRIFT DETECTED` (phát hiện sai lệch schema, chặn deploy) |

---

## 5. Hướng dẫn tích hợp và cấu hình End-to-End

### 5.1. Yêu cầu tiên quyết (Prerequisites)

- **Máy local**: `.NET 10 SDK` (`10.0.403` trở lên) và Docker Engine đang chạy.
- **Jenkins Agent**:
  - Cài đặt Docker CLI và có quyền truy cập Docker daemon (`/var/run/docker.sock`).
  - Jenkins hỗ trợ Declarative Pipeline, Credentials Binding plugin, và Multibranch Pipeline (để phân biệt PR và nhánh `main`/`master`).
  - Có kết nối mạng từ Jenkins agent tới các Target DB và container registry nội bộ (nếu push image).
- **Tài khoản Database Target**:
  - **PostgreSQL**: Quyền tạo/sửa bảng, index, constraint, view, function/procedure trong schema `public`, bao gồm quyền tạo và ghi bảng `public.schema_migration_history`.
  - **Oracle**: Quyền `CREATE TABLE`, `CREATE VIEW`, `CREATE PROCEDURE`, `CREATE SEQUENCE`, `CREATE TRIGGER` (tùy nội dung script) trong schema của user kết nối, bao gồm quyền tạo và ghi bảng `SCHEMA_MIGRATION_HISTORY`.

### 5.2. Bước 1: Thiết lập và kiểm thử tại Local

1. Khởi chạy PostgreSQL và Oracle local:

   ```powershell
   docker compose -f docker-compose.local.yml up -d
   ```

2. Xác nhận 2 container đã ở trạng thái `healthy`:

   ```powershell
   docker compose -f docker-compose.local.yml ps
   ```

3. Chạy kiểm tra tĩnh (không cần DB):

   ```powershell
   dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/postgres
   dotnet run --project src/AutoMigration.Cli -- validate --scripts-path ./migrations/oracle
   ```

   Kết quả thành công sẽ in `[VALIDATE OK] Discovered <N> valid script(s)...`.

4. Chạy SQLFluff lint bằng Docker:

   ```powershell
   docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --config /work/lint/.sqlfluff-postgres /work/migrations/postgres
   docker run --rm -v "${PWD}:/work" -w /work sqlfluff/sqlfluff:3.3.1 lint --ignore parsing --config /work/lint/.sqlfluff-oracle /work/migrations/oracle
   ```

5. Chạy `status` và `migrate` lên PostgreSQL local:

   ```powershell
   $pgConn = "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass"

   dotnet run --project src/AutoMigration.Cli -- status --provider postgres --connection $pgConn --scripts-path ./migrations/postgres
   dotnet run --project src/AutoMigration.Cli -- migrate --provider postgres --connection $pgConn --scripts-path ./migrations/postgres --applied-by "local-dev"
   ```

6. Chạy `migrate` lên Oracle local:

   ```powershell
   $oraConn = "Data Source=localhost:1521/FREEPDB1;User Id=appuser;Password=apppass;"

   dotnet run --project src/AutoMigration.Cli -- migrate --provider oracle --connection $oraConn --scripts-path ./migrations/oracle --applied-by "local-dev"
   ```

7. Chạy toàn bộ unit test và integration test (yêu cầu Docker đang chạy):

   ```powershell
   dotnet test AutoMigration.slnx -c Release
   ```

### 5.3. Bước 2: Thêm script migration mới cho dự án

1. **Với thay đổi cấu trúc bảng hoặc dữ liệu chạy 1 lần**: Tạo file mới trong `migrations/<provider>/versioned/` theo mẫu `V<số>__<mô_tả_snake_case>.sql`, ví dụ `V004__create_invoices_table.sql`.
2. **Với View, Function, Procedure, Package**: Tạo hoặc chỉnh sửa file trong `migrations/<provider>/repeatable/` theo mẫu `R__<mô_tả_snake_case>.sql` (nên dùng `CREATE OR REPLACE`).
3. **Với Oracle PL/SQL**: Kết thúc mỗi khối PL/SQL bằng ký tự `/` trên một dòng riêng.
4. **Với câu lệnh phá hủy (`DROP TABLE`, `TRUNCATE`, `DROP COLUMN`, `DROP SCHEMA/DATABASE`)**: Thêm dòng `-- @allow-destructive: <MÃ-TICKET>` vào trong file sau khi đã được duyệt.
5. Chạy lại `validate` và SQLFluff ở Bước 1 trước khi mở Pull Request.

### 5.4. Bước 3: Kiểm thử Drift Check cục bộ

1. Khởi tạo một Ephemeral PostgreSQL container sạch trên port khác (ví dụ `5439`):

   ```powershell
   docker run -d --name automig-ephem-local -p 5439:5432 `
     -e POSTGRES_USER=appuser -e POSTGRES_PASSWORD=apppass -e POSTGRES_DB=ephemeraldb `
     postgres:17-alpine
   ```

2. Chạy `drift-check` và xuất báo cáo Markdown:

   ```powershell
   dotnet run --project src/AutoMigration.Cli -- drift-check `
     --provider postgres `
     --target-connection "Host=localhost;Port=5432;Database=appdb;Username=appuser;Password=apppass" `
     --ephemeral-connection "Host=localhost;Port=5439;Database=ephemeraldb;Username=appuser;Password=apppass" `
     --scripts-path ./migrations/postgres `
     --report-path ./drift-report.md
   ```

3. Kiểm tra exit code (`$LASTEXITCODE`): `0` nghĩa là không có drift, `2` nghĩa là có drift (xem chi tiết trong `drift-report.md`).
4. Dọn container tạm sau khi kiểm thử:

   ```powershell
   docker rm -f automig-ephem-local
   ```

### 5.5. Bước 4: Cấu hình Jenkins CI/CD End-to-End

#### 4.1. Khai báo Credentials trong Jenkins

Vào **Manage Jenkins > Credentials > System > Global credentials** và tạo các credential cần thiết. Bạn chỉ cần tạo credential cho những môi trường và provider thực tế đang dùng; các credential chưa tạo sẽ được pipeline tự động bỏ qua.

| Credential ID | Loại (Kind) | Giá trị mẫu |
| :--- | :--- | :--- |
| `docker-registry-creds` | Username with password | Tài khoản đăng nhập Docker Registry (không cần nếu registry là `localhost:*` hoặc `127.0.0.1:*`) |
| `db-conn-postgres-dev` | Secret text | `Host=<host>;Port=5432;Database=<db>;Username=<user>;Password=<pass>` |
| `db-conn-oracle-dev` | Secret text | `Data Source=<host>:1521/<service>;User Id=<user>;Password=<pass>;` |
| `db-conn-postgres-staging` | Secret text | Chuỗi kết nối PostgreSQL Staging |
| `db-conn-oracle-staging` | Secret text | Chuỗi kết nối Oracle Staging |
| `db-conn-postgres-uat` | Secret text | Chuỗi kết nối PostgreSQL UAT |
| `db-conn-oracle-uat` | Secret text | Chuỗi kết nối Oracle UAT |
| `db-conn-postgres-prod` | Secret text | Chuỗi kết nối PostgreSQL Prod |
| `db-conn-oracle-prod` | Secret text | Chuỗi kết nối Oracle Prod |

#### 4.2. Cấu hình biến môi trường trong Jenkins

Vào **Manage Jenkins > System > Global properties > Environment variables** (hoặc cấu hình ở cấp Folder/Job):

| Biến môi trường | Bắt buộc | Mặc định trong `Jenkinsfile` | Mô tả |
| :--- | :--- | :--- | :--- |
| `AUTOMIG_REGISTRY` | Không | `registry.internal/platform` | Tiền tố Docker Registry dùng cho `IMMUTABLE_IMAGE`. Nếu không đặt biến môi trường `AUTOMIG_REGISTRY`, stage `Push Immutable Image` sẽ được bỏ qua và pipeline dùng image build cục bộ trên agent. |
| `AUTOMIG_DB_PROVIDER` | Không | *(suy ra từ tên nhánh, mặc định `all`)* | Ép Root `Jenkinsfile` chạy track tương ứng: `postgres` (`pg`), `oracle` (`ora`), hoặc `all` (`both`). |

Kiểm tra các hằng số image trong block `environment` của `Jenkinsfile` để đảm bảo khớp phiên bản DB của tổ chức:

```groovy
POSTGRES_IMAGE = 'postgres:17-alpine'
ORACLE_IMAGE   = 'gvenzl/oracle-free:23-slim-faststart'
SQLFLUFF_IMAGE = 'sqlfluff/sqlfluff:3.3.1'
```

> [!WARNING]
> Phiên bản `POSTGRES_IMAGE` và `ORACLE_IMAGE` dùng cho Ephemeral DB nên cùng major version với Target DB. Nếu các script cũ có cú pháp không còn được hỗ trợ ở phiên bản mới (ví dụ `SET default_with_oids = true;` bị loại bỏ từ PostgreSQL 12), bước `drift-check` sẽ fail trên Ephemeral DB.

#### 4.3. Tạo Multibranch Pipeline trên Jenkins

1. Chọn **New Item > Multibranch Pipeline**.
2. Cấu hình **Branch Sources** trỏ tới Git repository chứa `Jenkinsfile`.
3. Bật khám phá nhánh (`Discover branches`) và khám phá Pull Request / Merge Request (để kích hoạt stage `Ephemeral DB Dry-Run & Idempotency` trên PR).
4. Đặt **Build Configuration** là `by Jenkinsfile`:
   - Đặt **Script Path** là `Jenkinsfile` nếu muốn dùng **Root Router** (tự động chọn DB theo `AUTOMIG_DB_PROVIDER` hoặc tên nhánh `postgres*` / `oracle*`).
   - Hoặc đặt **Script Path** trực tiếp là `jenkins/Jenkinsfile.postgres` / `jenkins/Jenkinsfile.oracle` nếu job chỉ phục vụ cố định 1 loại DB.
5. Lưu và chạy **Scan Multibranch Pipeline Now**.

### 5.6. Bước 5: Tích hợp vào hệ thống DB có sẵn (Brownfield Onboarding)

Khi tích hợp `AutoMigration` vào một database đã tồn tại sẵn schema trước đó:

1. Xuất DDL cấu trúc schema hiện tại thành script khởi tạo `V001__init_core_tables.sql` (loại bỏ các lệnh không tương thích với phiên bản Ephemeral DB, ví dụ `SET default_with_oids = true;`).
2. Chạy `validate`, SQLFluff, và thử chạy `V001` trên Ephemeral DB local để chắc chắn `V001` chạy sạch từ đầu trên DB trống.
3. Tạo bảng `schema_migration_history` trên Target DB (hoặc chạy `status` một lần để công cụ tự tạo bảng).
4. Tính mã SHA-256 chuẩn hóa của `V001` bằng `scripts/get-hash.ps1`:

   ```powershell
   .\scripts\get-hash.ps1 -FilePath "migrations/postgres/versioned/V001__init_core_tables.sql"
   ```

5. Chèn bản ghi baseline cho `V001` vào bảng `schema_migration_history` trên Target DB với `script_type = 'Versioned'`, `version = 'V001'`, và `checksum_sha256` vừa tính.
6. Chạy `drift-check` giữa Target DB và Ephemeral DB để xác nhận `V001` phản ánh chính xác 100% schema đang có trên Target DB (`NO DRIFT`, exit code `0`).

---

## 6. Quy trình vận hành và xử lý sự cố

### 6.1. Khi `drift-check` phát hiện sai lệch (Exit Code `2`)

1. Mở build Jenkins bị dừng và tải artifact `reports/drift-report-<env>-<provider>.md`.
2. Phân tích từng dòng trong bảng sai lệch (`MissingInTarget`, `ExtraInTarget`, `Modified`):
   - **Thay đổi thủ công ngoài ý muốn trên Target DB**: Hoàn tác thay đổi trực tiếp trên Target DB (hoặc khôi phục từ backup) để đưa DB về khớp với Git.
   - **Hotfix có chủ đích đã chạy tay trên Target DB**: Tạo script version mới `Vxxx__reconcile_<lý_do>.sql` trong Git phản ánh thay đổi đó và đồng bộ trạng thái để Git khớp với Target DB.
3. Chạy lại pipeline và xác nhận `drift-check` trả về exit code `0`.

### 6.2. Khi gặp lỗi `Checksum mismatch` trên script `Versioned` đã apply

Nguyên nhân: File trong `versioned/` đã được chạy trên Target DB nhưng sau đó bị sửa đổi nội dung.

- **Trường hợp thông thường**: Không sửa file `versioned/` cũ. Khôi phục file cũ về đúng nội dung gốc trong Git và tạo file version mới (ví dụ `V004__...sql`) cho thay đổi bổ sung.
- **Trường hợp ngoại lệ bắt buộc sửa file cũ** (ví dụ phải xóa dòng `SET default_with_oids = true;` trong `V001` để chạy được trên Ephemeral PostgreSQL 17):
  1. Sửa file `V001` và đảm bảo thay đổi không làm khác cấu trúc schema kết quả.
  2. Chạy `.\scripts\get-hash.ps1 -FilePath "migrations/postgres/versioned/V001__init_core_tables.sql"` để lấy mã SHA-256 mới và câu lệnh SQL cập nhật.
  3. Thực thi câu lệnh `UPDATE schema_migration_history SET checksum_sha256 = '<hash_mới>' WHERE script_name = 'versioned/V001__init_core_tables.sql';` trên các Target DB đã apply `V001`.
  4. Chạy lại `status` và `drift-check` để xác nhận không còn lệch checksum và không có drift.

### 6.3. Khi `validate` chặn script vì `SAFETY001`-`SAFETY004`

Nguyên nhân: Script chứa `DROP TABLE`, `TRUNCATE`, `ALTER TABLE ... DROP COLUMN`, hoặc `DROP SCHEMA/DATABASE` mà chưa có annotation duyệt.

Cách xử lý: Kiểm tra lại thao tác có thực sự cần thiết hay không. Nếu đã có ticket phê duyệt, thêm dòng `-- @allow-destructive: <MÃ-TICKET>` vào file SQL rồi chạy lại `validate`.

### 6.4. Khi `drift-check` lỗi ngay bước migrate Ephemeral DB (Exit Code `1`)

Nguyên nhân thường gặp:

- Cú pháp trong một script cũ không tương thích với image Ephemeral DB (`POSTGRES_IMAGE` hoặc `ORACLE_IMAGE`).
- Script SQL bị lỗi cú pháp hoặc thiếu dấu `/` kết thúc khối PL/SQL trên Oracle.

Cách xử lý: Xem log chi tiết từ bước `Running Drift Check` trong Jenkins (hoặc tái hiện bằng `docker-compose.local.yml`), sửa tương thích script hoặc điều chỉnh version image Ephemeral DB trong `Jenkinsfile`.

---

## 7. Giới hạn hiện tại và lưu ý vận hành

| Hạng mục | Hành vi / Giới hạn hiện tại | Lưu ý khi triển khai |
| :--- | :--- | :--- |
| **Phạm vi schema Drift Check (PostgreSQL)** | Chỉ kiểm tra schema `public` (`n.nspname = 'public'`). | Các bảng, view, routine nằm ở schema khác ngoài `public` không nằm trong báo cáo drift. |
| **Phạm vi schema Drift Check (Oracle)** | Chỉ kiểm tra các đối tượng thuộc user kết nối (`USER_TABLES`, `USER_VIEWS`, `USER_SOURCE`, ...). | User kết nối Target DB và Ephemeral DB phải là schema owner của các đối tượng ứng dụng. |
| **Cột `execution_ms`** | `ExtendedMigrationJournal` có cột `execution_ms`, nhưng `MigrationRunner.Migrate` hiện chưa truyền thời gian chạy từng script nên giá trị lưu là `0`. | Không dùng cột `execution_ms` cho cảnh báo hiệu năng cho đến khi tính năng đo theo từng script được nối dây. |
| **Lệnh `repair` trên CLI** | CLI hiện có 4 lệnh (`validate`, `status`, `migrate`, `drift-check`), chưa có lệnh `repair` tự động cập nhật checksum. | Khi bắt buộc đồng bộ lại checksum, dùng `scripts/get-hash.ps1` và chạy `UPDATE` thủ công có kiểm soát. |
| **Transaction trên Oracle** | `MigrationRunner` chạy Oracle ở chế độ `WithoutTransaction()`. | Oracle tự động commit sau mỗi lệnh DDL; nếu script Oracle lỗi ở giữa file, các lệnh DDL trước đó đã được commit và cần viết script idempotent hoặc xử lý khắc phục thủ công. |
| **Đọc cấu hình `appsettings.json`** | `Program.cs` không nạp `appsettings.json`. | Mọi cấu hình kết nối phải truyền qua tham số CLI hoặc biến môi trường `AUTOMIGRATION_*`. |
| **Cảnh báo `libgssapi_krb5.so.2` trong container** | Runtime Linux minimal có thể in cảnh báo thiếu thư viện Kerberos khi Npgsql khởi tạo. | Đây chỉ là thông báo không gây lỗi nếu không dùng xác thực Kerberos; nếu cần Kerberos auth, phải cài thêm `libkrb5` trong `Dockerfile`. |
