#!/usr/bin/env bash
# Branch-name and PR-title rules used by the pr-checks workflow.
set -euo pipefail
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }

for good in feature/setup-ci chore/bootstrap-repository-controls fix/a_b/c-d dependabot/github_actions/actions/checkout-6; do
  BRANCH="$good" bash "$DIR/check-branch-name.sh" >/dev/null || fail "branch '$good' should pass"
done
for bad in main Feature/x feature/ feature/X fix/a/b/c hotfix/x; do
  if BRANCH="$bad" bash "$DIR/check-branch-name.sh" >/dev/null; then fail "branch '$bad' should fail"; fi
done

for good in 'feat: add dashboard' 'fix(server): reject foreign origins' 'feat!: drop old config' 'ci: pin actions'; do
  PR_TITLE="$good" bash "$DIR/check-pr-title.sh" >/dev/null || fail "title '$good' should pass"
done
long="feat: $(printf 'x%.0s' $(seq 1 101))"
for bad in 'Add dashboard' 'feature: add' 'feat:missing space' 'feat(Server): caps' "$long"; do
  if PR_TITLE="$bad" bash "$DIR/check-pr-title.sh" >/dev/null; then fail "title '$bad' should fail"; fi
done
echo "branch-name and PR-title rule tests passed."
