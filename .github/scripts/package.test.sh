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
sha() { printf "$1%.0s" $(seq 64); }
recipe="$(node "$ROOT/.github/scripts/homebrew-formula.mjs" 1.2.3 "$(sha a)" "$(sha b)" "$(sha c)" "$(sha d)")"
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

# Linux (ADR-0009): the same layout, self-contained for each Linux architecture.
for arch in x64 arm64; do
  CALLS="$repo/calls" PATH="$repo/bin:$PATH" sh "$repo/scripts/package.sh" "linux-$arch" 1.2.3 "$dist" > "$repo/output" 2>&1 \
    || { cat "$repo/output" >&2; fail "package.sh failed for linux-$arch"; }
  linux="$dist/switchboard-1.2.3-linux-$arch.tar.gz"
  [ -f "$linux" ] || fail "no archive named switchboard-1.2.3-linux-$arch.tar.gz"
  [ "$(tar -tzf "$linux" | cut -d/ -f1 | grep -v '^\.$' | sort -u | tr '\n' ' ')" = "bin libexec share " ] \
    || fail "the linux-$arch archive root is not exactly bin/, libexec/ and share/"
  grep -q "dotnet publish Switchboard.Api/Switchboard.Api.csproj -c Release -r linux-$arch --self-contained .*-p:RestoreLockedMode=true" "$repo/calls" \
    || fail "the server was not published self-contained for linux-$arch with the locked dependencies"
done
echo "ok - package.sh builds a self-contained archive per Linux architecture"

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
  # The system it runs on: a Mac unless OS_NAME says otherwise, whatever machine runs these tests.
  printf '#!/bin/sh\necho "${OS_NAME:-Darwin}"\n' > "$dir/tools/uname"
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

# --- On Linux (ADR-0009) ----------------------------------------------------------------------------------------------
# Only the tools the start command needs and the stand-ins given, so a browser installed on the machine (GitHub's Ubuntu
# runners have Chrome) is never found. linux_app <browser stand-in>...: each one records how it was called.
linux_app() {
  local dir; dir="$(installed)"; rm "$dir/tools/open"
  for tool in cat dirname sleep basename; do ln -s "$(command -v "$tool")" "$dir/tools/$tool"; done
  for browser in "$@"; do printf '#!/bin/sh\necho "%s $*" >> "$CALLS"\n' "$browser" > "$dir/tools/$browser"; chmod +x "$dir/tools/$browser"; done
  echo "$dir"
}
linux_start() { # linux_start <dir>: runs the start command as on Linux.
  OS_NAME=Linux CALLS="$1/calls" PATH="$1/tools" Switchboard__Port=4998 Switchboard__StateDirectory="$1/state" \
    "$1/switchboard/bin/switchboard" > "$1/output" 2>&1 && status=0 || status=$?
  sleep 1; return "$status"
}
for chrome in google-chrome-stable google-chrome; do
  linux="$(linux_app "$chrome" xdg-open)"; linux_start "$linux" || { cat "$linux/output" >&2; fail "the start command failed on Linux"; }
  grep -qx "$chrome http://127.0.0.1:4998/#token=fresh-token" "$linux/calls" \
    || { cat "$linux/calls" >&2; fail "on Linux, Chrome ($chrome) was not opened with the new token"; }
  grep -q "^xdg-open" "$linux/calls" && fail "on Linux with Chrome, the default browser was opened too"
  grep -q "Google Chrome" "$linux/output" && fail "on Linux with Chrome, it said Chrome is needed"
done
echo "ok - on Linux it opens Chrome with the new token"

linux="$(linux_app xdg-open)"; linux_start "$linux" || { cat "$linux/output" >&2; fail "the start command failed on Linux without Chrome"; }
grep -qx "xdg-open http://127.0.0.1:4998/#token=fresh-token" "$linux/calls" \
  || { cat "$linux/calls" >&2; fail "on Linux without Chrome, the default browser was not opened"; }
grep -q "Google Chrome" "$linux/output" || fail "on Linux without Chrome, it did not say Chrome is needed"
grep -q "^server in libexec" "$linux/calls" || fail "on Linux without Chrome, the server did not start"
echo "ok - on Linux without Chrome it opens the default browser and says Chrome is needed"

