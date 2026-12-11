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

# Asks /api/health through bash's own /dev/tcp (bash is part of every Debian and Ubuntu base system), so no HTTP tool
# has to be installed for it. The Host header is the one Switchboard accepts (ADR-0004).
healthy_now() {
  bash -c 'exec 3<>/dev/tcp/127.0.0.1/4820 && printf "GET /api/health HTTP/1.0\r\nHost: 127.0.0.1:4820\r\n\r\n" >&3 && cat <&3' \
    2>/dev/null | grep -q '"status":"ok"'
}
export DEBIAN_FRONTEND=noninteractive

apt-get update -qq
# The .deb alone: anything installed beside it could supply a dependency it forgot to declare (Codex review of #145).
apt-get install -y -qq --no-install-recommends "$deb"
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
  if healthy_now; then healthy=1; break; fi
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
