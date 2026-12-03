# Subagent Prompt Templates & Archetypes

This reference provides production-ready prompt skeletons that the Conductor can adapt when dispatching subagents. Each template encapsulates mandatory context, strict anti-hallucination guardrails, and explicit output contracts.

---

## 1. Explorer Subagent Dispatch Template

Use when discovering files, symbols, or dependencies across unfamiliar modules.

```markdown
Find files, usages, dependencies, and context related to: [SPECIFIC SYMBOL OR FEATURE]

### Goal:
[Explain concisely what you need to understand or locate]

### Target Scope:
- Target Domain/Module: [e.g., BenhNhan, TonKho, CaLamViec, HRM]
- Suspected Directories: [e.g., Controllers/, Services/, DTO/]

### Guardrails (Strict):
1. Read-only operation: do NOT edit files or run shell commands.
2. Output intent analysis in `<analysis>...</analysis>` before calling tools.
3. Your FIRST tool action MUST launch 3-10 parallel searches (`multi_tool_use.parallel`).
4. Final response must strictly be wrapped in `<results><files>...</files><answer>...</answer><next_steps>...</next_steps></results>`.
5. Cite absolute file paths and key symbols; do NOT guess or speculate on file contents without reading.
```

---

## 2. .NET Core Expert Dispatch Template

Use when writing, refactoring, or optimizing backend features and in-memory unit tests.

```markdown
Implement [FEATURE NAME] for the [DOMAIN MODULE] domain in .NET 8 / C# 12.

### Mandatory Context:
- Domain: [e.g., BenhNhan / TonKho / CaLamViec]
- Target Files / Interfaces:
  * Service Interface: [path to IFeatureService.cs]
  * Implementation: [path to FeatureService.cs]
  * Controller: [path to FeatureController.cs]
  * DTOs: [path to DTO directory]
- Related Schema / DB:
  * Table: [e.g., BENHNHAN, TONKHO_CHITIET]
  * Connection: [e.g., OracleDBConnection]

### Architectural & Coding Guardrails (AGENTS.md & csharp-backend-review):
1. Member Casing: Use `Id` / `<Name>Id` casing only for all properties and DTOs (NEVER uppercase `ID`).
2. SQL Safety: All Dapper queries MUST use parameterized arguments (`:paramName`). Zero string interpolation.
3. Two-Tier Validation:
   - Tier 1: Inbound request guard clauses and DTO validation.
   - Tier 2: Post-query defensive null and state invariant checks.
4. Read Queries: Enforce `.AsNoTracking()` on all read operations.
5. Zero N+1 Queries: Never run queries inside loops; batch load where necessary.
6. Enums & Constants: Place enums in `Enums/` folder. Constants live with the owning class (no generic `Utils.cs`).
7. Unit Tests:
   - Add unit tests under `315HealthCareProject.UnitTests/`.
   - Name tests: `<Method>_<Scenario>_<ExpectedBehavior>`.
   - Tests MUST be 100% in-memory with zero live DB or Redis dependencies.

### Output Contract:
1. Provide the exact code modifications or patches.
2. Provide the corresponding unit tests in `315HealthCareProject.UnitTests/`.
3. Confirm that the implementation compiles cleanly with zero warnings.
```

---

## 3. Debugger Dispatch Template

Use when diagnosing an exception, bug, or test failure.

```markdown
Diagnose and resolve the following issue: [BRIEF ISSUE DESCRIPTION]

### Symptoms & Error Details:
- Exception / Error: [Insert exact exception message or HTTP 500 error]
- Stack Trace / Logs:
  ```
  [Insert stack trace or log excerpt]
  ```
- Triggering Request / Scenario: [Insert request payload or reproduction steps]

### Context & Suspected Areas:
- Suspected Files: [file1.cs, file2.cs]
- Recent Changes: [Describe any recent edits or commits]

### Guardrails (Strict):
1. Falsify Hypotheses: Empirically prove the root cause by tracing the call stack before patching.
2. Surgical Fix: Modify ONLY the minimal code required to fix the root cause. Avoid broad refactorings.
3. Validate Fix: Verify that the issue is reproduced and eliminated without regressions.
4. AGENTS.md Compliance: Ensure any modified query remains fully parameterized.

### Output Contract:
1. Root Cause: One-paragraph diagnosis of what failed, why, and under what condition.
2. Minimal Reproduction: The exact minimal scenario reproducing the issue.
3. Surgical Patch: The precise code fix.
4. Verification: How the fix was confirmed.
```

---

## 4. Surgeon Reviewer Dispatch Template

Use for diff-first, blast-radius code reviews before merging.