linux="$(linux_app)"; linux_start "$linux" || { cat "$linux/output" >&2; fail "the start command failed with no browser"; }
grep -q "^server in libexec" "$linux/calls" || fail "with no browser at all, the server did not start"
grep -q "Google Chrome" "$linux/output" || fail "with no browser at all, it did not say Chrome is needed"
grep -q "fresh-token" "$linux/output" && fail "the sign-in token was printed (ADR-0004: never logged)"
echo "ok - on Linux with no browser at all it starts the server, asks for Chrome and never prints the token"

linux="$(linux_app google-chrome)"; rm "$linux/tools/tmux"
if linux_start "$linux"; then fail "it started without tmux on Linux"; fi
grep -q "tmux is required" "$linux/output" || fail "a missing tmux is not explained on Linux"
grep -q "brew install" "$linux/output" && fail "on Linux, the tmux hint names Homebrew"
grep -q "apt install tmux" "$linux/output" || { cat "$linux/output" >&2; fail "on Linux, the tmux hint does not name apt"; }
echo "ok - on Linux without tmux it names the system's package manager"

# Installed with apt (ADR-0009, "Tell, don't run"): the server is told, so its update notice gives the apt command.
# dpkg-query -S <file> names the package that installed a file; here, the start command's own file.
linux="$(linux_app google-chrome)"
printf '#!/bin/sh\n[ "$1" = -S ] && [ "$2" = "%s" ] && echo "switchboard: $2" && exit 0\nexit 1\n' \
  "$linux/switchboard/bin/switchboard" > "$linux/tools/dpkg-query"; chmod +x "$linux/tools/dpkg-query"
linux_start "$linux" || { cat "$linux/output" >&2; fail "the start command failed for an apt install"; }
grep -q "^server in libexec with .*--Switchboard:Installer=apt" "$linux/calls" \
  || { cat "$linux/calls" >&2; fail "an apt install did not tell the server it was installed with apt"; }
grep -q "sudo" "$linux/calls" && fail "the start command ran sudo"
echo "ok - installed with apt, it tells the server so, and never runs sudo"

linux="$(linux_app google-chrome)"
printf '#!/bin/sh\necho "dpkg-query: no path found matching pattern $2" >&2; exit 1\n' > "$linux/tools/dpkg-query"; chmod +x "$linux/tools/dpkg-query"
linux_start "$linux" || { cat "$linux/output" >&2; fail "the start command failed for an unpacked archive on Linux"; }
grep -q "Installer=" "$linux/calls" && fail "an install apt does not know was said to be from apt"
# A Mac of its own (Codex review of #147), whose dpkg-query even claims the start command: only Linux asks apt.
mac="$(installed)"
printf '#!/bin/sh\necho "switchboard: $2"\n' > "$mac/tools/dpkg-query"; chmod +x "$mac/tools/dpkg-query"
CALLS="$mac/calls" PATH="$mac/tools:/usr/bin:/bin" Switchboard__Port=4998 Switchboard__StateDirectory="$mac/state" \
  "$mac/switchboard/bin/switchboard" > "$mac/output" 2>&1 || { cat "$mac/output" >&2; fail "the start command failed on a Mac"; }
sleep 1
grep -q "^server in libexec" "$mac/calls" || { cat "$mac/calls" >&2; fail "the Mac server did not start"; }
grep -q "Installer=" "$mac/calls" && fail "a Mac install was said to be from apt"
echo "ok - an install apt does not know, or a Mac, names no installer"

# --- Automatic update at start (Simon, 2026-12-09) --------------------------------------------------------------------
# Running switchboard installs a newer release first, then starts it: no separate upgrade command. Stand-ins: curl
# answers GitHub's latest release (LATEST, or fails when unset); brew records what it is asked, knows this package as its
# Switchboard install (opt/ links to it) and, on upgrade, links opt/ to a package of LATEST, unless the recipe lags
# (RECIPE_LAGS); tmux says whether agents run (AGENTS) on Switchboard's own socket.
updatable() {
  local dir; dir="$(installed)"
  cat > "$dir/tools/curl" <<'SH'
#!/bin/sh
echo "curl $*" >> "$CALLS"
[ -n "${LATEST:-}" ] || exit 6
printf '{"url":"x","tag_name": "v%s","name":"Switchboard v%s"}\n' "$LATEST" "$LATEST"
SH
  cat > "$dir/tools/brew" <<'SH'
#!/bin/sh
echo "brew $*" >> "$CALLS"
case "$1" in
  list) [ "$*" = "list --versions switchboard" ] && echo "switchboard 2.0.0" ;;
  update) [ -z "${UPDATE_FAILS:-}" ] || exit 1 ;;
  outdated) printf '%s\n' switchboard ${TMUX_OUTDATED:+tmux} ;;
  upgrade)
    [ -z "${TMUX_OUTDATED:-}" ] || touch "$DIR/tmux-upgraded" # Homebrew upgrades an outdated tmux first.
    [ -z "${UPGRADE_FAILS:-}" ] || exit 1
    [ -z "${RECIPE_LAGS:-}" ] || exit 0 # Nothing newer in the recipe yet: Homebrew does nothing and succeeds.
    mkdir -p "$DIR/new/share/switchboard" && echo "$LATEST" > "$DIR/new/share/switchboard/VERSION"
    rm "$DIR/opt/libexec" && ln -s "$DIR/new" "$DIR/opt/libexec" ;;
  --prefix) if [ "${2:-}" = switchboard ]; then echo "$DIR/opt"; else echo "$PREFIX"; fi ;;
