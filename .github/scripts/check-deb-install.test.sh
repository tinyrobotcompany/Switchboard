#!/usr/bin/env bash
# Proves the install check the release runs inside clean Debian and Ubuntu containers (ADR-0009): it installs the .deb
# with apt, verifies it, starts switchboard, needs /api/health to answer, then removes it. Stand-ins record what ran.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }
mkdir -p "$ROOT/.artifacts/tmp"
fixtures=()
trap 'rm -rf ${fixtures[@]+"${fixtures[@]}"}' EXIT

# system: a folder of stand-ins. HEALTHY (default 1) says whether /api/health answers; INSTALL_FAILS, VERIFY_FAILS and
# WRONG_VERSION break one step each; LEFTOVER keeps /usr/lib/switchboard after removal.
system() {
  local dir; dir="$(mktemp -d "$ROOT/.artifacts/tmp/deb-install-test.XXXXXX")"; fixtures+=("$dir")
  mkdir -p "$dir/bin" "$dir/usr/lib/switchboard"
  cat > "$dir/bin/apt-get" <<'SH'
#!/bin/sh
echo "apt-get $*" >> "$CALLS"
case "$*" in *install*) [ -z "${INSTALL_FAILS:-}" ] || exit 100 ;; *remove*) [ -n "${LEFTOVER:-}" ] || rm -rf "$LIB" ;; esac
SH
  printf '#!/bin/sh\necho "dpkg $*" >> "$CALLS"\n[ -z "${VERIFY_FAILS:-}" ] || { echo "??5?????? /usr/lib/switchboard/libexec/switchboard-server"; exit 1; }\n' > "$dir/bin/dpkg"
  printf '#!/bin/sh\n[ "$1 $3" = "-f Version" ] && echo 1.2.3\n' > "$dir/bin/dpkg-deb"
  cat > "$dir/bin/switchboard" <<'SH'
#!/bin/sh
if [ "${1:-}" = --version ]; then if [ -n "${WRONG_VERSION:-}" ]; then echo 9.9.9; else echo 1.2.3; fi; exit 0; fi
echo "switchboard started (no auto-update=${SWITCHBOARD_NO_AUTO_UPDATE:-}, update check=${Switchboard__UpdateCheck:-})" >> "$CALLS"
echo "server log line"; echo "http://127.0.0.1:4820/#token=secret-token"
exec sleep 30
SH
  printf '#!/bin/sh\necho "curl $*" >> "$CALLS"\n[ "${HEALTHY:-1}" = 1 ] && echo "{\\"status\\":\\"ok\\"}"\n' > "$dir/bin/curl"
  chmod +x "$dir/bin/"*
  echo "$dir"
}
check() { # check <dir> [VAR=value ...]: runs the check with the stand-ins; returns its status.
  local dir="$1"; shift
  env CALLS="$dir/calls" LIB="$dir/usr/lib/switchboard" SWITCHBOARD_LIB="$dir/usr/lib/switchboard" PATH="$dir/bin:/usr/bin:/bin" \
    SWITCHBOARD_HEALTH_ATTEMPTS=3 "$@" sh "$ROOT/.github/scripts/check-deb-install.sh" /dist/switchboard_1.2.3_amd64.deb > "$dir/output" 2>&1
}

good="$(system)"; check "$good" || { cat "$good/output" >&2; fail "a working package failed the check"; }
grep -q "apt-get install .*/dist/switchboard_1.2.3_amd64.deb" "$good/calls" || fail "the .deb was not installed with apt"
grep -qx "dpkg --verify switchboard" "$good/calls" || fail "the installed files were not verified"
grep -q "switchboard started (no auto-update=1, update check=false)" "$good/calls" || fail "switchboard was not started, or started with updates on"
grep -q "curl .*http://127.0.0.1:4820/api/health" "$good/calls" || fail "/api/health was not asked"
grep -q "apt-get remove .*switchboard" "$good/calls" || fail "the package was not removed afterwards"
echo "ok - it installs, verifies, starts, asks /api/health and removes the package"

for case in INSTALL_FAILS VERIFY_FAILS WRONG_VERSION LEFTOVER; do
  broken="$(system)"
  if check "$broken" "$case=1"; then cat "$broken/output" >&2; fail "the check passed with $case"; fi
done
echo "ok - a failed install, changed files, another version or files left after removal fail the check"

silent="$(system)"
if check "$silent" HEALTHY=0; then fail "the check passed although /api/health never answered"; fi
grep -q "server log line" "$silent/output" || { cat "$silent/output" >&2; fail "the server's output was not shown"; }
grep -q "secret-token" "$silent/output" && fail "the sign-in token was printed (ADR-0004)"
[ "$(grep -c "api/health" "$silent/calls")" = 3 ] || fail "it did not give up after the attempts allowed"
echo "ok - a server that never answers fails the check, shows its output and never prints the token"

if sh "$ROOT/.github/scripts/check-deb-install.sh" > /dev/null 2>&1; then fail "it ran without a .deb"; fi
echo "ok - without a .deb it says how to call it"
