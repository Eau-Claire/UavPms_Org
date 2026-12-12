---
name: refactor
description: Use when the user asks to refactor, simplify, reorganize, or reduce technical debt in existing backend code without intentionally changing business behavior. Includes Vietnamese requests such as "tái cấu trúc", "gom code", "dọn code". Do not use for new features, bug fixes that change behavior, or documentation-only edits.
---

# Refactor existing code

1. Identify the behavior and files in scope from the request. Read the relevant spec/acceptance and current tests; use `rg` to find related symbols before expanding to callers.
2. Group related mechanical changes into one reviewable batch. Preserve API contracts, authorization, data ownership, ordering, and existing WIP outside scope.
3. Make the code easier to follow using existing project conventions. Avoid one-use helpers and unrelated cleanup.
4. Run targeted tests when behavior may be affected. Run the impacted project suite once the batch is stable; follow `AGENTS.md` for release gates and Tier 1 RED/LOCK/GREEN.
5. Inspect the batch diff and report changed behavior, test evidence, and any remaining risk. Use independent Judge only at the risk-based milestone in `AGENTS.md`.
