# Kế hoạch triển khai: Tách Jenkinsfile theo Database (PostgreSQL / Oracle) + Root Router

## Mục tiêu

Tổ chức lại hệ thống CI/CD Jenkins thành một thư mục `jenkins/` chứa các Jenkinsfile độc lập (self-contained) theo từng loại database nhưng dùng chung một quy trình chuẩn (Lint → Validate → Ephemeral Dry-Run → Build/Push Immutable Image → Drift Check → Migrate qua Dev/Staging/UAT/Prod), đồng thời giữ lại `Jenkinsfile` ở thư mục gốc làm **Router tự động**:

- **Tự động điều hướng qua Root `Jenkinsfile`**: dựa trên biến môi trường cấu hình trên Jenkins (`AUTOMIG_DB_PROVIDER`) hoặc tên branch (`postgres`, `oracle`, `postgres/*`, `oracle/*`, `main`/`master`).
- **Hỗ trợ trỏ trực tiếp qua Script Path**: cả `jenkins/Jenkinsfile.postgres`, `jenkins/Jenkinsfile.oracle`, và `jenkins/Jenkinsfile.all` đều độc lập hoàn toàn, có thể cấu hình trực tiếp vào mục **Script Path** trên Jenkins Job hoặc copy riêng sang repository khác mà không phụ thuộc file chung.

```mermaid
flowchart TD
    A["Jenkins Job / Multibranch"] --> B{"Cấu hình Script Path?"}
    B -- "jenkins/Jenkinsfile.postgres" --> PG["jenkins/Jenkinsfile.postgres\n(Standalone Postgres)"]
    B -- "jenkins/Jenkinsfile.oracle" --> ORA["jenkins/Jenkinsfile.oracle\n(Standalone Oracle)"]
    B -- "Jenkinsfile (Root Router)" --> R["Root Jenkinsfile\n1. Đọc AUTOMIG_DB_PROVIDER\n2. Hoặc đọc tên branch"]
    R -- "postgres / pg / branch postgres*" --> PG
    R -- "oracle / ora / branch oracle*" --> ORA
    R -- "all / both / main / master (mặc định)" --> ALL["jenkins/Jenkinsfile.all\n(Dual-track Postgres + Oracle)"]
```

---

## User Review Required

> [!IMPORTANT]
> **Cơ chế tránh deadlock 1-executor trong Jenkins khi `load` Declarative Pipeline**
> Trong Jenkins, lệnh `load(...)` bắt buộc chạy trong block `node { ... }`. Nếu file được `load` gọi trực tiếp `pipeline { agent any ... }` ngay bên trong `node { ... }`, Jenkins sẽ chiếm **2 executor cùng lúc** (gây deadlock nếu agent chỉ có 1 executor).
> Để giải quyết triệt để mà vẫn đảm bảo mỗi file trong `jenkins/` chạy độc lập qua **Script Path**, mỗi file con sẽ dùng mẫu:
> ```groovy
> def runPipeline() {
>     pipeline {
>         agent any
>         ...
>     }
> }
> if (env._AUTOMIG_ROUTER_MODE != '1') {
>     runPipeline()
> }
> return this
> ```
> - Khi trỏ trực tiếp **Script Path** → `env._AUTOMIG_ROUTER_MODE` chưa được set → `runPipeline()` chạy ngay lập tức.
> - Khi chạy qua **Root `Jenkinsfile`** → Root set `env._AUTOMIG_ROUTER_MODE = '1'`, `load(...)` lấy đối tượng `runner`, **thoát khỏi `node {}` để trả executor**, rồi mới gọi `runner.runPipeline()`.

> [!NOTE]
> **Quy tắc ánh xạ nhánh & Deploy stages**
> - Thứ tự ưu tiên chọn DB ở Root `Jenkinsfile`:
>   1. Biến môi trường Jenkins `AUTOMIG_DB_PROVIDER` (`postgres` | `oracle` | `both`/`all`).
>   2. Tên branch mục tiêu/hiện tại (`CHANGE_TARGET` → `CHANGE_BRANCH` → `BRANCH_NAME`):
>      - Khớp `postgres`, `postgres/*`, `*-postgres`, `pg/*` → `jenkins/Jenkinsfile.postgres`
>      - Khớp `oracle`, `oracle/*`, `*-oracle`, `ora/*` → `jenkins/Jenkinsfile.oracle`
>      - Các nhánh còn lại (`main`, `master`, ...) → `jenkins/Jenkinsfile.all`
> - Điều kiện chạy stage `Push` và `Deploy Dev/Staging/UAT/Prod`:
>   - `jenkins/Jenkinsfile.postgres`: kích hoạt trên nhánh `main`, `master`, **`postgres`**.
>   - `jenkins/Jenkinsfile.oracle`: kích hoạt trên nhánh `main`, `master`, **`oracle`**.
>   - `jenkins/Jenkinsfile.all`: kích hoạt trên nhánh `main`, `master`.