esac
SH
  # A tmux whose protocol changed (TMUX_PROTOCOL_CHANGES) cannot reach the server it did not start, once upgraded.
  cat > "$dir/tools/tmux" <<'SH'
#!/bin/sh
echo "tmux $*" >> "$CALLS"
[ -n "${AGENTS:-}" ] || exit 1
if [ -n "${TMUX_PROTOCOL_CHANGES:-}" ] && [ -f "$DIR/tmux-upgraded" ]; then echo "protocol version mismatch" >&2; exit 1; fi
case "$*" in *display*pid*) [ -z "${SERVER_ENDS:-}" ] || exit 1; echo "${SERVER_PID:-}" ;; esac # SERVER_ENDS: it ends just then.
SH
  mkdir -p "$dir/prefix/bin" "$dir/opt" && ln -s "$dir/switchboard" "$dir/opt/libexec"
  printf '#!/bin/sh\necho "new switchboard with $* (updated=$SWITCHBOARD_UPDATED)" >> "$CALLS"\n' > "$dir/prefix/bin/switchboard"
  chmod +x "$dir/tools/"* "$dir/prefix/bin/switchboard"
  echo "$dir"
}
start() { # start <dir> [VAR=value ...]: runs the start command with the stand-ins.
  local dir="$1"; shift
  env CALLS="$dir/calls" DIR="$dir" PATH="$dir/tools:/usr/bin:/bin" PREFIX="$dir/prefix" Switchboard__Port=4998 \
    Switchboard__StateDirectory="$dir/state" "$@" "$dir/switchboard/bin/switchboard" > "$dir/output" 2>&1
  sleep 1
}

new="$(updatable)"; start "$new" LATEST=2.1.0 || { cat "$new/output" >&2; fail "the update failed"; }
grep -qx "brew upgrade switchboard" "$new/calls" || { cat "$new/calls" >&2; fail "a newer release was not installed"; }
grep -qx "new switchboard with  (updated=1)" "$new/calls" || { cat "$new/calls" >&2; fail "the new release was not started"; }
grep -q "^server " "$new/calls" && fail "the old release started too"
grep -q "Updating Switchboard 2.0.0 to 2.1.0" "$new/output" || { cat "$new/output" >&2; fail "the update was not announced"; }
grep -q "User-Agent: Switchboard/2.0.0" "$new/calls" || fail "GitHub was not asked with the installed version only (ADR-0004 rule 8)"
echo "ok - a newer release is installed, then started, by running switchboard alone"

for latest in 2.0.0 1.9.9 "not-a-version"; do
  same="$(updatable)"; start "$same" LATEST="$latest" || fail "the start failed with latest $latest"
  grep -q "^brew upgrade" "$same/calls" && fail "an upgrade ran for latest $latest"
  grep -q "^server in libexec" "$same/calls" || fail "the installed release did not start for latest $latest"
done
echo "ok - up to date (or an unreadable answer), it starts the installed release without upgrading"

offline="$(updatable)"; start "$offline" || fail "the start failed offline"
grep -q "^brew update\|^brew upgrade" "$offline/calls" && fail "Homebrew ran although GitHub could not be reached"
grep -q "^server in libexec" "$offline/calls" || fail "offline, the installed release did not start"
echo "ok - offline, it starts the installed release"

broken="$(updatable)"; start "$broken" LATEST=2.1.0 UPGRADE_FAILS=1 || fail "a failed upgrade stopped the start"
grep -q "^server in libexec" "$broken/calls" || fail "after a failed upgrade, the installed release did not start"
grep -q "could not install 2.1.0" "$broken/output" || { cat "$broken/output" >&2; fail "a failed upgrade was not explained"; }
echo "ok - a failed upgrade starts the installed release and says so"

