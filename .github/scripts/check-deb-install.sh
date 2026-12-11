#!/bin/sh
# Runs inside a clean Debian or Ubuntu container, before a release publishes its .deb (ADR-0009): installs it with apt
# (which brings tmux and the libraries it needs), checks every installed file and the version, starts switchboard as a
# user would, needs /api/health to answer, then removes the package and checks nothing is left.
#   sh .github/scripts/check-deb-install.sh <switchboard_<version>_<arch>.deb>
set -eu
deb="${1:-}"
[ -n "$deb" ] || { echo "usage: sh .github/scripts/check-deb-install.sh <switchboard_<version>_<arch>.deb>" >&2; exit 2; }
lib="${SWITCHBOARD_LIB:-/usr/lib/switchboard}"
attempts="${SWITCHBOARD_HEALTH_ATTEMPTS:-100}"
export DEBIAN_FRONTEND=noninteractive

apt-get update -qq
apt-get install -y -qq --no-install-recommends "$deb" curl
dpkg --verify switchboard # Prints, and fails on, any installed file that differs from the package.
expected="$(dpkg-deb -f "$deb" Version)"
installed="$(switchboard --version)"
[ "$installed" = "$expected" ] || { echo "switchboard --version says $installed, not $expected." >&2; exit 1; }

log="$(mktemp)"
SWITCHBOARD_NO_AUTO_UPDATE=1 Switchboard__UpdateCheck=false switchboard > "$log" 2>&1 &
server=$!
healthy=""
i=0
while [ "$i" -lt "$attempts" ]; do
  if curl -fs http://127.0.0.1:4820/api/health > /dev/null; then healthy=1; break; fi
  sleep 0.3
  i=$((i + 1))
done
kill "$server" 2>/dev/null || true
wait "$server" 2>/dev/null || true
if [ -z "$healthy" ]; then
  echo "switchboard did not answer /api/health. Its output (the sign-in link left out):" >&2
  grep -v "token=" "$log" >&2 || true
  exit 1
fi

apt-get remove -y -qq switchboard
[ ! -e "$lib" ] || { echo "$lib is still there after apt-get remove." >&2; exit 1; }
echo "$deb: installed with apt, verified, started, answered /api/health and removed cleanly."
