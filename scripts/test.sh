#!/bin/sh
# The single validation entry point. The pre-commit hook and CI both run it.
#   sh scripts/test.sh            validate this checkout
#   sh scripts/test.sh --staged   validate the staged snapshot (used by the hook)
# Fails when any test fails, when a suite discovers zero tests, or when unit
# line coverage of the application component (src/) is below 80%.
set -eu

COVERAGE_MIN=80

if [ "${1:-}" = "--staged" ]; then
  repo="$(git rev-parse --show-toplevel)"
  mkdir -p "$repo/.artifacts"
  snapshot="$(mktemp -d "$repo/.artifacts/staged.XXXXXX")"
  trap 'rm -rf "$snapshot"' EXIT INT TERM
  before="$(git write-tree)"
  git checkout-index --all --prefix="$snapshot/"
  status=0
  (
    # Test-created fixture repositories must not inherit this commit's Git state.
    for name in $(git rev-parse --local-env-vars); do unset "$name"; done
    echo "Validating the staged snapshot..."
    sh "$snapshot/scripts/test.sh"
  ) || status=$?
  if [ "$status" -eq 0 ] && [ "$(git write-tree)" != "$before" ]; then
    echo "The index changed while tests ran; commit again." >&2
    status=1
  fi
  exit "$status"
fi

root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
mkdir -p .artifacts/tmp
TMPDIR="$root/.artifacts/tmp"
export TMPDIR

command -v node >/dev/null 2>&1 || { echo "node is required (see README)." >&2; exit 1; }

# Runs node --test and fails when it discovers zero tests.
node_suite() {
  label="$1"; shift
  log="$TMPDIR/$label.log"
  echo ""
  echo "== $label"
  # POSIX sh has no pipefail, so node's own exit status is kept in a file.
  { node --test --test-reporter=spec "$@" 2>&1; echo "$?" > "$log.status"; } | tee "$log"
  result="$(cat "$log.status")"
  if ! grep -q '^ℹ tests [1-9]' "$log"; then
    echo "$label discovered zero tests." >&2
    result=1
  fi
  [ "$result" -eq 0 ]
}

# Repository automation (workflow scripts, rules, hook, release planning).
set -- .github/scripts/*.test.mjs
[ -e "$1" ] || { echo "No repository script tests found." >&2; exit 1; }
node_suite "Repository script tests (Node)" "$@"

for script in .github/scripts/*.test.sh; do
  [ -e "$script" ] || continue
  echo ""
  echo "== $script"
  bash "$script"
done

# Application component: unit tests with the line-coverage gate.
if [ -d src ]; then
  set -- test/*.test.mjs test/**/*.test.mjs
  found=""
  for file in "$@"; do [ -e "$file" ] && found="$found $file"; done
  [ -n "$found" ] || { echo "src/ exists but no unit tests were found under test/." >&2; exit 1; }
  # shellcheck disable=SC2086
  node_suite "Application unit tests (coverage >= ${COVERAGE_MIN}%)" \
    --experimental-test-coverage --test-coverage-include='src/**' \
    --test-coverage-lines="$COVERAGE_MIN" $found
else
  echo ""
  echo "== Application unit tests: no src/ component yet."
fi

echo ""
echo "All validation passed."