lag="$(updatable)"; start "$lag" LATEST=2.1.0 RECIPE_LAGS=1 || fail "the start failed while the recipe lags"
grep -q "^new switchboard" "$lag/calls" && fail "the old release was started as if updated (Codex review of #121)"
grep -q "^server in libexec" "$lag/calls" || fail "while the recipe lags, the installed release did not start"
grep -q "2.1.0 is not in Homebrew yet" "$lag/output" || { cat "$lag/output" >&2; fail "a lagging recipe was not explained"; }
nobrew="$(updatable)"; start "$nobrew" LATEST=2.1.0 UPDATE_FAILS=1 || fail "the start failed when brew update failed"
grep -q "^brew upgrade" "$nobrew/calls" && fail "it upgraded from recipes it could not refresh"
grep -q "^server in libexec" "$nobrew/calls" || fail "when brew update failed, the installed release did not start"
grep -q "could not install 2.1.0" "$nobrew/output" || { cat "$nobrew/output" >&2; fail "a failed brew update was not explained"; }
echo "ok - it starts the new release only once Homebrew has really installed it"

# Simon, 2026-12-09: an outdated tmux never blocks an update. tmux's client/server protocol (PROTOCOL_VERSION 8) has not
# changed from 3.3a to 3.8a, so the upgraded tmux still reaches the agents' server; if a future one cannot, it says so.
agents="$(updatable)"; start "$agents" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 || fail "the start failed with agents running"
grep -qx "brew upgrade switchboard" "$agents/calls" || { cat "$agents/output" >&2; fail "an outdated tmux blocked the update while agents run"; }
grep -q "^new switchboard" "$agents/calls" || fail "with agents running, the new release did not start"
grep -q "Not updating\|cannot reach" "$agents/output" && { cat "$agents/output" >&2; fail "a working update reported a problem"; }
quiet="$(updatable)"; start "$quiet" LATEST=2.1.0 TMUX_OUTDATED=1 || fail "the start failed with no agents running"
grep -qx "brew upgrade switchboard" "$quiet/calls" || fail "with no agents running, the update was skipped"
grep -q "^new switchboard" "$quiet/calls" || fail "with no agents running, the new release did not start"
echo "ok - an outdated tmux never blocks an update, with or without agents running"

bash -c 'exec -a "tmux -L switchboard new-session -d" sleep 60' & server=$! # The agents' tmux server, as ps shows it.
sleep 0.2
changed="$(updatable)"; start "$changed" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID="$server" || fail "the start failed"
kill "$server" 2>/dev/null || true
grep -q "^new switchboard" "$changed/calls" || fail "after a tmux upgrade, the new release did not start"
grep -q "The new tmux cannot reach the tmux server your agents run on" "$changed/output" \
  || { cat "$changed/output" >&2; fail "a tmux that lost the agents' server was not explained"; }