---

## Proposed Changes

### 1. Thư mục `jenkins/` (Các Jenkinsfile độc lập theo từng DB)

#### [NEW] [Jenkinsfile.postgres](file:///c:/Workspace/sources/auto-migration/jenkins/Jenkinsfile.postgres)
- Self-contained Declarative Pipeline chỉ phục vụ **PostgreSQL** (`migrations/postgres`, `lint/.sqlfluff-postgres`, `postgres:17-alpine`).
- Các stage:
  1. `SQL Lint & Static Validate`: chỉ chạy SQLFluff cho `migrations/postgres`, build Docker image, chạy `validate --scripts-path /app/migrations/postgres`.
  2. `Ephemeral DB Dry-Run & Idempotency` (`when { changeRequest() }`): tạo container `postgres:17-alpine`, chạy `migrate` 2 lần và verify `Executed 0 script(s)`.
  3. `Push Immutable Image` (`when { main | master | postgres }` + `AUTOMIG_REGISTRY`).
  4. `Deploy Dev` → `Deploy Staging` → `Deploy UAT` (Manual Approval) → `Deploy Prod` (Manual Approval + `BACKUP_CONFIRMED`): dùng credential `db-conn-postgres-<env>`, chạy `drift-check` (lưu artifact `reports/drift-report-<env>-postgres.md`) rồi `migrate`.
- Chứa đầy đủ các hàm helper nội bộ (`runEphemeralDryRun`, `hasCredential`, `tryDeployPostgres`, `deployPostgres`, `runSqlFluff`) và cơ chế entrypoint `runPipeline()`.

#### [NEW] [Jenkinsfile.oracle](file:///c:/Workspace/sources/auto-migration/jenkins/Jenkinsfile.oracle)
- Self-contained Declarative Pipeline chỉ phục vụ **Oracle** (`migrations/oracle`, `lint/.sqlfluff-oracle`, `gvenzl/oracle-free:23-slim-faststart`).
- Các stage:
  1. `SQL Lint & Static Validate`: chỉ chạy SQLFluff cho `migrations/oracle` với `--ignore parsing`, build Docker image, chạy `validate --scripts-path /app/migrations/oracle`.
  2. `Ephemeral DB Dry-Run & Idempotency` (`when { changeRequest() }`): tạo container Oracle Free 23, chạy `migrate` 2 lần và verify `Executed 0 script(s)`.
  3. `Push Immutable Image` (`when { main | master | oracle }` + `AUTOMIG_REGISTRY`).
  4. `Deploy Dev` → `Deploy Staging` → `Deploy UAT` (Manual Approval) → `Deploy Prod` (Manual Approval + `BACKUP_CONFIRMED`): dùng credential `db-conn-oracle-<env>`, chạy `drift-check` (lưu artifact `reports/drift-report-<env>-oracle.md`) rồi `migrate`.
- Chứa đầy đủ các hàm helper nội bộ (`runEphemeralDryRun`, `hasCredential`, `tryDeployOracle`, `deployOracle`, `runSqlFluff`) và cơ chế entrypoint `runPipeline()`.

#### [NEW] [Jenkinsfile.all](file:///c:/Workspace/sources/auto-migration/jenkins/Jenkinsfile.all)
- Self-contained Dual-Track Declarative Pipeline (giữ nguyên toàn bộ luồng song song PostgreSQL + Oracle hiện tại từ `Jenkinsfile` gốc), bổ sung wrapper `runPipeline()` để tương thích cả 2 chế độ: gọi từ Root Router hoặc trỏ trực tiếp Script Path.

---

### 2. Root `Jenkinsfile` (Router tự động)

