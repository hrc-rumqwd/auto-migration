---
name: orchestration-subagent
description: Orchestrate, route, and supervise specialized subagents for complex workflows. USE FOR: selecting the correct subagent (dotnet-core-expert, explorer-subagent, surgeon-reviewer, code-auditor, debugger, qa-expert, business-analyst), distilling mandatory context, dispatching parallel or concurrent tasks, enforcing anti-hallucination guardrails, and validating or correcting subagent outputs before integration. DO NOT USE FOR: trivial single-step tasks that the main agent can execute directly without delegation.
---

# Subagent Orchestration & Supervision Skill

A comprehensive operational framework guiding the primary agent (acting as the **Conductor**) to route, instruct, parallelize, and validate specialized subagents within the 315HealthCare ecosystem.

---

## When to Use

- Breaking down a complex or multi-phase task across specialized domain agents.
- Delegating deep codebase exploration, backend feature implementation, bug root-cause analysis, pre-merge reviews, security audits, test planning, or business process modeling.
- Preparing concise, mandatory domain context and feeding it to subagents without polluting token limits.
- Dispatching multiple subagents concurrently (fan-out / fan-in) and managing asynchronous reactive wakeups.
- Enforcing grounding, strict project rules (`AGENTS.md`, `csharp-backend-review`), and anti-hallucination constraints on subagents.
- Reviewing, validating, and issuing corrective feedback loops on subagent deliverables before final integration.

## When Not to Use

- Single-step direct actions: reading a known file, executing a single shell command, or editing a single line.
- Trivial questions easily answered from the active turn context.
- Delegating to a subagent when the task belongs strictly to the user or an external human decision.

---

## Core Orchestration Principles

```
 ┌─────────────────────────────────────────────────────────────┐
 │                  Main Agent (Conductor)                     │
 └──────┬───────────────────────┬───────────────────────┬──────┘
        │ 1. Mandatory Context  │ 1. Mandatory Context  │
        ▼                       ▼                       ▼
 ┌───────────────┐       ┌───────────────┐       ┌───────────────┐
 │ Subagent A    │       │ Subagent B    │       │ Subagent C    │
 │ (Exploration) │       │ (Backend Dev) │       │ (QA / Review) │
 └──────┬────────┘       └──────┬────────┘       └──────┬────────┘
        │ 2. Deliverable        │ 2. Deliverable        │ 2. Deliverable
        ▼                       ▼                       ▼
 ┌─────────────────────────────────────────────────────────────┐
 │      Conductor Verification & Closed-Loop Validation        │
 │  [Fact Check] ➔ [AGENTS.md Check] ➔ [Build/Test Verification]│
 └──────────────────────────────┬──────────────────────────────┘
                                │ (Pass: Integrate / Fail: Correct)
                                ▼
```

1. **The Conductor Owns the Outcome**: Subagents are specialized workers. The Conductor retains ultimate accountability for system architecture, correctness, and user satisfaction. Never blindly accept subagent results.
2. **Minimal Sufficient Context**: Pass only the necessary files, schema snippets, business rules, and constraints. Never dump raw chat histories or unparsed multi-megabyte files into subagent prompts.
3. **Strict Grounding & Anti-Hallucination**: Subagents must ground every claim in verifiable artifacts (file paths, line numbers, test outputs, or database queries). Prohibit speculative assumptions.
4. **Asynchronous Parallelism**: Launch independent subagent tasks simultaneously. Leverage reactive messaging; never loop or poll.
5. **Two-Way Closed-Loop Verification**: Review all subagent outputs against `AGENTS.md`, codebase realities, and build/test gates. Issue targeted correction prompts when standards are unmet.

---

## Subagent Taxonomy & Logical Role Mapping

Match the incoming task type to the appropriate subagent based on this routing matrix:

