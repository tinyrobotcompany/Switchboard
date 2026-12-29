#!/bin/sh
# The single validation entry point. The pre-commit hook and CI both run it.
#   sh scripts/test.sh            validate this checkout
#   sh scripts/test.sh --staged   validate the staged snapshot (used by the hook)
# Fails when any test fails, when a suite or test project discovers zero tests, or
# when unit line coverage of a backend project or of the frontend app is below 80%
# (ADR-0006).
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
    # Package caches outlive the throwaway snapshot.
    SWITCHBOARD_CACHE="$repo/.artifacts/cache" sh "$snapshot/scripts/test.sh"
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
CACHE="${SWITCHBOARD_CACHE:-$root/.artifacts/cache}"
mkdir -p "$CACHE"

command -v node >/dev/null 2>&1 || { echo "node is required (see README)." >&2; exit 1; }

# Every rule in docs/rules/ has a test that names it (docs/rules/README.md).
echo ""
echo "== Rules have tests"
node .github/scripts/check-rule-tests.mjs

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

# Backend (.NET 10): restore from lock files, build, then test every project with
# the coverlet line-coverage gate. Every *.Tests project must discover tests.
if [ -d backend ]; then
  echo ""
  echo "== Backend (.NET): tests and ${COVERAGE_MIN}% line coverage per project"
  command -v dotnet >/dev/null 2>&1 || { echo "dotnet is required (see README)." >&2; exit 1; }
  # The terminal tests run a real tmux server on a throwaway socket (ADR-0002).
  command -v tmux >/dev/null 2>&1 || { echo "tmux is required (see README)." >&2; exit 1; }
  DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NUGET_PACKAGES="$CACHE/nuget"
  export DOTNET_CLI_TELEMETRY_OPTOUT DOTNET_NOLOGO NUGET_PACKAGES
  log="$TMPDIR/backend.log"
  # dotnet runs inside backend/ so backend/global.json pins the SDK.
  (
    cd backend
    # --locked-mode alone accepts a lock file that still lists a removed project
    # reference; re-evaluate the graph and fail if any lock file would change.
    before="$(cat */packages.lock.json | cksum)"
    mkdir -p "$TMPDIR/locks"
    for lock in */packages.lock.json; do mkdir -p "$TMPDIR/locks/$(dirname "$lock")" && cp "$lock" "$TMPDIR/locks/$lock"; done
    dotnet restore Switchboard.sln --locked-mode --force-evaluate
    if [ "$(cat */packages.lock.json | cksum)" != "$before" ]; then
      echo "Backend: a packages.lock.json is stale; run 'dotnet restore --force-evaluate' in backend/ and commit the result." >&2
      # What restore changed, so a difference that only shows on another machine (CI) can be read.
      for lock in */packages.lock.json; do diff -u "$TMPDIR/locks/$lock" "$lock" >&2 || true; done
      exit 1
    fi
    dotnet build Switchboard.sln --no-restore -c Release
    # TT2 (docs/rules/TT-timing-tests.md): wall-clock tests fail on a loaded machine whatever the code does, so
    # only CI (GitHub Actions sets CI=true) runs them; anywhere else they are skipped, and that is said.
    set --
    if [ "${CI:-}" != true ]; then
      echo "Backend: the timing tests (Category=Performance) are skipped here; CI runs them."
      set -- --filter "Category!=Performance"
    fi
    # "|| status=$?" keeps set -e from ending the group before the status is written.
    { status=0; dotnet test Switchboard.sln --no-build -c Release "$@" /p:CollectCoverage=true \
        /p:Threshold="$COVERAGE_MIN" /p:ThresholdType=line 2>&1 || status=$?; echo "$status" > "$log.status"; } | tee "$log"
  )
  [ "$(cat "$log.status")" -eq 0 ] || { echo "Backend tests or the coverage gate failed." >&2; exit 1; }
  expected="$(find backend -mindepth 1 -maxdepth 1 -type d -name '*.Tests' | wc -l | tr -d ' ')"
  # Count results, not lines: parallel test projects can print two results on one line.
  passing="$(grep -oE 'Passed! +- Failed: +0, Passed: +[1-9]' "$log" | wc -l | tr -d ' ')"
  if [ "$expected" -eq 0 ] || [ "$passing" -ne "$expected" ]; then
    echo "Backend: $passing of $expected test projects ran tests; every test project must discover tests." >&2
    exit 1
  fi
else
  echo ""
  echo "== Backend: no backend/ yet."
fi

# Frontend (Next.js, ADR-0006): install from the lock file, lint, build the static
# export, then run Vitest once with its 80% line-coverage threshold (vitest.config.mts).
# Vitest itself fails when it finds no test files.
if [ -d frontend ]; then
  echo ""
  echo "== Frontend (Next.js): lint, static export build, tests and ${COVERAGE_MIN}% line coverage"
  command -v npm >/dev/null 2>&1 || { echo "npm is required (see README)." >&2; exit 1; }
  npm_config_cache="$CACHE/npm" npm_config_update_notifier=false npm_config_fund=false
  export npm_config_cache npm_config_update_notifier npm_config_fund
  npm --prefix frontend ci
  npm --prefix frontend run lint
  npm --prefix frontend run build
  [ -f frontend/out/index.html ] || { echo "Frontend: the build wrote no out/index.html (static export)." >&2; exit 1; }
  (cd frontend && npx --no-install vitest run --coverage)
else
  echo ""
  echo "== Frontend: no frontend/ yet."
fi

echo ""
echo "All validation passed."