#### [MODIFY] [Jenkinsfile](file:///c:/Workspace/sources/auto-migration/Jenkinsfile)
- Chuyển thành router gọn nhẹ (~50 dòng), thực hiện:
  1. Trong `node { checkout scm ... }`: gọi `resolveTargetJenkinsfile()` theo thứ tự `AUTOMIG_DB_PROVIDER` → `CHANGE_TARGET` / `CHANGE_BRANCH` / `BRANCH_NAME` → fallback `jenkins/Jenkinsfile.all`.
  2. In log rõ ràng provider/branch đã khớp và đường dẫn Jenkinsfile được chọn.
  3. Set `env._AUTOMIG_ROUTER_MODE = '1'`, gọi `runner = load(targetFile)`, reset `env._AUTOMIG_ROUTER_MODE = null`.
  4. Thoát khỏi `node {}` và gọi `runner.runPipeline()`.

```groovy
def runner = null
def targetFile = null

node {
    checkout scm
    targetFile = resolveTargetJenkinsfile()
    echo "[AutoMigration Router] AUTOMIG_DB_PROVIDER='${env.AUTOMIG_DB_PROVIDER ?: ''}' | BRANCH_NAME='${env.BRANCH_NAME ?: ''}' | CHANGE_TARGET='${env.CHANGE_TARGET ?: ''}' -> '${targetFile}'"
    env._AUTOMIG_ROUTER_MODE = '1'
    runner = load(targetFile)
    env._AUTOMIG_ROUTER_MODE = null
}

runner.runPipeline()
```

---

### 3. Cập nhật tài liệu

#### [MODIFY] [README.md](file:///c:/Workspace/sources/auto-migration/README.md)
- Cập nhật mục **6. Jenkins CI/CD Pipeline**: mô tả cấu trúc thư mục `jenkins/`, cách chọn DB qua biến `AUTOMIG_DB_PROVIDER`, quy ước tên branch, và cách trỏ trực tiếp **Script Path** trên Jenkins.

#### [MODIFY] [SYSTEM_GUIDE.md](file:///c:/Workspace/sources/auto-migration/docs/SYSTEM_GUIDE.md)
- Cập nhật cây thư mục dự án, mục `3.8. Pipeline CI/CD trên Jenkins`, bảng biến môi trường `4.2` (thêm `AUTOMIG_DB_PROVIDER`), và hướng dẫn cấu hình Multibranch Pipeline `4.3`.

---

## Verification Plan

### Automated Verification
1. **Kiểm tra cú pháp Groovy & cấu trúc file**:
   - Kiểm tra sự tồn tại và tính độc lập của 4 file: `Jenkinsfile`, `jenkins/Jenkinsfile.postgres`, `jenkins/Jenkinsfile.oracle`, `jenkins/Jenkinsfile.all`.
   - Xác minh không có tham chiếu chéo giữa `Jenkinsfile.postgres` ↔ Oracle và `Jenkinsfile.oracle` ↔ Postgres (tránh kéo nhầm image/credential/path của DB kia).
   - Nếu máy local có `groovy` hoặc Jenkins CLI linter khả dụng, chạy kiểm tra cú pháp; nếu không, chạy kiểm tra static/pattern bằng PowerShell script để xác minh balanced braces/quotes và logic routing.
2. **Kiểm tra unit/build hiện có của giải pháp**:
   - Chạy `dotnet build AutoMigration.slnx -c Release` để đảm bảo không ảnh hưởng đến phần build/Docker context (lưu ý `Dockerfile` chỉ copy `src/` và `migrations/`).

### Manual Verification (trên Jenkins thật)
1. **Test chế độ Script Path trực tiếp**:
   - Tạo/chỉnh Jenkins Pipeline Job đặt Script Path = `jenkins/Jenkinsfile.postgres` → xác nhận chỉ chạy Postgres lint/validate/dry-run/deploy.
   - Tương tự với `jenkins/Jenkinsfile.oracle` → xác nhận chỉ chạy Oracle.
2. **Test chế độ Root Router**:
   - Giữ Script Path = `Jenkinsfile`:
     - Set env `AUTOMIG_DB_PROVIDER=postgres` → kiểm tra console log in `-> 'jenkins/Jenkinsfile.postgres'` và chạy đúng stages của Postgres.
     - Set env `AUTOMIG_DB_PROVIDER=oracle` → kiểm tra console log in `-> 'jenkins/Jenkinsfile.oracle'` và chạy đúng stages của Oracle.
     - Không set `AUTOMIG_DB_PROVIDER`, tạo nhánh `oracle` hoặc `postgres/test` → kiểm tra router tự chọn đúng file tương ứng.
     - Chạy trên nhánh `main` không set `AUTOMIG_DB_PROVIDER` → kiểm tra router fallback về `jenkins/Jenkinsfile.all` chạy cả 2 DB.
