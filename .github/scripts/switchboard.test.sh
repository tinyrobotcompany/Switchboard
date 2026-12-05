#!/usr/bin/env bash
# Proves scripts/switchboard.sh (ADR-0004 "Start"): it installs and builds the web page only when needed,
# runs the server from its build output with that page, and opens Chrome with the start-up link only
# after this start has published a new token. Stand-ins for npm, dotnet and open record what ran.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }
mkdir -p "$ROOT/.artifacts/tmp"
fixtures=()
trap 'rm -rf ${fixtures[@]+"${fixtures[@]}"}' EXIT

fixture() {
  local dir
  dir="$(mktemp -d "$ROOT/.artifacts/tmp/switchboard-test.XXXXXX")"
  mkdir -p "$dir/scripts" "$dir/frontend/app" "$dir/backend" "$dir/state" "$dir/bin"
  cp "$ROOT/scripts/switchboard.sh" "$dir/scripts/"
  echo '{}' > "$dir/frontend/package-lock.json"
  echo 'page' > "$dir/frontend/app/page.tsx"
  echo '{}' > "$dir/backend/global.json"

  cat > "$dir/bin/npm" <<'SH'
#!/bin/sh
echo "npm $*" >> "$CALLS"
case "$*" in
  *" ci") mkdir -p "$2/node_modules" && touch "$2/node_modules/.package-lock.json" ;;
  *" run build") mkdir -p "$2/out" && touch "$2/out/index.html" ;;
esac
SH
  cat > "$dir/bin/dotnet" <<'SH'
#!/bin/sh
if [ "$1" = build ]; then
  [ -f global.json ] || { echo "dotnet build ran outside backend/ (global.json not applied)" >&2; exit 1; }
  echo "dotnet $*" >> "$CALLS"
  mkdir -p "$6" # The -o folder, as the real build creates it.
  exit 0
fi
echo "server in $(pwd) with $*" >> "$CALLS"
case "$FAKE_SERVER" in
  publishes) printf 'new-token' > "$Switchboard__StateDirectory/token"; sleep 1 ;;
  fails) echo "address already in use" >&2; exit 3 ;;
esac
SH
  cat > "$dir/bin/open" <<'SH'
#!/bin/sh
echo "open $*" >> "$CALLS"
SH
  chmod +x "$dir/bin/"*
  echo "$dir"
}

# Runs the start command in a fixture; waits briefly so the background watcher can finish.
start() {
  local dir="$1" outcome="$2" status=0
  CALLS="$dir/calls" FAKE_SERVER="$outcome" PATH="$dir/bin:$PATH" \
    Switchboard__Port=4999 Switchboard__StateDirectory="$dir/state" \
    sh "$dir/scripts/switchboard.sh" > "$dir/output" 2>&1 || status=$?
  sleep 1
  return "$status"
}

calls() { cat "$1/calls" 2>/dev/null || true; }

# First start: installs packages, builds the page and the server, runs it with the page, opens Chrome.
repo="$(fixture)"
fixtures+=("$repo")
start "$repo" publishes || fail "a start whose server publishes a token should succeed: $(cat "$repo/output")"
calls "$repo" | grep -qx "npm --prefix $repo/frontend ci" || fail "the first start must install the frontend packages"
calls "$repo" | grep -qx "npm --prefix $repo/frontend run build" || fail "the first start must build the web page"
calls "$repo" | grep -q "^dotnet build Switchboard.Api/Switchboard.Api.csproj -c Release -o $repo/.artifacts/switchboard" \
  || fail "the server must be built into .artifacts/switchboard: $(calls "$repo")"
calls "$repo" | grep -qx "server in $repo/.artifacts/switchboard with Switchboard.Api.dll --Switchboard:UiRoot=$repo/frontend/out" \
  || fail "the server must run from its build output with the web page: $(calls "$repo")"
calls "$repo" | grep -qx "open -a Google Chrome http://127.0.0.1:4999/#token=new-token" \
  || fail "Chrome must open the start-up link with the new token: $(calls "$repo")"

# Second start with nothing changed: neither installs nor rebuilds the page.
: > "$repo/calls"
touch "$repo/frontend/out/index.html"
start "$repo" publishes || fail "a second start should succeed"
if calls "$repo" | grep -q '^npm'; then fail "an up-to-date page must not be installed or rebuilt: $(calls "$repo")"; fi

# A changed frontend source rebuilds the page, without reinstalling packages.
: > "$repo/calls"
sleep 1
touch "$repo/frontend/app/page.tsx"
start "$repo" publishes || fail "a start after a source change should succeed"
calls "$repo" | grep -qx "npm --prefix $repo/frontend run build" || fail "a changed source must rebuild the page"
if calls "$repo" | grep -q ' ci$'; then fail "unchanged packages must not be reinstalled"; fi

# A changed lock file reinstalls packages.
: > "$repo/calls"
sleep 1
touch "$repo/frontend/package-lock.json"
start "$repo" publishes || fail "a start after a lock file change should succeed"
calls "$repo" | grep -qx "npm --prefix $repo/frontend ci" || fail "a changed lock file must reinstall packages"

# A server that stops before publishing (port in use) fails the command, and the previous server's
# token is never opened.
repo="$(fixture)"
fixtures+=("$repo")
printf 'old-token' > "$repo/state/token"
if start "$repo" fails; then fail "a server that stops at start must fail the command"; fi
if calls "$repo" | grep -q '^open'; then fail "Chrome must not open when this start published no token: $(calls "$repo")"; fi

echo "switchboard.sh: all checks passed"
