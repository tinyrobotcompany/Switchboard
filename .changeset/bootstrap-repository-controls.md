---
"switchboard": patch
---
Repository controls are in place: a pre-commit hook and CI that run the same `scripts/test.sh` (tests, zero-test guard and 80% coverage gate), branch-name and PR-title checks, a single Codex review, a security audit (pinned gitleaks, CodeQL, action pins, dependency audit), changeset-driven releases and a ruleset requiring the five standard checks on `main`. Contributors run `sh scripts/setup-hooks.sh` once per clone.
