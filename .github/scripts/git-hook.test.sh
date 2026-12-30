#!/usr/bin/env bash
# Proves the pre-commit hook validates the staged snapshot through scripts/test.sh:
# an unstaged fix cannot mask a broken staged file, backend coverage below 80%,
# backend test projects with zero tests and stale NuGet lock files fail, dotnet runs
# inside backend/ (global.json), and the hook is active in a linked worktree.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }

fixture() {
  local dir
  dir="$(mktemp -d)"
  mkdir -p "$dir/.githooks" "$dir/scripts" "$dir/.github/scripts"
  cp "$ROOT/.githooks/pre-commit" "$dir/.githooks/pre-commit"
  cp "$ROOT/scripts/test.sh" "$ROOT/scripts/setup-hooks.sh" "$dir/scripts/"
  cp "$ROOT/.github/scripts/check-rule-tests.mjs" "$ROOT/.github/scripts/check-rule-tests-core.mjs" "$dir/.github/scripts/"
  printf '.artifacts/\n.worktrees/\n' > "$dir/.gitignore"
  cat > "$dir/.github/scripts/ok.test.mjs" <<'JS'
import test from 'node:test';
test('ok', () => {});
JS
  git -C "$dir" init -q -b main
  git -C "$dir" config user.name test
  git -C "$dir" config user.email test@example.com
  git -C "$dir" config commit.gpgsign false
  (cd "$dir" && sh scripts/setup-hooks.sh >/dev/null)
  git -C "$dir" add .
  git -C "$dir" commit -q -m init 2>/dev/null || fail "clean fixture should commit"
  echo "$dir"
}

commit() { git -C "$1" commit -q -m "$2" >/dev/null 2>&1; }

repo="$(fixture)"

# RT7 end to end: the hook refuses a commit while a rule in docs/rules/ has no test, and accepts it once one names it.
# The code is built at run time, so this file never names a real rule.
code="$(printf 'A%s' B)"
mkdir -p "$repo/docs/rules"
printf -- '- %s1 a rule.\n' "$code" > "$repo/docs/rules/$code-x.md"
git -C "$repo" add docs/rules
if git -C "$repo" commit -q -m "untested rule" >/dev/null 2>&1; then fail "a rule with no test should be refused by the hook"; fi
printf "import test from 'node:test';\ntest('%s1', () => {});\n" "$code" > "$repo/.github/scripts/rule.test.mjs"
git -C "$repo" add .github/scripts/rule.test.mjs
git -C "$repo" commit -q -m "rule with a test" >/dev/null 2>&1 || fail "a rule with a test should commit"
[[ "$(git -C "$repo" config core.hooksPath)" == ".githooks" ]] || fail "setup-hooks must set core.hooksPath"
(cd "$repo" && sh scripts/setup-hooks.sh >/dev/null) || fail "setup-hooks must be safe to repeat"

# A broken staged test with an unstaged correction must still fail.
printf "import test from 'node:test';\ntest('broken', () => { throw new Error('staged bug'); });\n" > "$repo/.github/scripts/b.test.mjs"
git -C "$repo" add .github/scripts/b.test.mjs
printf "import test from 'node:test';\ntest('fixed', () => {});\n" > "$repo/.github/scripts/b.test.mjs"
if commit "$repo" broken; then fail "unstaged fix must not mask a broken staged file"; fi
git -C "$repo" add .github/scripts/b.test.mjs
commit "$repo" fixed || fail "corrected staged file should commit"

# The backend step: a stand-in dotnet (on PATH) replays the outcome named in backend/.outcome.
fakebin="$repo/.fakebin"
mkdir -p "$fakebin" "$repo/backend/Example.Tests" "$repo/backend/Other.Tests"
cat > "$fakebin/dotnet" <<'SH'
#!/bin/sh
# dotnet must run inside backend/, where global.json pins the SDK.
[ -f global.json ] || { echo "dotnet ran outside backend/ (global.json not applied)" >&2; exit 1; }
outcome="$(cat .outcome)"
case "$1" in
  restore)
    # A stale lock file is rewritten by a re-evaluating restore.
    [ "$outcome" = stalelock ] && echo changed >> Example.Tests/packages.lock.json
    exit 0 ;;
  build) exit 0 ;;
  test)
    # TT2: the test command line is kept, so the hook test can see which tests were selected.
    printf "%s\n" "$*" > "${DOTNET_TEST_ARGS:-/dev/null}"
    case "$outcome" in
      # Parallel projects can print two results on one line (regression).
      pass|stalelock) echo "Passed!  - Failed:     0, Passed:     2, Skipped:     0, Total:     2 - Example.Tests.dllPassed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1 - Other.Tests.dll" ;;
      lowcov) echo "error : The minimum line coverage is below the specified 80"; exit 1 ;;
      notests) echo "No test is available in Example.Tests.dll." ;;
    esac ;;