| Task Domain | Target Subagent | Key Capabilities & Responsibility | Recommended Model |
|---|---|---|---|
| **Codebase Search & Topology** | `explorer-subagent` | Rapid, read-only discovery of symbols, file usages, and dependencies using parallel search first. Returns structured `<results>` block. | `flash` |
| **Backend Implementation** | `dotnet-core-expert` | .NET 8 / C# 12, Modular Monolith, Oracle EF Core & Dapper, Quartz jobs, SignalR, in-memory zero-DB unit tests, `csharp-backend-review` compliance. | `flash` / `pro` |
| **Bug Diagnosis & Reproduction** | `debugger` | Root cause analysis, exception & stack trace diagnosis, race conditions, memory leaks, minimal reproduction steps, and surgical fixes. | `flash` |
| **Blast Radius Code Review** | `surgeon-reviewer` | Diff-first, ruthlessly prioritized review for correctness under load. Categorizes findings into `WILL BREAK`, `WILL COST`, `WILL ROT` with a binary `SHIP`/`DO NOT SHIP` verdict. | `inherit` / `pro` |
| **Security & Vulnerability Audit** | `code-auditor` | Static analysis, SQL injection checks, unvalidated inputs, hardcoded secrets, PII leakage, and permission flaws. | `flash` |
| **QA & Test Strategy** | `qa-expert` | Comprehensive test strategy, edge-case matrices, integration/API testing plans, and quality metrics tracking. | `flash` |
| **Business Requirements & Workflow** | `business-analyst` | Requirements elicitation, BPMN process flows, clinic domain rule mapping (BenhNhan, TonKho, TiemChung), and gap analysis. | `claude-sonnet-4-6` / `pro` |
| **Web UI & Browser Automation** | `browser` | Chrome DevTools interaction for live DOM inspection, UI workflows, and visual verification. | Built-in |
| **Heavy Isolated Workflow** | `self` | Full conductor clone for independent execution requiring full toolset in an isolated context. | `inherit` |

For deep subagent characteristics, see [Subagent Routing Matrix](references/subagent-routing-matrix.md).

---

## The 4-Step Orchestration Lifecycle

Follow these four steps whenever delegating work:

```
[Phase 1: Context Distillation] ➔ [Phase 2: Guarded Dispatch & Parallelism]
     ➔ [Phase 3: Conductor Multi-Tasking] ➔ [Phase 4: Validation & Feedback Loop]
```

### Phase 1: Context Distillation (Prepare the Brief)

Before calling `invoke_subagent`, the Conductor must summarize mandatory context into a clean brief containing:

