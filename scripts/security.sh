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
  if [ ! -f package-lock.json ]; then
    echo "Dependency audit: no package-lock.json, so there are no dependencies to audit."
    return 0
  fi
  npm audit --audit-level=high
}

mkdir -p "$tools"
case "${1:-all}" in
  secrets) secrets ;;
  workflows) workflows ;;
  dependencies) dependencies ;;
  all) secrets; staged; workflows; dependencies ;;
  *) echo "usage: $0 [secrets|workflows|dependencies]" >&2; exit 2 ;;
esac
