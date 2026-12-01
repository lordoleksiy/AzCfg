#!/usr/bin/env bash
# Pack smoke test (ADR 0016): the packed `azcfg` tool must carry the UI and its static web assets, load the Blazor JS
# initializers and keep an interactive circuit (checked in a headless browser: needs Node 20.10+ and Chrome or Edge).
# Usage: pack-smoke.sh [package-dir]   (without an argument the Cli project is packed into a temp dir)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
work="$(mktemp -d)"
port=5199
pid=""

cleanup() {
  [ -n "$pid" ] && kill "$pid" 2>/dev/null || true
  sleep 1
  rm -rf "$work" 2>/dev/null || true
}
trap cleanup EXIT

fail() { echo "pack-smoke: FAIL - $*" >&2; [ -f "$work/out.txt" ] && sed 's/^/  out: /' "$work/out.txt" >&2; [ -f "$work/err.txt" ] && sed 's/^/  err: /' "$work/err.txt" >&2; exit 1; }

pkgdir="${1:-}"
if [ -z "$pkgdir" ]; then
  pkgdir="$work/pkg"
  dotnet pack "$root/src/AzCfg.Cli" -c Release -o "$pkgdir"
fi

nupkg="$(ls "$pkgdir"/AzCfg.*.nupkg | head -n 1)"
version="$(basename "$nupkg" .nupkg)"
version="${version#AzCfg.}"
echo "pack-smoke: installing AzCfg $version"
# The only source is the package folder: with --add-source an already published version could come from nuget.org.
# NuGet resolves a relative source against the config file, so copy the package next to it.
mkdir "$work/feed"
cp "$nupkg" "$work/feed/"
cat >"$work/nuget.config" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="pack-smoke" value="feed" />
  </packageSources>
</configuration>
XML
dotnet tool install --tool-path "$work/tool" --configfile "$work/nuget.config" --no-cache AzCfg --version "$version"

azcfg="$work/tool/azcfg"
[ -x "$azcfg" ] || azcfg="$work/tool/azcfg.exe"

# Run from an unrelated directory: assets must resolve from the install dir, not the cwd.
mkdir "$work/cwd"
( cd "$work/cwd" && exec "$azcfg" ui --demo --no-browser --json --port "$port" >"$work/out.txt" 2>"$work/err.txt" ) &
pid=$!

url=""
for _ in $(seq 1 60); do
  url="$(sed -nE 's/.*"url":"([^"]+)".*/\1/p' "$work/out.txt" 2>/dev/null | head -n 1)"
  [ -n "$url" ] && break
  kill -0 "$pid" 2>/dev/null || fail "azcfg ui exited before printing the url"
  sleep 1
done
[ -n "$url" ] || fail "no url printed within 60s"
echo "pack-smoke: url $url"

base="${url%%/login*}"

jar="$work/cookies.txt"
code="$(curl -s -c "$jar" -o /dev/null -w '%{http_code}' "$url")"
[ "$code" = "302" ] || fail "GET /login?t= expected 302, got $code"

expect_200() {
  local code
  code="$(curl -s -b "$jar" -o "${2:-/dev/null}" -w '%{http_code}' "$base/$1")"
  [ "$code" = "200" ] || fail "GET /$1 expected 200, got $code"
  echo "pack-smoke: /$1 -> 200"
}

expect_200 ""

# Blazor learns about JS initializers from <ApplicationName>.modules.json; an empty list means a dead UI.
expect_200 "_blazor/initializers" "$work/initializers.json"
fluent="Microsoft.FluentUI.AspNetCore.Components.lib.module.js"
grep -qF "$fluent" "$work/initializers.json" || fail "/_blazor/initializers does not list $fluent: $(cat "$work/initializers.json")"
for module in $(grep -oE '"[^"]+"' "$work/initializers.json" | tr -d '"'); do
  expect_200 "$module"
done

# Own static asset and one asset of each third-party library, taken from the installed package.
wwwroot="$(find "$work/tool/.store" -type d -name wwwroot | head -n 1)"
[ -n "$wwwroot" ] || fail "installed tool has no wwwroot"
for lib in Microsoft.FluentUI.AspNetCore.Components BlazorMonaco; do
  asset="$(find "$wwwroot/_content/$lib" -type f \( -name '*.js' -o -name '*.css' \) | head -n 1)"
  [ -n "$asset" ] || fail "package has no _content/$lib assets"
  expect_200 "${asset#"$wwwroot"/}"
done

# The flag enables the global WebSocket on Node 20; newer versions have it by default.
node --experimental-websocket "$root/.github/scripts/ui-circuit-check.mjs" "$url" || fail "headless browser check failed"

# A broken circuit or JS interop call is logged by the server even if the page still looks fine.
if grep -qE '^(fail|crit):|Unhandled exception' "$work/out.txt" "$work/err.txt"; then
  fail "the server logged errors"
fi

echo "pack-smoke: OK"
