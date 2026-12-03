---
name: csharp-backend-review
description: Review, author, and refactor C# and .NET backend code, APIs, tests, and contracts for consistency, testability, and clean architecture. USE FOR: reviewing or writing C# controllers, API routes, DTOs, unit tests and test naming, enums, constants, options and configurations, Id casing (Id vs ID), two-tier validation (input and post-query), and eliminating hard-coded business values. DO NOT USE FOR: frontend UI review, CSS styling, or raw database migration authoring.
---

# C# Backend Review & Quality Guide

A specialized skill for authoring, refactoring, and reviewing backend C#/.NET code. This skill enforces architectural discipline, consistent naming conventions, contract integrity, two-tier validation, and eliminates magic/hard-coded values.

---

## When to Use

- Writing, refactoring, or reviewing C#/.NET controllers, services, repositories, or background jobs.
- Designing or auditing API routes, operation names, request/response DTOs, and contracts.
- Defining or organizing enums, constants, options, and configurations.
- Writing or reviewing unit test suites, test cases, and test naming conventions.
- Verifying property casing (`Id` vs `ID`), member naming (`_camelCase`, `PascalCase`), and nullability.
- Auditing validation logic on incoming requests and post-query external/database results.

## When Not to Use

- Frontend / UI work (React, Blazor WebAssembly, Vue, HTML/CSS).
- Writing raw Oracle DDL/DML SQL scripts (see `DatabaseScripts/` migration workflow in `AGENTS.md`).
- Simple non-code text edits or prose documentation (use `first-read`).

---

## Pre-Execution Context Loading

Before executing any review or refactoring task:

1. **Load Project Context**: Read `AGENTS.md` and inspect the project structure (`Controllers/`, `Services/`, `Repositories/`, `DTO/`, `Enums/`, `Job/`, `315HealthCareProject.UnitTests/`).
2. **Acknowledge Domain Conventions**: Respect Vietnamese domain terminology for business models (e.g., `BenhNhan`, `ThuocVatTu`, `TonKho`, `PhieuThu`) while keeping infrastructure concepts in standard English.
3. **Respect Core Base Classes**: Use existing abstractions (`BaseApiController`, `ApiResponse<T>`, `CoreApiResponse`) rather than inventing custom response wrappers.

---

## Core Review Rules & Workflow

Follow this 8-step review workflow for every backend C# change:

```
[1. Check Existing Code] ➔ [2. Member & Id Casing] ➔ [3. Enums & Constants] ➔ [4. Eliminate Magic Values]
           ➔ [5. Two-Tier Validation] ➔ [6. API Route & Contract] ➔ [7. Test Naming] ➔ [8. Async & Safety]
```

---

### Step 1: Search for Existing Equivalents First

**Rule:** Never write a new helper, conversion, extension, or factory method without first searching the existing codebase.

- Check `GenericCoreCodeBase/`, `Common/`, `Extensions/`, and existing service interfaces.
- If a helper already exists, reuse it or enhance it in place.
- Do not introduce duplicate utilities or parallel extension methods with slightly different names.

---

### Step 2: Canonical Member & Identifier Casing

**Rules:**

| Member Type | Casing Rule | Example |
|---|---|---|
| **Identifier properties** | **`Id` / `<Name>Id` only** | `UserId`, `PatientId`, `ClinicShiftId`, `Id` |
| **Legacy DB column mapping** | Uppercase `...ID` allowed **only** in attributes | `[Column("ID")]`, `[Column("MABACSI")]` |
| **Private constants** | `PascalCase` | `private const int MaxRetryAttempts = 3;` |
| **Private fields** | `_camelCase` | `private readonly ILogger<T> _logger;` |
| **Parameters & locals** | `camelCase` | `patientId`, `filterOptions`, `dbContext` |
| **Public properties / methods** | `PascalCase` | `GetPatientByIdAsync`, `TotalAmount` |

> ❌ **FORBIDDEN:** Adding `ID`, `StaffID`, `AdminResourceID`, `ARGID`, or any uppercase `...ID` in new/refactored C# models, DTOs, entities, read models, or message queue items.
>
> ⚠️ **EXCEPTION:** Preserve uppercase `...ID` only inside `[Column("...")]`, raw SQL projections, or explicit ORM/AutoMapper mapping metadata.

See [Naming and Casing Reference](references/naming-and-casing.md) for detailed examples.

---

### Step 3: Enum & Constant Placement

**Rules:**

1. **Top-Level Domain Enums:**
   - Must live in an `Enums/` directory inside the owning module, domain folder, or root `Enums/`.
   - Never leave top-level reusable enums floating in root namespaces or service folders.
   - Keep an enum outside `Enums/` **only** if it is strictly local to a single class/file and private or internal to that file's contract.

2. **Constants Organization:**
   - Constants must live with the owning concept/class (e.g., inside the service, configuration, or domain entity that owns the business concept).
   - **Never** create broad dumping-ground files named `Constants.cs`, `Utils.cs`, or generic `Common.cs`.

---

### Step 4: Eliminate Hard-Coded Business Values

