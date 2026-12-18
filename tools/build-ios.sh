#!/usr/bin/env bash
# Builds a signed Pocket Space .ipa for iOS devices and optionally installs it on a paired device over the
# network (or cable) with Apple's devicectl. Development signing: this Mac's "Apple Development" identity and a
# development profile for the bundle ID that includes the device. See src/PocketSpace.iOS/PocketSpace.iOS.csproj.
#
# usage: tools/build-ios.sh [--playtest] [--install <device name or UDID>] [--out <dir>]
# env:   DOTNET  a dotnet with the iOS workload (default: dotnet, else ~/.dotnet-desk/dotnet)
#        BUILD   CFBundleVersion (default: yymmddHHMM, so every build installs over the last)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/src/PocketSpace.iOS"
OUT="$HOME/Desktop/PocketSpace/iOS"
DEVICE=""
PLAYTEST=false
while [ $# -gt 0 ]; do
  case "$1" in
    --playtest) PLAYTEST=true; shift ;;
    --install) DEVICE="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    *) echo "usage: $0 [--playtest] [--install <device>] [--out <dir>]" >&2; exit 2 ;;
  esac
done

DOTNET="${DOTNET:-}"
if [ -z "$DOTNET" ]; then
  DOTNET=dotnet
  if ! dotnet workload list 2>/dev/null | grep -q '^ *\(ios\|maui\)' && [ -x "$HOME/.dotnet-desk/dotnet" ]; then
    DOTNET="$HOME/.dotnet-desk/dotnet"
  fi
fi
BUILD="${BUILD:-$(date +%y%m%d%H%M)}"

[ -f "$PROJECT/natives/ios-arm64/libSDL3.dylib" ] || "$ROOT/tools/build-ios-natives.sh"

echo "== Pocket Space iOS build $BUILD (playtest telemetry: $PLAYTEST)"
rm -rf "$OUT" && mkdir -p "$OUT"
"$DOTNET" publish "$PROJECT" -c Release -r ios-arm64 -p:ApplicationVersion="$BUILD" \
  -p:PlaytestTelemetry="$PLAYTEST" -p:CodesignKey="Apple Development" -p:IpaPackageDir="$OUT" -nologo -v q
IPA="$(ls "$OUT"/*.ipa)"
echo "== $IPA"

if [ -n "$DEVICE" ]; then
  echo "== Installing on $DEVICE"
  xcrun devicectl device install app --device "$DEVICE" "$IPA"
fi
