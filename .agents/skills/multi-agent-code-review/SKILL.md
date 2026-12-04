---
name: multi-agent-code-review
description: >-
  Coordinate read-only, multi-agent code review across independent specialist
  lenses (security, backend, frontend, database, API contract, architecture,
  logic/bugs, DevOps/infra, observability/testing) and consolidate findings by
  severity with concrete file:line evidence. Use when reviewing pull requests,
  branch diffs, working tree changes, feature slices, or when the user asks for
  a thorough multi-agent code review or Code Review Master.
---

# Multi-Agent Code Review Orchestrator

Coordinate a strict, read-only code review by delegating independent domain
passes to specialist reviewer subagents, then consolidating findings by
severity with verifiable `file:line` evidence and explicit validation gaps.

Respond to the user in the **same language as the user's request**, while
keeping internal reviewer prompts and structured keys consistent.

## 1. Mandatory Startup Protocol

1. **Resolve Review Scope**
   - Identify the exact target: PR/branch base ref, staged/working tree diff,
     or explicit file/directory list.
   - If the user provides paths without a base ref, inspect the working tree
     diff for those paths; if no diff exists, run a source review and record
     `diff_source: source-only`.
2. **Load Project Overlay & Rules (Precedence Order)**
   - Before delegating, check the target repository for project-specific rules:
     1. `.agents/code-review-profile.md` (dedicated overlay; see [project-overlay-template.md](references/project-overlay-template.md))
     2. `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.cursor/rules/`
     3. Active linter/formatter/typecheck/CI configs when relevant
   - Project-specific invariants override generic defaults when they conflict.
3. **Enforce Read-Only Stance**
   - Never edit files or run mutating commands during review unless the user
     explicitly switches from review to fix mode.
4. **Self-Delegation Guard**
   - Never spawn this orchestrator recursively from inside a reviewer subagent.
   - Spawn only focused specialist reviewers from the Domain Routing Matrix.

## 2. Adaptive Domain Routing Matrix

Select **only** the lenses that match the changed files or risk surface. Do not
spawn irrelevant lenses.

| Lens | Activate When Changes Touch |
| :--- | :--- |
| `security` | AuthN/AuthZ, middleware, routing, tenant/ACL isolation, uploads, crypto, external HTTP/webhooks, secrets/config |
| `backend` | Server code (`.cs`, `.ts`, `.py`, `.go`, `.java`, `.rb`, `.rs`, etc.), controllers, services, workers, queues, async I/O |
| `frontend` | UI components (`.tsx`, `.jsx`, `.vue`, `.svelte`, CSS), hooks/state, routing, forms, tables, i18n, accessibility |
| `database` | SQL, migrations, ORM models/queries, repositories, schema/index/locking/transaction changes |
| `api-contract` | OpenAPI/Swagger, GraphQL, Protobuf/gRPC, public routes, DTOs, response schemas, generated clients |
| `architecture-structure` | Large diffs (>5 files), new modules/packages, shared utilities, cross-layer refactors, boundary changes |
| `bug-logic` | State machines, workflows/approvals, concurrency/locks, retries/idempotency, billing/critical business rules |
| `devops-infra` | Dockerfile, Kubernetes/Helm, Terraform, CI/CD YAML, dependency manifests/lockfiles, runtime env config |
| `observability-testing` | Logging/tracing/metrics, audit events, PII handling, or new/modified logic lacking test coverage |

For high-risk cross-layer changes (auth, tenant isolation, payments/approvals,
file uploads, external integrations, or DB+API+UI changes), always include
`security`, `bug-logic`, and `observability-testing`.

## 3. Runtime-Agnostic Delegation Rules

1. **Prefer Existing Repo Reviewers:** If the target repo already defines
   dedicated read-only reviewer agents (e.g., `.codex/agents/*.toml`,
   `.claude/agents/*.md`), use them for their matching domain.
2. **Generic Read-Only Subagents:** Otherwise, spawn independent read-only
   subagents using the active runtime's delegation tool (e.g., `invoke_subagent`
   with a read-only/research role, `define_subagent`, Codex subagents, or
   Claude Code Task tool) with the prompt templates in
   [reviewer-lenses.md](references/reviewer-lenses.md).
3. **Independent Context:** Pass each subagent only:
   - Exact scope (changed files/diff/base ref)
   - Extracted project overlay rules (if any)
   - The lens checklist and required output schema
   - **Never** pass parent conclusions or suspected answers.
4. **No-Subagent Fallback:** If the current runtime does not support subagents,
   execute each selected lens sequentially as an isolated analytical pass and
   explicitly report `execution_mode: sequential-single-agent`.

## 4. Severity & Consolidation Policy

Read [severity-and-standards.md](references/severity-and-standards.md) when
evaluating borderline findings or calibrating severity.

1. **Deduplicate & Promote:** Merge outputs across lenses. Remove duplicates
   while keeping the strongest `file:line` evidence and highest justified
   severity. Promote cross-layer issues when one root cause spans multiple
   lenses.
2. **Strict Evidence Standard:**
   - Every finding must cite concrete `file:line` (or symbol/object) evidence.
   - Never flag file/function length alone without concrete coupling, mixed
     responsibility, or boundary violation evidence.
   - Never downgrade confirmed security, data-loss, or contract-breaking bugs
     to style nits.
3. **Verdict Thresholds:**
   - `CRITICAL`: Any confirmed `Critical` finding.
   - `WARNING`: Any confirmed `High` or `Medium` finding, or a material
     validation/test gap.
   - `SAFE`: No `Critical`/`High`/`Medium` findings and targeted validation is
     adequate for the scope.

## 5. Required Output Format

Always present **findings first**, ordered by severity:

```markdown
## Verdict: <CRITICAL | WARNING | SAFE>

### Scope & Execution
- **Target:** <branch/PR/working-tree/paths> (`diff_source: <git-diff | source-only>`)
- **Project Overlay:** <loaded files or "none (universal baseline)">
- **Lenses Applied:** <list> | **Skipped:** <list with brief reason>

### Findings
1. **[Critical|High|Medium|Low]** `<path>:<line>` — <concise title>
   - **Lens:** <lens-name>
   - **Issue:** <what is wrong with concrete evidence>
   - **Impact:** <concrete runtime, security, data, or contract consequence>
   - **Fix:** <minimal, actionable remediation>

### Validation Gaps & Residual Risk
- <tests, linters, typechecks, migrations, or runtime checks not run or missing>
```

Never conclude "looks good" without stating what was inspected and what
validation was not executed.

## 6. Additional Resources

- Specialist reviewer prompts: [references/reviewer-lenses.md](references/reviewer-lenses.md)
- Severity rubric & engineering standards: [references/severity-and-standards.md](references/severity-and-standards.md)
- Per-project overlay template: [references/project-overlay-template.md](references/project-overlay-template.md)
- Bootstrap a project overlay: `scripts/init-review-profile.ps1` (Windows) or `scripts/init-review-profile.sh` (macOS/Linux)
- Validate this skill package: `scripts/validate-skill.ps1`
