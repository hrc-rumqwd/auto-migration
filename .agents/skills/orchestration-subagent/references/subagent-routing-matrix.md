# Subagent Routing & Capability Matrix

This reference documents the capabilities, configurations, trigger criteria, mandatory context requirements, and output contracts for all subagents in the 315HealthCare ecosystem.

---

## 1. explorer-subagent

- **Configuration**: `.agents/agents/explorer-subagent.md`
- **Model**: `flash`
- **Default Tools**: `search`, `usages`, `problems`, `changes`, `testFailure`
- **Execution Mode**: Strictly read-only

### When to Dispatch (Triggers)
- Finding relevant files, symbol usages, implementations, or dependencies across unknown areas of the repo.
- Mapping out where a feature, service, or domain model is used across `Controllers/`, `Services/`, `Repositories/`, or `GenericCoreCodeBase/`.
- Investigating blast radius of a prospective refactor.

### When NOT to Dispatch (Anti-Triggers)
- When the exact file paths and line numbers are already known (read directly instead).
- Writing code, editing files, or running build commands (the agent has no write tools).
- Web research or documentation browsing.

### Mandatory Context to Feed
1. The specific symbol, interface, class, or domain concept to search.
2. The architectural area or domain boundary (e.g., `BenhNhan`, `TonKho`, `CaLamViec`).
3. The specific question to answer (e.g., "Find all callers of `GetPatientShiftDetailsAsync`").

### Expected Output Contract
The agent strictly adheres to:
1. `<analysis>...</analysis>` block before tool usage.
2. Parallel initial search batch (`multi_tool_use.parallel` with 3-10 queries).
3. Final `<results>` block containing:
   - `<files>`: List of absolute file paths with 1-line relevance notes and key symbols.
   - `<answer>`: Concise explanation of the mechanism and data flow.
   - `<next_steps>`: 2-5 actionable next steps for the Conductor.

### Conductor Verification Checklist
- [ ] Are all reported file paths real and valid in the workspace?
- [ ] Did the search identify concrete callers/implementations rather than assumptions?
- [ ] Does `<next_steps>` provide actionable paths for `dotnet-core-expert` or `debugger`?

---

## 2. dotnet-core-expert

- **Configuration**: `.agents/agents/dotnet-core-expert.md`
- **Model**: `flash` (or `pro` for intricate domain refactoring)
- **Default Tools**: `Read`, `Write`, `Edit`, `Bash`, `Glob`, `Grep`
- **Execution Mode**: Read/Write within modular monolith

### When to Dispatch (Triggers)
- Implementing, refactoring, or optimizing backend features in .NET 8 / C# 12.
- Writing or refactoring API controllers (`BaseApiController`), services, repositories, or background jobs (Quartz.NET).
- Authoring in-memory unit tests in `315HealthCareProject.UnitTests/`.
- Implementing Dapper or EF Core queries with strict parameterization.

### When NOT to Dispatch (Anti-Triggers)
- Frontend React / UI work.
- Authoring raw database migration DDL scripts (use Oracle migration workflow).
- Pure exploratory file searching (use `explorer-subagent` first).

### Mandatory Context to Feed
1. Target module domain (e.g., `BenhNhan`, `TonKho`, `HoaDonDienTu`) and domain conventions.
2. Specific interfaces to implement or modify (`Services/Interface/`).
3. Core rules: `AGENTS.md` (no raw SQL interpolation, two-tier validation, `Id` vs `ID` casing).
4. Unit testing requirements: 100% in-memory with zero DB/Redis dependencies.

### Expected Output Contract
1. Source code changes conforming to C# 12 / .NET 8 idioms (collection expressions, primary constructors).
2. DTO contracts adhering to `Id` casing and two-tier validation.
3. Matching unit tests named `<Method>_<Scenario>_<ExpectedBehavior>`.
4. Confirmation that code compiles with zero warnings.

