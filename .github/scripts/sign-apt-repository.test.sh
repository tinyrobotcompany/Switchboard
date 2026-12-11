#!/usr/bin/env bash
# Proves the signing of the apt repository (ADR-0009) with a throwaway key made here, never the real one: InRelease and
# Release.gpg verify against the public keyring the site publishes, and any change to Release breaks them.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
fail() { echo "FAIL: $1" >&2; exit 1; }
command -v gpg >/dev/null 2>&1 || fail "gpg is required to test the apt repository signing"
mkdir -p "$ROOT/.artifacts/tmp"
work="$(mktemp -d "$ROOT/.artifacts/tmp/sign-test.XXXXXX")"
# GnuPG's agent socket lives in its home folder, and a socket path may not exceed about 104 bytes: a home inside this
# checkout can be too deep, so the throwaway key's home is a short folder in the system's temporary folder.
maker="$(mktemp -d)"
trap 'gpgconf --homedir "$maker" --kill all >/dev/null 2>&1 || true; rm -rf "$work" "$maker"' EXIT

# A throwaway signing key, exported as the release's secret would hold it (armored private key).
gpg --homedir "$maker" --batch --quiet --passphrase '' --quick-gen-key "Throwaway apt test key" ed25519 sign 1d 2>/dev/null
key="$(gpg --homedir "$maker" --armor --export-secret-keys "Throwaway apt test key")"
fingerprint="$(gpg --homedir "$maker" --with-colons --list-keys "Throwaway apt test key" | awk -F: '/^fpr/ {print $10; exit}')"

site() { mkdir -p "$1/dists/stable"; printf 'Origin: Switchboard\nSuite: stable\nSHA256:\n abc 1 main/binary-amd64/Packages\n' > "$1/dists/stable/Release"; }

site "$work/site"
APT_SIGNING_KEY="$key" sh "$ROOT/.github/scripts/sign-apt-repository.sh" "$work/site" > "$work/output" 2>&1 \
  || { cat "$work/output" >&2; fail "signing failed"; }
for file in dists/stable/InRelease dists/stable/Release.gpg switchboard-archive-keyring.gpg; do
  [ -s "$work/site/$file" ] || fail "the site has no $file"
done
grep -q "BEGIN PGP SIGNED MESSAGE" "$work/site/dists/stable/InRelease" || fail "InRelease is not a clear-signed Release"
grep -q "^Suite: stable$" "$work/site/dists/stable/InRelease" || fail "InRelease does not hold the Release text"
# apt verifies with gpgv against the keyring named in signed-by: the published keyring must be enough.
gpgv --keyring "$work/site/switchboard-archive-keyring.gpg" "$work/site/dists/stable/InRelease" 2>/dev/null \
  || fail "InRelease does not verify against the published keyring"
gpgv --keyring "$work/site/switchboard-archive-keyring.gpg" "$work/site/dists/stable/Release.gpg" "$work/site/dists/stable/Release" 2>/dev/null \
  || fail "Release.gpg does not verify Release against the published keyring"
grep -q "$fingerprint" "$work/output" || fail "the signing key's fingerprint was not reported"
grep -q "PRIVATE KEY" "$work/output" && fail "the private key was printed"
echo "ok - it signs Release as InRelease and Release.gpg, and publishes a keyring that verifies both"

printf 'Suite: evil\n' >> "$work/site/dists/stable/Release"
if gpgv --keyring "$work/site/switchboard-archive-keyring.gpg" "$work/site/dists/stable/Release.gpg" "$work/site/dists/stable/Release" 2>/dev/null; then
  fail "a changed Release still verified"
fi
echo "ok - a changed Release no longer verifies"

site "$work/nokey"
if APT_SIGNING_KEY="" sh "$ROOT/.github/scripts/sign-apt-repository.sh" "$work/nokey" > "$work/output" 2>&1; then fail "it signed without a key"; fi
grep -q "APT_SIGNING_KEY" "$work/output" || fail "a missing key was not explained by its secret's name"
[ ! -e "$work/nokey/dists/stable/InRelease" ] || fail "an InRelease was written without a key"
echo "ok - without APT_SIGNING_KEY it stops and names the secret"