**Rule:** Code must be free of magic numbers, hard-coded URLs, branch codes, discount amounts, and static business strings.

- **Business States / Categories:** Map to strongly-typed `Enums` with XML docstrings.
- **Environment & Service URLs:** Map to `appsettings.json` sections loaded via `IOptions<TOptions>` or `IOptionsSnapshot<TOptions>`.
- **System Constraints (e.g. thresholds, timeouts):** Define as named `private const` or configurable options.

---

### Step 5: Enforce Two-Tier Validation

Every operation must implement validation at two distinct checkpoints:

#### Tier 1: Inbound Request Validation (Pre-Execution)
- Validate incoming API requests before executing business logic:
  - Required fields and non-null guarantees.
  - Value ranges (e.g., pagination `pageIndex >= 1`, `pageSize` between 1 and 100).
  - String formats (email, phone, dates, GUIDs).
  - Use data annotations, FluentValidation, or guard clauses returning 400 Bad Request.

#### Tier 2: Post-Query Defensive Validation (Post-Fetch)
- Validate data immediately after retrieving it from the database or an external API:
  - Guard against null entities (`if (patient == null) return NotFound(...)`).
  - Validate state invariants before mutating (e.g., check `IsDeleted`, shift status is `Open` before closing, inventory quantity is sufficient).
  - Never assume external services returned complete or valid payloads.

See [Validation Guidelines](references/validation-guidelines.md) for implementation patterns.

---

### Step 6: API Routes & Contract Consistency

**Rules:**

1. **RESTful Routing:**
   - Use standard HTTP verbs: `GET` (read), `POST` (create), `PUT` / `PATCH` (update), `DELETE` (remove).
   - Do not embed action verbs in route paths (e.g., use `POST api/vouchers` instead of `/api/addVoucher` or `/api/create_voucher`).
   - Use lowercase, kebab-case or standard domain nouns: `[Route("api/[controller]")]`.

2. **Unified Response Envelope:**
   - Controller actions must return `ApiResponse<T>` or `CoreApiResponse`.
   - Maintain uniform error responses `{ success: false, message: "...", errors: [...] }`.

3. **Strict DTO Separation:**
   - Never expose EF Core database entities directly in controller request or response signatures.
   - Use dedicated `<Feature>Request` and `<Feature>Response` DTOs.

---

### Step 7: Unit Test Naming & Architecture

**Rules:**

1. **Standard Test Naming Convention:**
   ```
   <UnitOfWork/Method>_<ScenarioUnderTesting>_<ExpectedBehavior>
   ```
   - *Example:* `GetBenhNhanById_WhenPatientDoesNotExist_ReturnsNotFound`
   - *Example:* `AutoDongCa_WhenActiveShiftsExceedCutoff_ClosesAllShifts`

2. **Zero-Database / Zero-Redis Unit Tests:**
   - Unit tests in `315HealthCareProject.UnitTests/` must be 100% in-memory and execute without network, Oracle DB, or Redis connections.
   - Mock all dependencies using interfaces (`IBenhNhanService`, `ICacheService`).
   - For integration tests requiring real databases, use separate designated integration test suites.

---

### Step 8: Execution Safety, Async & Nullability

- **Async/Await:** All I/O bound methods must be `async Task<T>` with `CancellationToken` forwarded. Never call `.Result` or `.Wait()`.
- **SQL Injection Prevention:** All Dapper or raw SQL queries must use parameterized arguments. String interpolation (`$"SELECT ... WHERE ID = {id}"`) is strictly prohibited.
- **Nullable Reference Types:** The project has `<Nullable>enable</Nullable>`. Do not suppress warnings using `!` without an explicit explanatory comment.
- **PII Protection:** Redact patient names, phone numbers, and medical diagnoses from `Information` logs.

---

## Review Checklist

Use this quick checklist during code generation or review:

- [ ] Existing helpers/conversions searched before creating new ones.
- [ ] Identifier properties use `Id` / `<Name>Id` (no uppercase `ID` in C# member names).
- [ ] Private `const` is `PascalCase`, private fields are `_camelCase`, locals/params are `camelCase`.
- [ ] Enums are placed in `Enums/` folder unless strictly single-file local.
- [ ] No generic dumping-ground files (`Utils.cs`, `Constants.cs`).
- [ ] No hard-coded business values, URLs, or magic strings/numbers.
- [ ] Two-tier validation implemented (request input validation + post-query defensive checks).
- [ ] API routes follow REST conventions and return `ApiResponse<T>`.
- [ ] DTOs are decoupled from EF Core entity models.
- [ ] Unit tests follow `<Method>_<Scenario>_<ExpectedBehavior>` and require no live DB/Redis.
- [ ] No `.Result` or `.GetAwaiter().GetResult()` blocking async calls.
- [ ] All database queries parameterized; zero SQL injection vulnerability.

---

## Detailed References

- [Naming and Casing Reference](references/naming-and-casing.md) — Canonical rules for `Id`, fields, and domain terms.
- [Architecture & Validation Reference](references/validation-guidelines.md) — Two-tier validation and contract safety patterns.
