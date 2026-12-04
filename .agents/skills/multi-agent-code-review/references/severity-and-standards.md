# Severity Rubric & Universal Engineering Standards

Use this rubric to calibrate finding severity consistently across all specialist
lenses and prevent both false positives and under-reported risks.

## Severity Levels

| Severity | Criteria | Merge / Release Impact |
| :--- | :--- | :--- |
| **Critical** | Exploitable security/auth/tenant bypass; SQL/command injection; secret/credential exposure; irreversible data loss or corruption; guaranteed production crash or broken contract rollout. | **Block merge/release** (`CRITICAL`) |
| **High** | Significant correctness/race-condition bug; missing authorization check on non-trivial path; sync-over-async or resource leak under load; breaking API/DB contract without migration; architecture boundary violation that creates systemic risk; missing required quality-gate verification on risky changes. | **Fix before merge** (`WARNING`) |
| **Medium** | Moderate maintainability/coupling defect; duplicated logic where a shared abstraction exists; missing test coverage for important edge cases; non-critical performance inefficiency; observability/audit gap. | **Address or explicitly track** (`WARNING`) |
| **Low** | Local readability, minor naming clarity, small documentation drift, or non-blocking polish with negligible runtime risk. | **Optional / follow-up** (`SAFE` if only Low findings) |

## Universal Reference Standards

Calibrate findings against established industry baselines when no stricter
project overlay rule applies:

- **Security & Access Control:** OWASP Application Security Verification
  Standard (ASVS), OWASP Code Review Guide, and MITRE CWE Top 25.
- **Secure SDLC & Supply Chain:** NIST SSDF (SP 800-218) and OpenSSF Scorecard.
- **Backend & Async Reliability:** Non-blocking I/O, explicit timeouts and
  cancellation, bounded concurrency, transactional integrity, idempotency.
- **Frontend Hygiene:** Pure render paths, predictable state/effects,
  accessible interactive controls, Core Web Vitals awareness.
- **Database Evolution:** Expand-contract for breaking schema changes,
  parameterized queries, SARGable predicates, UTC timestamps.

## Anti-Nitpick & Evidence Discipline

1. **Evidence First:** Every finding must point to a real file, line/symbol,
   and concrete failure mode. Speculative "might be an issue" remarks without
   code evidence belong in `Validation Gaps`, not `Findings`.
2. **No Metric-Only Structure Findings:** Never flag a file or function solely
   for line count. Justify structural findings with concrete mixed
   responsibilities, forbidden dependency direction, duplicated ownership, or
   high change-coupling.
3. **Respect Project Overlays:** When a repository's `.agents/code-review-profile.md`,
   `AGENTS.md`, or `CLAUDE.md` specifies a stricter or different convention,
   enforce the project's documented standard.
4. **No Silent Passes:** Never report `SAFE` when critical checks (tests,
   migrations, typecheck, build) were not inspected or could not be verified;
   list every gap under `Validation Gaps & Residual Risk`.