esac
SH
chmod +x "$fakebin/dotnet"
printf '.fakebin/\n' >> "$repo/.gitignore"
with_dotnet() { PATH="$fakebin:$PATH" commit "$@"; }

echo lowcov > "$repo/backend/.outcome"
touch "$repo/backend/Example.Tests/placeholder" "$repo/backend/Other.Tests/placeholder" "$repo/backend/global.json"
echo '{}' > "$repo/backend/Example.Tests/packages.lock.json"
git -C "$repo" add .gitignore backend
if with_dotnet "$repo" low-coverage; then fail "backend coverage below 80% must fail"; fi
echo notests > "$repo/backend/.outcome"
git -C "$repo" add backend
if with_dotnet "$repo" no-tests; then fail "a backend test project with zero tests must fail"; fi
echo stalelock > "$repo/backend/.outcome"
git -C "$repo" add backend
if with_dotnet "$repo" stale-lock; then fail "a lock file that restore rewrites must fail"; fi
echo pass > "$repo/backend/.outcome"
git -C "$repo" add backend
with_dotnet "$repo" backend-green || fail "a passing backend should commit"

# TT2: away from CI the hook skips the timing tests and says so; with CI=true it runs every backend test.
DOTNET_TEST_ARGS="$fakebin/test-args"
export DOTNET_TEST_ARGS
echo "// local" >> "$repo/backend/global.json"
git -C "$repo" add backend
local_out="$(PATH="$fakebin:$PATH" env -u CI git -C "$repo" commit -q -m timing-local 2>&1)" || fail "a passing backend should commit away from CI"
grep -q -- '--filter Category!=Performance' "$DOTNET_TEST_ARGS" || fail "away from CI the timing tests must be filtered out"
printf "%s" "$local_out" | grep -qF "Backend: the timing tests (Category=Performance) are skipped here; CI runs them." || fail "the skip must be said"
echo "// ci" >> "$repo/backend/global.json"
git -C "$repo" add backend
ci_out="$(PATH="$fakebin:$PATH" CI=true git -C "$repo" commit -q -m timing-ci 2>&1)" || fail "a passing backend should commit in CI"
if grep -q -- "--filter" "$DOTNET_TEST_ARGS"; then fail "in CI every backend test must run"; fi
if printf "%s" "$ci_out" | grep -q "timing tests"; then fail "in CI nothing is skipped, so nothing is said"; fi

# The frontend step: stand-in npm and npx replay the outcome named in frontend/.outcome.
mkdir -p "$repo/frontend"
cat > "$fakebin/npm" <<'SH'
#!/bin/sh
outcome="$(cat frontend/.outcome)"
case "$*" in
  *"run build"*) [ "$outcome" = nobuild ] || { mkdir -p frontend/out && touch frontend/out/index.html; } ;;
esac
exit 0
SH
cat > "$fakebin/npx" <<'SH'
#!/bin/sh
[ "$(cat .outcome)" = failing ] && { echo "1 failed"; exit 1; }
echo "Test Files  1 passed (1)"
SH
chmod +x "$fakebin/npm" "$fakebin/npx"
printf 'frontend/out/\n' >> "$repo/.gitignore"

echo failing > "$repo/frontend/.outcome"
git -C "$repo" add .gitignore frontend
if with_dotnet "$repo" frontend-failing; then fail "failing frontend tests must fail"; fi
echo nobuild > "$repo/frontend/.outcome"
git -C "$repo" add frontend
if with_dotnet "$repo" frontend-no-export; then fail "a frontend build without out/index.html must fail"; fi
echo pass > "$repo/frontend/.outcome"
git -C "$repo" add frontend
with_dotnet "$repo" frontend-green || fail "a passing frontend should commit"

# The versioned hook is active in a linked worktree.
git -C "$repo" worktree add -q .worktrees/linked -b feature/linked
linked="$repo/.worktrees/linked"
[[ "$(git -C "$linked" config core.hooksPath)" == ".githooks" ]] || fail "hooksPath must apply in linked worktrees"
printf "import test from 'node:test';\ntest('broken', () => { throw new Error('x'); });\n" > "$linked/.github/scripts/c.test.mjs"
git -C "$linked" add .github/scripts/c.test.mjs
if commit "$linked" broken-in-worktree; then fail "hook must block a broken commit in a linked worktree"; fi

rm -rf "$repo"
echo "git hook tests passed."