# Codex review of #126: the recovery must not need the new tmux, which just failed to reach that server.
grep -qE "tmux -L switchboard (attach|kill-server)" "$changed/output" && { cat "$changed/output" >&2; fail "the recovery relies on the tmux that cannot reach the server"; }
# Codex review of #126: the recovery names that exact server, read before the upgrade, not every matching process.
grep -q "kill $server\b" "$changed/output" || { cat "$changed/output" >&2; fail "the recovery does not name the agents' own server"; }
grep -q "pkill" "$changed/output" && fail "the recovery matches processes by name"
sleep 0 & gone=$!; wait "$gone" # A server that ended during the update: its process is gone.
ended="$(updatable)"; start "$ended" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID="$gone" || fail "the start failed"
grep -q "cannot reach\|kill " "$ended/output" && { cat "$ended/output" >&2; fail "agents that ended were said to run on"; }
grep -q "^new switchboard" "$ended/calls" || fail "after the agents ended, the new release did not start"
# Codex review of #126: the server is named only if it is still the very process seen before the upgrade (same start
# time and command), however ps shows tmux; a process id reused meanwhile, even by another tmux, or 0, is never named.
sleep 60 & plain=$!
titled="$(updatable)"; start "$titled" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID="$plain" || fail "the start failed"
kill "$plain" 2>/dev/null || true
grep -q "kill $plain\b" "$titled/output" || { cat "$titled/output" >&2; fail "a server whose ps line is not tmux's usual one was not named"; }
reused="$(updatable)"
cat > "$reused/tools/ps" <<'SH'
#!/bin/sh
# After the upgrade, the same process id belongs to another tmux, started later.
if [ -f "$DIR/tmux-upgraded" ]; then echo "Thu Dec 10 09:00:00 2026     tmux -L switchboard-other new-session"; else /bin/ps "$@"; fi
SH
chmod +x "$reused/tools/ps"
bash -c 'exec -a "tmux -L switchboard new-session -d" sleep 60' & other=$!
sleep 0.2
start "$reused" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID="$other" || fail "the start failed"
kill "$other" 2>/dev/null || true
grep -q "kill $other" "$reused/output" && { cat "$reused/output" >&2; fail "a process id reused by another tmux was named"; }
zero="$(updatable)"; start "$zero" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID=0 || fail "the start failed"
grep -q "kill 0" "$zero/output" && fail "process 0 was named"
# Codex review of #126: a server that ends just as its id is read never stops the start.
racing="$(updatable)"; start "$racing" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 SERVER_ENDS=1 || { cat "$racing/output" >&2; fail "a server ending as its id was read stopped the start"; }
grep -q "^new switchboard" "$racing/calls" || fail "after the server ended, the new release did not start"
# Codex review of #126: Homebrew upgrades tmux first, so the warning also comes when Switchboard's own upgrade then
# fails or is not in Homebrew yet.
for case in UPGRADE_FAILS RECIPE_LAGS; do
  bash -c 'exec -a "tmux -L switchboard new-session -d" sleep 60' & held=$!
  sleep 0.2
  half="$(updatable)"; start "$half" LATEST=2.1.0 TMUX_OUTDATED=1 AGENTS=1 TMUX_PROTOCOL_CHANGES=1 SERVER_PID="$held" "$case=1" || fail "the start failed ($case)"
  kill "$held" 2>/dev/null || true
  grep -q "kill $held\b" "$half/output" || { cat "$half/output" >&2; fail "tmux lost the agents' server but no warning came ($case)"; }
  grep -q "^server in libexec" "$half/calls" || fail "the installed release did not start ($case)"
done
echo "ok - if a new tmux cannot reach the agents' server, it says so plainly and still starts the new release"

off="$(updatable)"; start "$off" LATEST=2.1.0 SWITCHBOARD_NO_AUTO_UPDATE=1 || fail "the start failed with updates off"
grep -q "^curl\|^brew" "$off/calls" && fail "SWITCHBOARD_NO_AUTO_UPDATE=1 still checked or upgraded"
again="$(updatable)"; start "$again" LATEST=2.1.0 SWITCHBOARD_UPDATED=1 || fail "the start failed after an update"
grep -q "^curl\|^brew" "$again/calls" && fail "the freshly updated start checked again"
plain="$(updatable)"; rm "$plain/tools/brew"; start "$plain" LATEST=2.1.0 || fail "the start failed without Homebrew"
grep -q "^curl" "$plain/calls" && fail "an archive install without Homebrew asked GitHub to auto-update"
archive="$(updatable)"; rm "$archive/opt/libexec" && mkdir "$archive/opt/libexec" # Homebrew's Switchboard is another copy.
start "$archive" LATEST=2.1.0 || fail "an unpacked archive failed to start beside a Homebrew install"
grep -q "^curl\|^brew upgrade" "$archive/calls" && fail "an unpacked archive updated itself into the Homebrew install (Codex review of #121)"
grep -q "^server in libexec" "$archive/calls" || fail "the unpacked archive did not start itself"
echo "ok - it can be turned off, never loops, and leaves an install without Homebrew alone"

# --- The runtime sections of the lock files --------------------------------------------------------------------------
# RuntimeIdentifiers (backend/Directory.Build.props) adds an osx-arm64, osx-x64, linux-x64 and linux-arm64 section to each app project's lock
# file. They hold no packages: the .NET runtime in the package comes from the SDK. A runtime-specific package appearing
# there would ship in the package, so it must be a deliberate, reviewed change: this check then fails until it is
# listed here.
for lock in "$ROOT"/backend/Switchboard.{Api,Application,Domain,Infrastructure}/packages.lock.json; do
  for rid in osx-arm64 osx-x64 linux-x64 linux-arm64; do
    grep -q "\"net10.0/$rid\": {}" "$lock" || fail "$(basename "$(dirname "$lock")") lists packages for $rid: review them, then update this check"
  done
done
echo "ok - the Mac and Linux runtime sections of the lock files hold no packages"
