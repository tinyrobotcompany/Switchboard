#!/usr/bin/env bash
# Proves the release package (Homebrew install route, Simon 2026-12-08): scripts/package.sh builds a self-contained
# archive per Mac chip, and the packaged start command (packaging/switchboard) runs the server with its page and opens
# the default browser with the start-up link once the server has published a new token. Stand-ins record what ran.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }
mkdir -p "$ROOT/.artifacts/tmp"
fixtures=()
trap 'rm -rf ${fixtures[@]+"${fixtures[@]}"}' EXIT
scratch() { local dir; dir="$(mktemp -d "$ROOT/.artifacts/tmp/package-test.XXXXXX")"; fixtures+=("$dir"); echo "$dir"; }

# --- scripts/package.sh -------------------------------------------------------------------------------------------
repo="$(scratch)"
mkdir -p "$repo/scripts" "$repo/packaging" "$repo/frontend" "$repo/backend/Switchboard.Api" "$repo/bin"
cp "$ROOT/scripts/package.sh" "$repo/scripts/"
cp "$ROOT/packaging/switchboard" "$repo/packaging/"
echo licence > "$repo/LICENSE"
cat > "$repo/bin/npm" <<'SH'
#!/bin/sh
echo "npm $*" >> "$CALLS"
case "$*" in *" run build") mkdir -p "$2/out" && echo page > "$2/out/index.html" ;; esac
SH
cat > "$repo/bin/dotnet" <<'SH'
#!/bin/sh
echo "dotnet $* (in $(basename "$(pwd)"))" >> "$CALLS"
out=""; previous=""
for argument in "$@"; do [ "$previous" = "-o" ] && out="$argument"; previous="$argument"; done
mkdir -p "$out" && echo server > "$out/Switchboard.Api" && echo '{}' > "$out/appsettings.json"
SH
chmod +x "$repo/bin/"*
dist="$repo/dist"
CALLS="$repo/calls" PATH="$repo/bin:$PATH" sh "$repo/scripts/package.sh" osx-arm64 1.2.3 "$dist" > "$repo/output" 2>&1 \
  || { cat "$repo/output" >&2; fail "package.sh failed"; }
archive="$dist/switchboard-1.2.3-macos-arm64.tar.gz"
[ -f "$archive" ] || fail "no archive named switchboard-1.2.3-macos-arm64.tar.gz"
listing="$(tar -tzf "$archive" | sort)"
# bin/, libexec/ and share/ at the root of the archive: what the Homebrew recipe installs, by name.
[ "$(tar -tzf "$archive" | cut -d/ -f1 | grep -v '^\.$' | sort -u | tr '\n' ' ')" = "bin libexec share " ] \
  || fail "the archive root is not exactly bin/, libexec/ and share/"
for entry in bin/switchboard libexec/switchboard-server libexec/appsettings.json \
  share/switchboard/ui/index.html share/switchboard/VERSION share/switchboard/LICENSE; do
  grep -qx "\(\./\)\{0,1\}$entry" <<<"$listing" || fail "archive is missing $entry"
done
grep -q "dotnet publish Switchboard.Api/Switchboard.Api.csproj -c Release -r osx-arm64 --self-contained .*-p:RestoreLockedMode=true" "$repo/calls" \
  || fail "the server was not published self-contained for osx-arm64 with the locked dependencies"