### Conductor Verification Checklist
- [ ] Does every C# member use `Id` / `<Name>Id` casing (no `ID`)?
- [ ] Are all Dapper / EF Core queries parameterized (`:param`) without string interpolation?
- [ ] Is two-tier validation implemented (request guard clauses + post-query defensive checks)?
- [ ] Are unit tests 100% in-memory (mocks for `IBenhNhanService`, `ICacheService`)?
- [ ] Did `dotnet build` succeed with 0 warnings?

---

## 3. debugger

- **Configuration**: `.agents/agents/debugger.md`
- **Model**: `flash`
- **Default Tools**: `Read`, `Write`, `Edit`, `Bash`, `Glob`, `Grep`
- **Execution Mode**: Diagnostic and surgical fix

### When to Dispatch (Triggers)
- Investigating runtime errors, exceptions, stack traces, and unhandled 500s.
- Diagnosing race conditions, deadlocks, cache invalidation bugs, or memory leaks.
- Identifying why a test fails in `315HealthCareProject.UnitTests/`.
- Determining the root cause of silent data mismatches.

### When NOT to Dispatch (Anti-Triggers)
- Broad codebase exploration without an error or bug symptom (use `explorer-subagent`).
- Implementing new greenfield features (use `dotnet-core-expert`).
- Writing general documentation or test plans (use `qa-expert`).

### Mandatory Context to Feed
1. Exact error message, exception type, and stack trace.
2. Reproduction steps or triggering input payload.
3. Suspected files or modules.
4. Recent relevant changes or commits.

### Expected Output Contract
1. Root cause explanation (concrete mechanism that failed).
2. Minimal reproduction scenario.
3. Surgical patch resolving the issue.
4. Verification step proving the fix works with no side effects.

### Conductor Verification Checklist
- [ ] Is the root cause empirically proven rather than guessed?
- [ ] Does the fix avoid touching unrelated code (surgical fix)?
- [ ] Did the subagent verify that the failure no longer occurs?
- [ ] Are no new warnings or regressions introduced?

---

## 4. surgeon-reviewer

- **Configuration**: `.agents/agents/surgeon-reviewer.md`
- **Model**: `inherit` (or `pro`)
- **Default Tools**: `Read`, `Grep`, `Glob`, `Bash`
- **Execution Mode**: Read-only diff audit

### When to Dispatch (Triggers)
- Pre-merge review of code changes, pull requests, or diffs.
- Blast radius analysis on modified interfaces or shared service methods.
- Auditing AI-generated backend code for hidden edge-case failures.

### When NOT to Dispatch (Anti-Triggers)
- Checking code style, formatting, or naming tastes (the surgeon is strictly anti-style-nits).
- Greenfield code generation.
- Running builds or automated tests.

### Mandatory Context to Feed
1. Git diff, list of changed files, or specific commit range.
2. Stated intent of the change (what the feature/fix was supposed to achieve).
3. Target branch context.

### Expected Output Contract
Categorized findings ranked strictly by severity tiers:
1. **WILL BREAK**: Logic errors, race conditions, unhandled exceptions, real security holes.
2. **WILL COST**: N+1 queries, unbounded memory growth, missing indexes, clock assumptions.
3. **WILL ROT**: Duplicated logic drifting apart, hidden cross-module coupling.
4. **Verdict**: Explicit `SHIP`, `SHIP WITH FIXES` (with mandatory tier listed), or `DO NOT SHIP`.

### Conductor Verification Checklist
- [ ] Did the reviewer provide a clear verdict?
- [ ] Are all reported findings accompanied by concrete triggering sequences?
- [ ] Are style, naming, and cosmetic opinions absent from the review?

---

## 5. code-auditor

- **Configuration**: `.agents/agents/code-auditor.md`
- **Model**: `flash`
- **Default Tools**: `view_file`, `grep_search`, `run_command`
- **Execution Mode**: Read-only static analysis and security audit

### When to Dispatch (Triggers)
- Auditing backend code for SQL injection, command injection, or path traversal.
- Checking for hardcoded credentials, JWT secrets, or unencrypted PII logging.
- Auditing authorization checks and role-based access control on new API endpoints.

