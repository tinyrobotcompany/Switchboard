#!/bin/sh
# Runs inside a clean Debian or Ubuntu container before the apt repository is published (ADR-0009): apt reads the signed
# site from disk, trusting only the keyring the site publishes (signed-by, as users set it up), and must install the
# version just released. A bad signature, a broken index or another version fails it.
#   sh .github/scripts/check-apt-repository.sh <site-dir> <version>
set -eu
site="${1:-}"; version="${2:-}"
[ -n "$site" ] && [ -n "$version" ] || { echo "usage: sh .github/scripts/check-apt-repository.sh <site-dir> <version>" >&2; exit 2; }
sources="${APT_SOURCES_DIR:-/etc/apt/sources.list.d}"
export DEBIAN_FRONTEND=noninteractive

echo "deb [signed-by=$site/switchboard-archive-keyring.gpg] file:$site stable main" > "$sources/switchboard.list"
apt-get update -qq
apt-get install -y -qq --no-install-recommends switchboard
installed="$(switchboard --version)"
[ "$installed" = "$version" ] || { echo "apt installed switchboard $installed from the repository, not $version." >&2; exit 1; }
echo "$site: signed, read by apt through its own keyring, and installed switchboard $version."