grep -q "(in backend)" "$repo/calls" || fail "dotnet ran outside backend/ (global.json not applied)"
grep -q "npm --prefix .*/frontend ci" "$repo/calls" || fail "the web page dependencies were not installed with npm ci"
unpacked="$(scratch)"; tar -xzf "$archive" -C "$unpacked"
[ -x "$unpacked/bin/switchboard" ] || fail "the start command is not executable"
[ "$(cat "$unpacked/share/switchboard/VERSION")" = "1.2.3" ] || fail "VERSION is not the version given"
# The Homebrew recipe installs the archive into libexec and wraps libexec/<path>: that path must be in the archive.
recipe="$(node "$ROOT/.github/scripts/homebrew-formula.mjs" 1.2.3 "$(printf 'a%.0s' $(seq 64))" "$(printf 'b%.0s' $(seq 64))")"
wrapped="$(sed -n 's#.*write_exec_script libexec/"\([^"]*\)".*#\1#p' <<<"$recipe")"
[ -n "$wrapped" ] && [ -x "$unpacked/$wrapped" ] || fail "the recipe's start command ($wrapped) is not in the archive"
for folder in $(sed -n 's#.*libexec.install \(.*\)#\1#p' <<<"$recipe" | tr -d '",'); do
  [ -d "$unpacked/$folder" ] || fail "the recipe installs $folder, which the archive does not have"
done
if sh "$repo/scripts/package.sh" windows-x64 1.2.3 "$dist" > /dev/null 2>&1; then fail "an unknown platform was accepted"; fi
for version in "1.2/../../x" "1.2.3 extra" "" "-1"; do
  if CALLS="$repo/calls" PATH="$repo/bin:$PATH" sh "$repo/scripts/package.sh" osx-arm64 "$version" "$dist" > /dev/null 2>&1; then
    fail "the version '$version' was accepted"
  fi
done
echo "ok - package.sh builds a self-contained archive per Mac chip and refuses other platforms and odd versions"

# --- packaging/switchboard ------------------------------------------------------------------------------------------
installed() {
  local dir; dir="$(scratch)"
  mkdir -p "$dir/switchboard/bin" "$dir/switchboard/libexec" "$dir/switchboard/share/switchboard/ui" "$dir/tools" "$dir/state"
  cp "$ROOT/packaging/switchboard" "$dir/switchboard/bin/"
  echo 2.0.0 > "$dir/switchboard/share/switchboard/VERSION"
  cat > "$dir/switchboard/libexec/switchboard-server" <<'SH'
#!/bin/sh
echo "server in $(basename "$(pwd)") with $*" >> "$CALLS"
printf 'fresh-token' > "$Switchboard__StateDirectory/token"; sleep 1
SH
  # "open -Ra <app>" only asks whether the app is installed: Chrome is, unless NO_CHROME is set.
  cat > "$dir/tools/open" <<'SH'
#!/bin/sh
if [ "$1" = "-Ra" ]; then [ "$2" = "Google Chrome" ] && [ -z "${NO_CHROME:-}" ]; exit; fi
echo "open $*" >> "$CALLS"
SH
  printf '#!/bin/sh\nexit 0\n' > "$dir/tools/tmux"
  chmod +x "$dir/switchboard/bin/switchboard" "$dir/switchboard/libexec/switchboard-server" "$dir/tools/"*
  echo "$dir"
}

app="$(installed)"
printf 'old-token' > "$app/state/token"
CALLS="$app/calls" PATH="$app/tools:/usr/bin:/bin" Switchboard__Port=4998 Switchboard__StateDirectory="$app/state" \
  "$app/switchboard/bin/switchboard" > "$app/output" 2>&1 || { cat "$app/output" >&2; fail "the start command failed"; }
sleep 1
# The packaged version lets the server check for a newer release (update notice, ADR-0004 rule 8).
grep -qx "server in libexec with --Switchboard:UiRoot=$app/switchboard/share/switchboard/ui --Switchboard:Version=2.0.0" "$app/calls" \
  || { cat "$app/calls" >&2; fail "the server did not run from libexec with the packaged page and version"; }
# Chrome, when installed: Safari drops the Secure sign-in cookie on http://127.0.0.1 (Simon's test of 2026-12-09).
grep -qx "open -a Google Chrome http://127.0.0.1:4998/#token=fresh-token" "$app/calls" \
  || { cat "$app/calls" >&2; fail "Chrome was not opened with the new token"; }
grep -q "old-token" "$app/calls" && fail "an earlier start's token was opened"
echo "ok - the start command runs the packaged server and opens Chrome with the new token"

other="$(installed)"
NO_CHROME=1 CALLS="$other/calls" PATH="$other/tools:/usr/bin:/bin" Switchboard__Port=4998 Switchboard__StateDirectory="$other/state" \
  "$other/switchboard/bin/switchboard" > "$other/output" 2>&1 || { cat "$other/output" >&2; fail "the start command failed without Chrome"; }
sleep 1
grep -qx "open http://127.0.0.1:4998/#token=fresh-token" "$other/calls" \
  || { cat "$other/calls" >&2; fail "without Chrome, the default browser was not opened"; }
grep -q "Google Chrome" "$other/output" || fail "without Chrome, the start command did not say Chrome is needed"
echo "ok - without Chrome it opens the default browser and says Chrome is needed"

[ "$("$app/switchboard/bin/switchboard" --version)" = "2.0.0" ] || fail "--version does not print the packaged version"
echo "ok - --version prints the packaged version"

bare="$(installed)"; rm "$bare/tools/tmux"
# Only the tools the start command needs, so a tmux installed on the machine (CI has one) is not found.
for tool in cat dirname sleep; do ln -s "$(command -v "$tool")" "$bare/tools/$tool"; done
if CALLS="$bare/calls" PATH="$bare/tools" Switchboard__StateDirectory="$bare/state" \
  "$bare/switchboard/bin/switchboard" > "$bare/output" 2>&1; then fail "it started without tmux"; fi
grep -q "tmux is required" "$bare/output" || fail "a missing tmux is not explained"
[ ! -f "$bare/calls" ] || fail "the server ran without tmux"
echo "ok - without tmux it says what to install and starts nothing"

# --- The Mac runtime sections of the lock files ---------------------------------------------------------------------
# RuntimeIdentifiers (backend/Directory.Build.props) adds an osx-arm64 and an osx-x64 section to each app project's lock
# file. They hold no packages: the .NET runtime in the package comes from the SDK. A runtime-specific package appearing
# there would ship in the package, so it must be a deliberate, reviewed change: this check then fails until it is
# listed here.
for lock in "$ROOT"/backend/Switchboard.{Api,Application,Domain,Infrastructure}/packages.lock.json; do
  for rid in osx-arm64 osx-x64; do
    grep -q "\"net10.0/$rid\": {}" "$lock" || fail "$(basename "$(dirname "$lock")") lists packages for $rid: review them, then update this check"
  done
done
echo "ok - the Mac runtime sections of the lock files hold no packages"