### When NOT to Dispatch (Anti-Triggers)
- Performance profiling or query optimization (use `analyzing-dotnet-performance` or `surgeon-reviewer`).
- Implementing business logic features.

### Mandatory Context to Feed
1. Target controllers, repositories, or SQL query files.
2. Security requirements (e.g. IPMAC middleware, JWT validation, PII redaction).

### Expected Output Contract
1. List of security vulnerabilities with severity (Critical, High, Medium, Low).
2. Line-number citations for every vulnerability.
3. Actionable remediation steps with secure code examples.

### Conductor Verification Checklist
- [ ] Are all flagged vulnerabilities genuinely exploitable in the project environment?
- [ ] Are recommended remedies compliant with `AGENTS.md` parameterized queries?

---

## 6. qa-expert

- **Configuration**: `.agents/agents/qa-expert.md`
- **Model**: `flash`
- **Default Tools**: `Read`, `Grep`, `Glob`, `Bash`
- **Execution Mode**: Test planning and quality strategy

### When to Dispatch (Triggers)
- Creating comprehensive test strategies and test matrices for complex clinical features.
- Identifying edge cases, boundary conditions, and concurrency scenarios for QA testing.
- Designing API test suites and integration test plans.

### When NOT to Dispatch (Anti-Triggers)
- Implementing C# unit tests directly (use `dotnet-core-expert` for test code).
- Investigating a live exception crash (use `debugger`).

### Mandatory Context to Feed
1. Feature specification, user story, or API contract.
2. Inbound request DTOs and expected response envelopes (`ApiResponse<T>`).
3. Domain constraints (e.g. shift status invariants, inventory reservation rules).

### Expected Output Contract
1. Structured test plan with test scenarios and edge-case matrix.
2. Boundary value analysis and equivalence partitions.
3. Acceptance criteria verification checklist.

### Conductor Verification Checklist
- [ ] Does the test matrix cover error paths, null guards, and boundary limits?
- [ ] Are healthcare-specific scenarios (e.g. overlapping shifts, depleted stock) accounted for?

---

## 7. business-analyst

- **Configuration**: `.agents/agents/business-analyst.md`
- **Model**: `claude-sonnet-4-6` / `pro`
- **Default Tools**: `Read`, `Write`, `Edit`, `Glob`, `Grep`, `WebFetch`, `WebSearch`
- **Execution Mode**: Requirements elicitation and domain workflow mapping

### When to Dispatch (Triggers)
- Clarifying complex healthcare business workflows (e.g., patient reception to prescription to invoice).
- Modeling BPMN process flows, state transitions, and business rule matrices.
- Performing FIT/GAP analysis between stakeholder requirements and current codebase capabilities.

### When NOT to Dispatch (Anti-Triggers)
- Technical C# refactoring or backend implementation.
- Debugging unit test failures.

### Mandatory Context to Feed
1. User requirements, clinical workflow descriptions, or problem statements.
2. Existing domain terminology mapping (Vietnamese business entities).
3. Current system boundaries and external integrations (e.g. ZNS, HoaDonDienTu).

### Expected Output Contract
1. Clear functional specifications and process workflow diagrams (Mermaid format).
2. Traceable requirements matrix with acceptance criteria.
3. Gap analysis comparing current behavior vs. required behavior.

### Conductor Verification Checklist
- [ ] Are domain entities consistent with existing Vietnamese tables and models?
- [ ] Is the business logic verified against actual code/DB schemas before drawing conclusions?

---

## 8. Built-in Subagents (Antigravity Core)

| Subagent | Role & Best Use Case |
|---|---|
| `browser` | Live visual verification, DOM inspection, running UI flows via Chrome DevTools. |
| `research` | Read-only survey of general codebase or documentation without polluting parent context. |
| `self` | Full conductor clone for parallelized multi-file execution requiring standard parent tools. |
