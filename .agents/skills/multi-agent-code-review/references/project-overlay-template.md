# Project Code Review Profile

> Place this file at `.agents/code-review-profile.md` in your repository root.
> The global `multi-agent-code-review` skill automatically reads this file
> before delegating to specialist reviewers.

## 1. Repository Overview
- **Project Name:** `<project-name>`
- **Primary Stack:** `<e.g., TypeScript / React / Node.js / PostgreSQL>`
- **Architecture Style:** `<e.g., Clean Architecture / Modular Monolith / Microservices>`
- **Source of Truth Docs:** `<e.g., docs/architecture.md, openapi.yaml>`

## 2. Non-Negotiable Invariants (Critical / High if Violated)
<!-- List rules that must never be violated in this repository. -->
- Example: All tenant-scoped queries must filter by trusted server-side `tenantId`.
- Example: Controllers must not contain business logic or direct DB queries.
- Example: Never log raw JWTs, API keys, or customer PII.

## 3. Forbidden Patterns
<!-- List specific patterns, APIs, or imports to block during review. -->
- Example: No `any` casts in `src/domain/**`.
- Example: No raw SQL string concatenation; use parameterized queries only.

## 4. Required Local Quality Gates
<!-- Commands expected to pass before merge; reviewers will flag missing evidence. -->
- Lint / Format: `<e.g., pnpm lint>`
- Typecheck / Build: `<e.g., pnpm typecheck && pnpm build>`
- Unit / Integration Tests: `<e.g., pnpm test>`

## 5. Custom Reviewer Lenses (Optional)
<!-- Add repo-specific lenses or override routing if needed. -->
- **Lens Name:** `<e.g., billing-invariant-reviewer>`
  - **Activate On:** `<e.g., src/billing/**>`
  - **Checks:** `<e.g., idempotency keys on all payment mutations, integer minor-unit currency math>`
