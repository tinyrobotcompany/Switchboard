#!/usr/bin/env bash
# Proves the check the release runs on the signed apt repository in clean Debian and Ubuntu containers (ADR-0009): apt
# reads the site from disk, trusts only its published keyring (signed-by), and installs the version just released.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }
mkdir -p "$ROOT/.artifacts/tmp"
fixtures=()
trap 'rm -rf ${fixtures[@]+"${fixtures[@]}"}' EXIT

# system: stand-ins for apt-get and the installed switchboard. UPDATE_FAILS: apt rejects the index (a bad signature);
# INSTALLED: the version switchboard reports (default 1.2.3).
system() {
  local dir; dir="$(mktemp -d "$ROOT/.artifacts/tmp/apt-check-test.XXXXXX")"; fixtures+=("$dir")
  mkdir -p "$dir/bin" "$dir/sources" "$dir/site"
  : > "$dir/site/switchboard-archive-keyring.gpg"
  cat > "$dir/bin/apt-get" <<'SH'
#!/bin/sh
echo "apt-get $*" >> "$CALLS"
case "$*" in *update*) [ -z "${UPDATE_FAILS:-}" ] || { echo "E: The repository is not signed." >&2; exit 100; } ;; esac
SH
  printf '#!/bin/sh\n[ "$1" = --version ] && echo "${INSTALLED:-1.2.3}"\n' > "$dir/bin/switchboard"
  chmod +x "$dir/bin/"*
  echo "$dir"
}
check() { # check <dir> [VAR=value ...]
  local dir="$1"; shift
  env CALLS="$dir/calls" PATH="$dir/bin:/usr/bin:/bin" APT_SOURCES_DIR="$dir/sources" "$@" \
    sh "$ROOT/.github/scripts/check-apt-repository.sh" "$dir/site" 1.2.3 > "$dir/output" 2>&1
}

good="$(system)"; check "$good" || { cat "$good/output" >&2; fail "a good repository failed the check"; }
source_line="$(cat "$good/sources/switchboard.list")"
[ "$source_line" = "deb [signed-by=$good/site/switchboard-archive-keyring.gpg] file:$good/site stable main" ] \
  || fail "the source is not the site, trusted through its own keyring only: $source_line"
grep -q "apt-get update" "$good/calls" || fail "apt did not read the repository"
grep -q "apt-get install .*switchboard" "$good/calls" || fail "switchboard was not installed from the repository"
grep -q -- "--allow-unauthenticated\|--allow-insecure\|trusted=yes" "$good/calls" "$good/sources/switchboard.list" \
  && fail "the check weakened apt's signature check"
echo "ok - apt reads the site through its own keyring and installs switchboard from it"

unsigned="$(system)"
if check "$unsigned" UPDATE_FAILS=1; then fail "a repository apt rejected passed the check"; fi
grep -q "apt-get install" "$unsigned/calls" && fail "it installed after apt rejected the repository"
older="$(system)"
if check "$older" INSTALLED=1.2.2; then fail "the check passed although apt installed another version"; fi
grep -q "1.2.2" "$older/output" || fail "the version installed was not reported"
echo "ok - a repository apt rejects, or one that installs another version, fails the check"

if sh "$ROOT/.github/scripts/check-apt-repository.sh" > /dev/null 2>&1; then fail "it ran without a site"; fi
echo "ok - without a site and version it says how to call it"
