#!/usr/bin/env bash
# Builds the native libraries the iOS head needs, which the Brutal packages don't ship for iOS:
#   libSDL3.dylib  SDL 3.4.12 built from Brutal.Sdl.Native's own CMake (the same SDL commit plus Brutal's
#                  Brutal_SDL_* adapter exports the managed bindings call), for device and simulator
#   MoltenVK       the Vulkan implementation (MoltenVK.xcframework, dynamic), from the KhronosGroup release
# Output: src/PocketSpace.iOS/natives/{ios-arm64,iossimulator-arm64}/ (git-ignored). Downloads are cached in
# src/PocketSpace.iOS/natives/.cache. Needs Xcode, cmake + ninja and `gh` logged in with access to RocketWerkz
# (Brutal.Sdl is private). Run it once before building src/PocketSpace.iOS, and again after bumping these pins.
#
# usage: tools/build-ios-natives.sh [--clean]
set -euo pipefail

# Pins: RocketWerkz.Brutal.Sdl 2026.12.0 (Directory.Packages.props) was built from this brutal.sdl commit and SDL
# submodule (see its nuspec's <repository commit>); bump all three together.
BRUTAL_SDL_COMMIT=d34bc27f99200470e12e8299e826ef533074f7fe
SDL_COMMIT=f87239e71e42da91ca317a12eefb82cfbf3393eb # release-3.4.12
MOLTENVK_TAG=v1.4.2
IOS_MIN=15.0 # keep in step with SupportedOSPlatformVersion in PocketSpace.iOS.csproj

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/src/PocketSpace.iOS/natives"
CACHE="$OUT/.cache"
[ "${1:-}" = "--clean" ] && rm -rf "$OUT"
mkdir -p "$CACHE"

find_tool() { # name, extra candidates...
  local name="$1"; shift
  if command -v "$name" >/dev/null; then command -v "$name"; return; fi
  for c in "$@"; do [ -x "$c" ] && { echo "$c"; return; }; done
  echo "error: $name not found (brew install $name)" >&2; exit 1
}
CMAKE="$(find_tool cmake /opt/homebrew/bin/cmake "$HOME/Applications/CLion.app/Contents/bin/cmake/mac/aarch64/bin/cmake")"
NINJA="$(find_tool ninja /opt/homebrew/bin/ninja "$HOME/Applications/CLion.app/Contents/bin/ninja/mac/aarch64/ninja")"

# ---------------------------------------------------------------- sources
SRC="$CACHE/brutal.sdl-$BRUTAL_SDL_COMMIT"
if [ ! -f "$SRC/src/Brutal.Sdl.Native/SDL/CMakeLists.txt" ]; then
  echo "== Fetching brutal.sdl $BRUTAL_SDL_COMMIT and SDL $SDL_COMMIT"
  rm -rf "$SRC" && mkdir -p "$SRC"
  gh api "repos/RocketWerkz/brutal.sdl/tarball/$BRUTAL_SDL_COMMIT" | tar xz -C "$SRC" --strip-components 1
  rm -rf "$SRC/src/Brutal.Sdl.Native/SDL" && mkdir -p "$SRC/src/Brutal.Sdl.Native/SDL"
  gh api "repos/libsdl-org/SDL/tarball/$SDL_COMMIT" | tar xz -C "$SRC/src/Brutal.Sdl.Native/SDL" --strip-components 1
fi
# BrutalNative.cmake (from the RocketWerkz.Brutal.Interop.NativeBuild package) only adds install rules; not needed
mkdir -p "$CACHE/cmake"
echo 'function(brutal_install_native)
endfunction()' > "$CACHE/cmake/BrutalNative.cmake"

MVK="$CACHE/MoltenVK-$MOLTENVK_TAG"
if [ ! -d "$MVK/MoltenVK/MoltenVK/dynamic/MoltenVK.xcframework" ]; then
  echo "== Fetching MoltenVK $MOLTENVK_TAG"
  rm -rf "$MVK" && mkdir -p "$MVK"
  gh release download "$MOLTENVK_TAG" -R KhronosGroup/MoltenVK -p MoltenVK-all.tar -O - | tar x -C "$MVK"
fi

# ---------------------------------------------------------------- SDL
build_sdl() { # rid sysroot
  local rid="$1" sysroot="$2" build="$CACHE/build-sdl-$1-$BRUTAL_SDL_COMMIT" # per commit: CMake refuses a cache made from another source dir
  echo "== SDL3 ($rid)"
  "$CMAKE" -S "$SRC/src/Brutal.Sdl.Native" -B "$build" -G Ninja -DCMAKE_MAKE_PROGRAM="$NINJA" \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_SYSTEM_NAME=iOS -DCMAKE_OSX_SYSROOT="$sysroot" \
    -DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET="$IOS_MIN" \
    -DCMAKE_MODULE_PATH="$CACHE/cmake" \
    -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TEST_LIBRARY=OFF -DSDL_EXAMPLES=OFF >/dev/null
  "$CMAKE" --build "$build" >/dev/null
  mkdir -p "$OUT/$rid"
  # One file, found by the binding's "SDL3" import name next to the app's assemblies
  cp -L "$build/SDL/libSDL3.dylib" "$OUT/$rid/libSDL3.dylib"
  install_name_tool -id @executable_path/libSDL3.dylib "$OUT/$rid/libSDL3.dylib"
  local exports
  exports="$(nm -gU "$OUT/$rid/libSDL3.dylib")"
  for symbol in _SDL_RunApp _Brutal_SDL_SetError _Brutal_SDL_LogMessage; do
    grep -q " $symbol\$" <<<"$exports" || { echo "error: $symbol not exported" >&2; exit 1; }
  done
}
build_sdl ios-arm64 iphoneos
build_sdl iossimulator-arm64 iphonesimulator

# ---------------------------------------------------------------- MoltenVK
rm -rf "$OUT/MoltenVK.xcframework"
cp -R "$MVK/MoltenVK/MoltenVK/dynamic/MoltenVK.xcframework" "$OUT/"
cp "$MVK/MoltenVK/LICENSE" "$OUT/MoltenVK-LICENSE.txt"

echo "== Done: $OUT"
