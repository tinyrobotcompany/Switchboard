#!/bin/sh
# One reproducible security command, used locally and by the Security Scan job.
#   sh scripts/security.sh               everything, including the staged snapshot
#   sh scripts/security.sh secrets       scanner self-test, then full-history secret scan
#   sh scripts/security.sh workflows     action pins and workflow permissions
#   sh scripts/security.sh dependencies  npm audit of locked dependencies
# Tools are built from pinned commits into the ignored .artifacts/ directory.
set -eu

GITLEAKS_COMMIT=107a41827bb6698dbbff756b2300537774a1d84c # v8.24.3
root="$(cd "$(dirname "$0")/.." && pwd)"
cd "$root"
tools="$root/.artifacts/tools"
gitleaks="$tools/gitleaks-$GITLEAKS_COMMIT"

build_gitleaks() {
  [ -x "$gitleaks" ] && return 0
  command -v go >/dev/null 2>&1 || { echo "go is required to build the pinned gitleaks." >&2; exit 1; }
  src="$tools/gitleaks-src"
  rm -rf "$src"
  mkdir -p "$tools"
  git init -q "$src"
  git -C "$src" fetch -q --depth 1 https://github.com/gitleaks/gitleaks.git "$GITLEAKS_COMMIT"
  git -C "$src" checkout -q FETCH_HEAD
  [ "$(git -C "$src" rev-parse HEAD)" = "$GITLEAKS_COMMIT" ] || { echo "gitleaks source does not match the pinned commit." >&2; exit 1; }
  # Module and build caches stay in the project, never in the machine-wide Go cache.
  (cd "$src" && GOMODCACHE="$tools/go-mod" GOCACHE="$tools/go-build" GOFLAGS=-mod=readonly go build -o "$gitleaks" .)
  chmod -R u+w "$tools/go-mod" 2>/dev/null || true
  rm -rf "$src"
}

# Proves the scanner detects a planted credential, so a broken scanner cannot pass silently.
self_test() {
  fixture="$(mktemp -d "$tools/leak-fixture.XXXXXX")"
  git -C "$fixture" init -q
  # Assembled at runtime so this script never contains a credential-shaped string.
  printf 'aws_access_key_id = "AKIA%s"\n' "QZ7M4RW2XK9PLT3V" > "$fixture/config.ini"
  git -C "$fixture" add config.ini
  git -C "$fixture" -c user.name=t -c user.email=t@example.com -c commit.gpgsign=false commit -q -m fixture
  if "$gitleaks" git --no-banner --redact "$fixture" >/dev/null 2>&1; then
    rm -rf "$fixture"
    echo "Secret scanner self-test failed: the planted credential was not detected." >&2
    exit 1
  fi
  rm -rf "$fixture"
  echo "Secret scanner self-test: planted credential detected."
}

secrets() {
  build_gitleaks
  self_test
  echo "Scanning full Git history for secrets..."
  "$gitleaks" git --no-banner --redact .
}

staged() {
  build_gitleaks
  echo "Scanning staged changes for secrets..."
  "$gitleaks" git --pre-commit --staged --no-banner --redact .
}

workflows() {
  node .github/scripts/check-workflow-security.mjs .github/workflows
}

dependencies() {
  if [ -f package-lock.json ]; then
    npm audit --audit-level=high
  else
    echo "Dependency audit: no root package-lock.json, so no root npm dependencies to audit."
  fi
  if [ -f frontend/package-lock.json ]; then
    npm audit --audit-level=high --prefix frontend
  else
    echo "Dependency audit: no frontend/package-lock.json, so no frontend npm dependencies to audit."
  fi
  if [ -d backend ]; then
    command -v dotnet >/dev/null 2>&1 || { echo "dotnet is required to audit backend packages." >&2; exit 1; }
    DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NUGET_PACKAGES="$tools/nuget"
    export DOTNET_CLI_TELEMETRY_OPTOUT DOTNET_NOLOGO NUGET_PACKAGES
    # Inside backend/, so backend/global.json pins the SDK.
    (cd backend && dotnet restore Switchboard.sln --locked-mode >/dev/null)
    report="$(cd backend && dotnet list Switchboard.sln package --vulnerable --include-transitive 2>&1)"
    echo "$report"
    if echo "$report" | grep -q "has the following vulnerable packages"; then
      echo "Dependency audit: vulnerable NuGet packages in backend/." >&2
      exit 1
    fi
    echo "Dependency audit: no vulnerable NuGet packages in backend/."
  else
    echo "Dependency audit: no backend/, so no NuGet packages to audit."
  fi
}

mkdir -p "$tools"
case "${1:-all}" in
  secrets) secrets ;;
  workflows) workflows ;;
  dependencies) dependencies ;;
  all) secrets; staged; workflows; dependencies ;;
  *) echo "usage: $0 [secrets|workflows|dependencies]" >&2; exit 2 ;;
esac
