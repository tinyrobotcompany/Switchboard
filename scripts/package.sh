#!/bin/sh
# Builds a release package for one Mac chip or Linux architecture: the server published self-contained (no .NET
# needed), the static web page, and the start command, as switchboard-<version>-<macos|linux>-<arm64|x64>.tar.gz
# (Homebrew route, Simon 2026-12-08; Linux, ADR-0009).
#   sh scripts/package.sh <osx-arm64|osx-x64|linux-x64|linux-arm64> <version> <out-dir>
set -eu

rid="${1:-}"; version="${2:-}"; out="${3:-}"
case "$rid" in
  osx-arm64) suffix=macos-arm64 ;;
  osx-x64) suffix=macos-x64 ;;
  linux-x64) suffix=linux-x64 ;;
  linux-arm64) suffix=linux-arm64 ;;
  *) echo "usage: sh scripts/package.sh <osx-arm64|osx-x64|linux-x64|linux-arm64> <version> <out-dir>" >&2; exit 2 ;;
esac
[ -n "$version" ] && [ -n "$out" ] || { echo "usage: sh scripts/package.sh <osx-arm64|osx-x64|linux-x64|linux-arm64> <version> <out-dir>" >&2; exit 2; }
# The version names the archive, so only a release version (1.2.3, or 1.2.3-rc.1) is accepted: no spaces, slashes or
# line breaks can reach a path.
newline='
'
case "$version" in *"$newline"*) echo "Not a release version: $version" >&2; exit 2 ;; esac
printf '%s' "$version" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+([-+][0-9A-Za-z.-]+)?$' \
  || { echo "Not a release version: $version" >&2; exit 2; }

root="$(cd "$(dirname "$0")/.." && pwd)"
work="$root/.artifacts/package/$rid"
package="$work/switchboard"
rm -rf "$work"
mkdir -p "$package/bin" "$package/libexec" "$package/share/switchboard"

npm --prefix "$root/frontend" ci
npm --prefix "$root/frontend" run build

# dotnet runs inside backend/ so backend/global.json pins the SDK.
(cd "$root/backend" && dotnet publish Switchboard.Api/Switchboard.Api.csproj -c Release -r "$rid" --self-contained \
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:RestoreLockedMode=true -o "$work/publish" --nologo -v quiet)

cp "$work/publish/Switchboard.Api" "$package/libexec/switchboard-server"
cp "$work/publish/appsettings.json" "$package/libexec/"
cp -R "$root/frontend/out" "$package/share/switchboard/ui"
cp "$root/packaging/switchboard" "$package/bin/switchboard"
chmod +x "$package/bin/switchboard" "$package/libexec/switchboard-server"
printf '%s\n' "$version" > "$package/share/switchboard/VERSION"
cp "$root/LICENSE" "$package/share/switchboard/LICENSE"

mkdir -p "$out"
# bin/, libexec/ and share/ at the archive's root: the Homebrew recipe installs exactly these, by name.
tar -czf "$out/switchboard-$version-$suffix.tar.gz" -C "$package" bin libexec share
echo "$out/switchboard-$version-$suffix.tar.gz"
