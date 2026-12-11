#!/bin/sh
# Signs the apt repository site (ADR-0009) with the key in APT_SIGNING_KEY (an armored private key, the repository
# secret of that name): dists/stable/InRelease (Release, clear-signed) and dists/stable/Release.gpg (detached), and
# publishes the key's public half as switchboard-archive-keyring.gpg, the file users name in signed-by.
#   APT_SIGNING_KEY=... sh .github/scripts/sign-apt-repository.sh <site-dir>
# The key goes into a throwaway GnuPG home that is deleted on exit, and is never printed.
set -eu
site="${1:-}"
[ -n "$site" ] && [ -f "$site/dists/stable/Release" ] || { echo "usage: APT_SIGNING_KEY=... sh .github/scripts/sign-apt-repository.sh <site-dir>" >&2; exit 2; }
[ -n "${APT_SIGNING_KEY:-}" ] || { echo "APT_SIGNING_KEY is empty: the repository secret of that name must hold the armored signing key." >&2; exit 1; }

# A short home in the system's temporary folder: GnuPG's agent socket lives there, and a socket path is limited to about
# 104 bytes, which a home inside a deep checkout can exceed.
home="$(mktemp -d)"
trap 'gpgconf --homedir "$home" --kill all >/dev/null 2>&1 || true; rm -rf "$home"' EXIT
chmod 700 "$home"
printf '%s\n' "$APT_SIGNING_KEY" | gpg --homedir "$home" --batch --quiet --import 2>/dev/null
fingerprint="$(gpg --homedir "$home" --with-colons --list-secret-keys | awk -F: '/^fpr/ {print $10; exit}')"
[ -n "$fingerprint" ] || { echo "APT_SIGNING_KEY holds no secret key gpg can import." >&2; exit 1; }

sign() { gpg --homedir "$home" --batch --yes --quiet --pinentry-mode loopback --passphrase '' --digest-algo SHA512 --local-user "$fingerprint" "$@"; }
rm -f "$site/dists/stable/InRelease" "$site/dists/stable/Release.gpg"
sign --clearsign --output "$site/dists/stable/InRelease" "$site/dists/stable/Release"
sign --detach-sign --armor --output "$site/dists/stable/Release.gpg" "$site/dists/stable/Release"
gpg --homedir "$home" --batch --yes --export --output "$site/switchboard-archive-keyring.gpg" "$fingerprint"
echo "Signed $site/dists/stable/Release with key $fingerprint."