1. **Objective & Scope**: Exactly what must be accomplished and which files/modules are in scope.
2. **Domain & Technical Context**: Vietnamese domain terms (`BenhNhan`, `TonKho`, `CaLamViec`), architecture layers (`Services/`, `Repositories/`, `DTO/`), and connection names (`OracleDBConnection`).
3. **Mandatory Rules & Constraints**:
   - `AGENTS.md` verification before conclusion.
   - Identifier casing: `Id` / `<Name>Id` only (no uppercase `ID` in C# members).
   - SQL safety: parameterized Dapper/EF queries (`:param`), zero string interpolation.
   - Two-tier validation (inbound request guards + post-query defensive checks).
   - Read-only queries use `.AsNoTracking()`.
   - Unit tests must be 100% in-memory with zero database or Redis dependencies.
4. **Input Artifacts**: Absolute file paths, symbol names, or log snippets.
5. **Output Contract**: The exact structure expected (e.g. diffs, markdown table, or XML tags).

---

### Phase 2: Guarded Dispatch & Parallelism

When launching subagents:

#### 1. Anti-Hallucination Guardrails
Inject these non-negotiable guidelines into the subagent's prompt:
- **Cite or Halt**: Every finding or modification must reference concrete file paths and line numbers.
- **No Speculative Predictions**: If an interface or DB column is unknown, state that it is unknown or inspect it; do not invent mock schemas or hypothetical behaviors.
- **Boundaries**: Strictly forbid modifying files or architectural layers outside the specified module.

#### 2. Parallelism & Workspace Mode Selection
When multiple sub-tasks are independent, dispatch them in parallel:
- **Parallel Dispatch**: Call `invoke_subagent` for each task within the same turn.
- **Workspace Modes**:
  - `inherit` (Default): Read-only exploration, analysis, or sequential implementation.
  - `share`: For concurrent agents authoring or compiling code simultaneously in shared worktrees.
  - `branch`: For speculative bug fixes or experimental refactoring that require isolated git branches.

See [Prompt Templates](references/prompt-templates.md) for ready-to-use dispatch prompts.

---

### Phase 3: Conductor Multi-Tasking (No Polling)

While subagents execute in the background:
- **Event-Driven Resumption**: The messaging system wakes the Conductor automatically when subagents complete or send messages. **Never run polling loops, sleeps, or status-checking commands.**
- **Concurrent Conductor Tasks**: The Conductor can perform local preparations (e.g., scaffolding test suites, reviewing related documentation, preparing downstream pipeline steps) in the current turn before yielding.
- **Yielding**: When no further immediate actions remain, end the turn with zero tool calls to wait for reactive notifications.

---

### Phase 4: Validation, Review & Closed-Loop Feedback

When a subagent returns its response, the Conductor must run the **Four-Gate Validation Protocol**:

```
[Gate 1: Contract Check] ➔ [Gate 2: Reality & Fact Check]
    ➔ [Gate 3: Rule Compliance] ➔ [Gate 4: Build & Test Gate]
```

#### Gate 1: Contract & Completeness Check
- Did the subagent provide all requested deliverables?
- Is the output in the requested format (e.g., structured `<results>`, findings table, patch)?

#### Gate 2: Reality & Fact Check
- Verify claimed file paths, line numbers, and symbols directly in the codebase.
- Did the subagent make unsubstantiated claims or hallucinatory assumptions?

#### Gate 3: Project Rules Compliance (`AGENTS.md` & `csharp-backend-review`)
- **Identifier Casing**: Verify no uppercase `ID` properties were introduced (`UserId`, not `UserID`).
- **SQL Parameterization**: Verify no `FromSqlRaw($"...")` or unescaped Dapper strings.
- **Query Hygiene**: Check for `.AsNoTracking()` on read queries and verify no queries run inside loops (`foreach`, `while`).
- **Two-Tier Validation**: Ensure input validation exists on DTOs and defensive null/state checks exist post-query.
- **Constants & Enums**: Ensure enums are in `Enums/` and constants live with the owning concept.

#### Gate 4: Build & Test Gate (For Code Changes)
- Execute `dotnet build` sandboxed to confirm clean compilation with zero warnings.
- Run unit tests in `315HealthCareProject.UnitTests/` to confirm 100% in-memory success.

---

### Handling Validation Outcomes

```
                    ┌─────────────────────────┐
                    │ Subagent Response Check │
                    └────────────┬────────────┘
                                 │
                 ┌───────────────┴───────────────┐
                 │                               │
           [All Gates Pass]             [Any Gate Fails]
                 │                               │
                 ▼                               ▼
       ┌──────────────────┐           ┌────────────────────┐
       │     APPROVE      │           │   REJECT & FIX     │
       │ Integrate Output │           │ Send Targeted Fix  │
       │ Advance Pipeline │           │ via `send_message` │
       └──────────────────┘           └────────────────────┘
```

#### If Gate Fails (Correction Protocol):
Do **not** redo the entire work yourself immediately if the subagent was close. Send a structured correction message via `send_message` with:
1. **The Exact Flaw**: Specify the file path, line number, and incorrect snippet.
2. **The Rule Violated**: Quote the specific constraint (e.g., `AGENTS.md Rule 4: Parameterization required`).
3. **Required Remedy**: Provide exact direction for the fix.
4. **Scope Constraint**: Instruct the subagent to change *only* the flagged issue without side effects.

*Example Correction Message:*
```markdown
Correction required in `Services/BenhNhanService.cs#L45`:
- Rule Violation: AGENTS.md Identifier Casing. The property `PatientID` violates canonical naming.
- Remedy: Rename `PatientID` to `PatientId` in `PatientResponseDto` and update mapping in `BenhNhanService`.
- Constraint: Do not alter existing database column mappings or other DTO properties.
```

---

## Orchestration Anti-Patterns & Common Pitfalls

| Anti-Pattern | Why It Fails | Conductor Correction |
|---|---|---|
| **Context Dumping** | Pasting 500 lines of irrelevant code overflows context and distracts subagents. | Distill context to essential interfaces, DTOs, and constraints. |
| **Blind Acceptance** | Subagents may generate subtle bugs, unparameterized SQL, or wrong Id casing. | Run the 4-Gate Validation Protocol on every deliverable. |
| **Polling Loop** | Calling `sleep` or checking status in loops wastes quota and turns. | Rely on reactive wakeups. Stop calling tools when waiting. |
| **Premature Coding** | Dispatching `dotnet-core-expert` before locating files or requirements. | Dispatch `explorer-subagent` or `business-analyst` first. |
| **Vague Guardrails** | Giving open-ended prompts like "fix this bug" leads to speculative edits. | Specify reproduction steps, target files, and strict non-goals. |
| **Ignoring Subagent Skills** | Writing .NET code using generic prompts instead of the specialized agent. | Route to `dotnet-core-expert` which has built-in `csharp-backend-review` standards. |

---

## Validation Checklist for the Conductor

Before closing any orchestrated task, verify:

- [ ] Target subagent was selected based on domain taxonomy (not arbitrary choice).
- [ ] Prompt provided distilled mandatory context (interfaces, rules, constraints).
- [ ] Anti-hallucination guardrails were explicitly stated in the brief.
- [ ] Subagent deliverables were verified against actual files and lines.
- [ ] Code modifications adhere 100% to `AGENTS.md` and `csharp-backend-review`.
- [ ] Unit tests pass in-memory with zero database or Redis dependencies.
- [ ] If subagent made errors, a closed-loop correction was executed and verified.

---

## References

- [Subagent Routing Matrix](references/subagent-routing-matrix.md) — Comprehensive taxonomy of all available subagents, capabilities, and contracts.
- [Prompt Templates & Archetypes](references/prompt-templates.md) — Production-ready prompt skeletons for dispatching and correcting subagents.
