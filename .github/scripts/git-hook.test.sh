#!/usr/bin/env bash
# Proves the pre-commit hook validates the staged snapshot through scripts/test.sh:
# an unstaged fix cannot mask a broken staged file, zero discovered tests fail,
# coverage below 80% fails, and the hook is active in a linked worktree.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }

fixture() {
  local dir
  dir="$(mktemp -d)"
  mkdir -p "$dir/.githooks" "$dir/scripts" "$dir/.github/scripts"
  cp "$ROOT/.githooks/pre-commit" "$dir/.githooks/pre-commit"
  cp "$ROOT/scripts/test.sh" "$ROOT/scripts/setup-hooks.sh" "$dir/scripts/"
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
[[ "$(git -C "$repo" config core.hooksPath)" == ".githooks" ]] || fail "setup-hooks must set core.hooksPath"
(cd "$repo" && sh scripts/setup-hooks.sh >/dev/null) || fail "setup-hooks must be safe to repeat"

# A broken staged test with an unstaged correction must still fail.
printf "import test from 'node:test';\ntest('broken', () => { throw new Error('staged bug'); });\n" > "$repo/.github/scripts/b.test.mjs"
git -C "$repo" add .github/scripts/b.test.mjs
printf "import test from 'node:test';\ntest('fixed', () => {});\n" > "$repo/.github/scripts/b.test.mjs"
if commit "$repo" broken; then fail "unstaged fix must not mask a broken staged file"; fi
git -C "$repo" add .github/scripts/b.test.mjs
commit "$repo" fixed || fail "corrected staged file should commit"

# An application component below 80% line coverage must fail.
mkdir -p "$repo/src" "$repo/test/unit/deep"
printf 'export function used() { return 1; }\nexport function unused(x) {\n  if (x) return 2;\n  const a = 1;\n  const b = 2;\n  const c = 3;\n  const d = 4;\n  return a + b + c + d;\n}\n' > "$repo/src/m.mjs"
printf "import test from 'node:test';\nimport { used } from '../../../src/m.mjs';\ntest('used', () => { used(); });\n" > "$repo/test/unit/deep/m.test.mjs"
git -C "$repo" add src test
if commit "$repo" low-coverage; then fail "coverage below 80% must fail"; fi
printf "import test from 'node:test';\nimport { used, unused } from '../../../src/m.mjs';\ntest('all', () => { used(); unused(true); unused(false); });\n" > "$repo/test/unit/deep/m.test.mjs"
git -C "$repo" add test
commit "$repo" covered || fail "fully covered component should commit"

# An application component whose suite discovers zero tests must fail.
git -C "$repo" rm -q test/unit/deep/m.test.mjs
if commit "$repo" no-tests; then fail "a component with zero tests must fail"; fi
git -C "$repo" reset -q --hard

# The versioned hook is active in a linked worktree.
git -C "$repo" worktree add -q .worktrees/linked -b feature/linked
linked="$repo/.worktrees/linked"
[[ "$(git -C "$linked" config core.hooksPath)" == ".githooks" ]] || fail "hooksPath must apply in linked worktrees"
printf "import test from 'node:test';\ntest('broken', () => { throw new Error('x'); });\n" > "$linked/.github/scripts/c.test.mjs"
git -C "$linked" add .github/scripts/c.test.mjs
if commit "$linked" broken-in-worktree; then fail "hook must block a broken commit in a linked worktree"; fi

rm -rf "$repo"
echo "git hook tests passed."
