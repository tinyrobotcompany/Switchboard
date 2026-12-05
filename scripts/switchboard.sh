#!/bin/sh
# Starts Switchboard (ADR-0004 "Start"): builds the web page if needed, runs the server on 127.0.0.1
# with that page, and opens Chrome with the start-up link once the server is listening.
#   sh scripts/switchboard.sh        Ctrl+C stops the server.
# Optional settings, read by the server too: Switchboard__Port (default 4820) and
# Switchboard__StateDirectory (default ~/.switchboard, where the server writes its token).
set -eu

root="$(cd "$(dirname "$0")/.." && pwd)"
port="${Switchboard__Port:-4820}"
token_file="${Switchboard__StateDirectory:-$HOME/.switchboard}/token"
frontend="$root/frontend"
server="$root/.artifacts/switchboard"

command -v npm >/dev/null 2>&1 || { echo "npm is required (see README)." >&2; exit 1; }
command -v dotnet >/dev/null 2>&1 || { echo "dotnet is required (see README)." >&2; exit 1; }

# npm keeps node_modules/.package-lock.json in step with the installed packages.
installed="$frontend/node_modules/.package-lock.json"
if [ ! -f "$installed" ] || [ -n "$(find "$frontend/package-lock.json" -newer "$installed")" ]; then
  npm --prefix "$frontend" ci
fi

page="$frontend/out/index.html"
if [ ! -f "$page" ] || [ -n "$(find "$frontend" \( -path "$frontend/node_modules" -o -path "$frontend/out" -o -path "$frontend/.next" \) -prune -o -type f -newer "$page" -print | head -n 1)" ]; then
  npm --prefix "$frontend" run build
fi

# dotnet runs inside backend/ so backend/global.json pins the SDK.
(cd "$root/backend" && dotnet build Switchboard.Api/Switchboard.Api.csproj -c Release -o "$server" --nologo -v quiet)

# The server writes a new token only once it is listening. Until then the file may still hold an
# earlier start's token, which must not be opened. $$ becomes the server's process id after exec below.
previous="$(cat "$token_file" 2>/dev/null || true)"
(
  while kill -0 $$ 2>/dev/null; do
    token="$(cat "$token_file" 2>/dev/null || true)"
    if [ -n "$token" ] && [ "$token" != "$previous" ]; then
      open -a "Google Chrome" "http://127.0.0.1:$port/#token=$token"
      exit 0
    fi
    sleep 0.2
  done
) &

cd "$server"
exec dotnet Switchboard.Api.dll --Switchboard:UiRoot="$frontend/out"