```markdown
Perform a ruthlessly prioritized code review of the following change set: [FEATURE / PR NAME]

### Change Intent:
[Explain in 1-2 sentences what this change is attempting to do]

### Files Changed:
- [path/to/file1.cs]
- [path/to/file2.cs]
- [path/to/test.cs]

### Review Constraints & Guardrails:
1. Read the diff completely before reading surrounding code.
2. Trace callers and callees only far enough to validate or falsify suspicions.
3. Report ONLY survivors that answer: "If this code ships as-is, what concretely goes wrong, for whom, and how bad is it?"
4. STRICTLY FORBIDDEN: Reporting style, formatting, naming, or "I would have written it differently".
5. Categorize findings into the three fixed tiers:
   - WILL BREAK (bugs, race conditions, crashes)
   - WILL COST (N+1 queries, memory growth, missing indexes)
   - WILL ROT (duplicated logic, hidden coupling)
6. Deliver a clear final verdict: `SHIP`, `SHIP WITH FIXES` (specify tier), or `DO NOT SHIP`.
```

---

## 5. Code Auditor Dispatch Template

Use for security audits and vulnerability checks.

```markdown
Audit the following files/endpoints for security vulnerabilities and data safety: [TARGET SCOPE]

### Target Files:
- [path/to/Controller.cs]
- [path/to/Repository.cs]

### Audit Focus Areas:
1. SQL Injection: Verify every query uses Oracle parameters (`:param`). Check for string concatenation in raw SQL.
2. Input Validation: Check that all external inputs are sanitized and bounds-checked.
3. Authorization & Permissions: Ensure endpoints require proper authentication / roles.
4. PII Protection: Verify that patient names, phone numbers, and diagnoses are NOT logged at `Information` level.
5. Secrets Hygiene: Ensure no hardcoded passwords, private keys, or API tokens exist.

### Output Contract:
Deliver findings in a table with columns: `Severity | File:Line | Vulnerability | Impact | Remediation`.
```

---

## 6. QA Expert Dispatch Template

Use for test planning and QA edge-case matrix design.

```markdown
Create a comprehensive test plan and edge-case matrix for: [FEATURE NAME]

### Context & Specification:
- Feature Summary: [Describe feature behavior and user flow]
- API Contracts: [Request/Response DTO signatures]
- Domain Rules: [State transitions, valid/invalid constraints]

### Deliverables Required:
1. Test Strategy Overview (approach, levels of testing).
2. Comprehensive Test Matrix:
   - Happy path scenarios
   - Boundary value analysis (min, max, overflow)
   - Equivalence partitions (valid vs invalid formats)
   - Concurrency & race condition scenarios (e.g. double submit, simultaneous shift close)
   - Negative test cases & error response validation (`ApiResponse<T>` with errors)
3. Acceptance criteria checklist for release readiness.
```

---

## 7. Business Analyst Dispatch Template

Use for clinical domain workflows, BPMN diagrams, and requirement gap analysis.

```markdown
Analyze the business process and define functional requirements for: [CLINIC WORKFLOW]

### Business Context:
- Domain Area: [e.g., BenhNhan reception, ThuocVatTu dispensing, TiemChung scheduling]
- Business Goal: [Describe operational outcome desired]
- Stakeholders: [Doctors, Nurses, Cashiers, Pharmacy staff]

### Deliverables Required:
1. End-to-end Process Flow Diagram (using Mermaid flowchart).
2. Functional Requirements Table: `ID | Requirement | Business Rule | Priority | Acceptance Criteria`.
3. Gap Analysis: Compare proposed requirements against existing system capabilities in [suspected module].
4. Traceability to Vietnamese domain entities (`BenhNhan`, `PhieuThu`, `CaLamViec`).
```

---

## 8. Closed-Loop Corrective Feedback Template

Use via `send_message` when a subagent's response fails one of the validation gates.

```markdown
Review Feedback — Corrections Required Before Approval

Your deliverable failed Gate [X: e.g. Gate 3 - Project Rules Compliance]:

### 1. Specific Flaw Identified:
- File & Line: `[e.g., Services/CaLamViecService.cs#L88]`
- Current Code:
  ```csharp
  [Insert erroneous snippet]
  ```
- Issue: [Describe the defect, e.g. "Raw string interpolation used in Dapper query; uppercase ID casing in DTO"]

### 2. Violated Project Standard:
- Rule: [e.g., AGENTS.md Rule 4 (Strict Parameterization) & csharp-backend-review Step 2 (Id Casing)]

### 3. Required Remedy:
- [Specify exact required change, e.g., "Parameterize the query using `:caLamViecId` with dynamic parameters object, and rename property `ShiftID` to `ShiftId`."]

### 4. Boundary Constraint:
- Make ONLY this correction. Do not refactor unrelated methods or change surrounding logic.
- Verify that `dotnet build` compiles cleanly before replying.
```

---

## 9. Parallel Fan-Out Dispatch Pattern (Single-Turn Execution)

When a task requires multiple subagents simultaneously, call them together in one turn:

```
Turn N:
  Call invoke_subagent(
    TypeName: "explorer-subagent",
    Role: "Dependency Mapper",
    Prompt: "[Template 1 filled for search]",
    Workspace: "inherit"
  )
  Call invoke_subagent(
    TypeName: "business-analyst",
    Role: "Workflow Analyst",
    Prompt: "[Template 7 filled for clinical flow]",
    Workspace: "inherit"
  )
  (Stop calling tools; wait for reactive wakeups)
```
