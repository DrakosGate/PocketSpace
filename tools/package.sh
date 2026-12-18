#!/usr/bin/env bash
# Builds the shippable Pocket Space builds into one folder (default ~/Desktop/PocketSpace):
#   Windows/  self-contained win-x64 publish
#   macOS/    PocketSpace.app (osx-arm64, bundles the Vulkan loader + MoltenVK, ad-hoc signed)
#   Linux/    self-contained linux-x64 publish + launcher, and a .tar.gz of it
#   Android/  Release APK (arm64) signed with the release keystore
# Runs on macOS. See README "Packaging".
#
# usage: tools/package.sh [out-dir] [--skip-android]
# env:   ANDROID_SDK  (default /opt/homebrew/share/android-commandlinetools)
#        JAVA_SDK     (default /Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home)
#        POCKETSPACE_KEYSTORE_DIR (default ~/.pocketspace: release.keystore + keystore.txt holding the password)
#        VULKAN_SDK   (optional; where libvulkan.1.dylib + libMoltenVK.dylib are taken from)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$HOME/Desktop/PocketSpace"
SKIP_ANDROID=0
for arg in "$@"; do
  case "$arg" in
    --skip-android) SKIP_ANDROID=1 ;;
    *) OUT="$arg" ;;
  esac
done
ANDROID_SDK="${ANDROID_SDK:-/opt/homebrew/share/android-commandlinetools}"
JAVA_SDK="${JAVA_SDK:-/Library/Java/JavaVirtualMachines/temurin-21.jdk/Contents/Home}"
KEYDIR="${POCKETSPACE_KEYSTORE_DIR:-$HOME/.pocketspace}"
VERSION="$(sed -n 's:.*<ApplicationDisplayVersion>\(.*\)</ApplicationDisplayVersion>.*:\1:p' "$ROOT/src/PocketSpace.Android/PocketSpace.Android.csproj")"
BUNDLE_ID=com.pocketspace.game
STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT

echo "== Pocket Space $VERSION -> $OUT"
rm -rf "$OUT"
mkdir -p "$OUT"

notices() { # licence + third-party notices (SDL etc.) of the Brutal packages the desktop head restores
  mkdir -p "$1"
  local pkg
  for pkg in $(grep -o '"path": "rocketwerkz[^"]*"' "$ROOT/src/PocketSpace.Desktop/obj/project.assets.json" | cut -d'"' -f4 | sort -u); do
    local dir="$HOME/.nuget/packages/$pkg"
    # every Brutal package carries the same BRUTAL License + NOTICE.txt (the licence requires shipping NOTICE.txt)
    [ -f "$dir/LICENSE.txt" ] && cp "$dir/LICENSE.txt" "$1/BRUTAL-LICENSE.txt"
    [ -f "$dir/NOTICE.txt" ] && cp "$dir/NOTICE.txt" "$1/NOTICE.txt"
    for f in "$dir"/LICENSES/*.txt; do [ -f "$f" ] && cp "$f" "$1/"; done
  done
  return 0
}

publish() { # rid outdir
  dotnet publish "$ROOT/src/PocketSpace.Desktop" -c Release -r "$1" --self-contained true \
    -p:DebugType=none -p:DebugSymbols=false -o "$2" -nologo -v quiet
  notices "$2/licenses"
}

# ---------------------------------------------------------------- Windows
echo "== Windows (win-x64)"
publish win-x64 "$OUT/Windows/PocketSpace"

# ---------------------------------------------------------------- Linux
echo "== Linux (linux-x64)"
LIN="$OUT/Linux/PocketSpace"
publish linux-x64 "$LIN"
cat > "$LIN/pocketspace.sh" <<'EOF'
#!/bin/sh
# Pocket Space launcher: runs the game from its own folder. Needs libvulkan.so.1 and a Vulkan GPU driver.
cd "$(dirname "$0")" && exec ./PocketSpace "$@"
EOF
chmod +x "$LIN/pocketspace.sh" "$LIN/PocketSpace"
# SDL now ships a single unversioned ELF. Keep the real file and supply its
# soname alias. Older packages ship a versioned binary and two copies.
SDL_FILES=("$LIN"/libSDL3.so.0.*)
if [ -s "${SDL_FILES[0]}" ]; then
  ln -sf "$(basename "${SDL_FILES[0]}")" "$LIN/libSDL3.so.0"
  ln -sf libSDL3.so.0 "$LIN/libSDL3.so"
elif [ -s "$LIN/libSDL3.so" ]; then
  ln -sf libSDL3.so "$LIN/libSDL3.so.0"
elif [ -s "$LIN/libSDL3.so.0" ]; then
  ln -sf libSDL3.so.0 "$LIN/libSDL3.so"
else
  echo "error: no Linux SDL3 library in publish output" >&2
  exit 1
fi
COPYFILE_DISABLE=1 tar -C "$OUT/Linux" -czf "$OUT/Linux/PocketSpace-$VERSION-linux-x64.tar.gz" PocketSpace

# ---------------------------------------------------------------- macOS
echo "== macOS (osx-arm64)"
VK_LIB=""
for d in "${VULKAN_SDK:+$VULKAN_SDK/lib}" $(ls -d "$HOME"/VulkanSDK/*/macOS/lib 2>/dev/null | sort -V -r) /usr/local/lib /opt/homebrew/lib; do
  if [ -n "$d" ] && [ -f "$d/libvulkan.1.dylib" ] && [ -f "$d/libMoltenVK.dylib" ]; then VK_LIB="$d"; break; fi
done
[ -n "$VK_LIB" ] || { echo "No Vulkan SDK (libvulkan.1.dylib + libMoltenVK.dylib) found; set VULKAN_SDK" >&2; exit 1; }
echo "   Vulkan loader + MoltenVK from $VK_LIB"

APP="$OUT/macOS/PocketSpace.app"
C="$APP/Contents"
publish osx-arm64 "$C/MacOS"
mkdir -p "$C/Frameworks" "$C/Resources/vulkan/icd.d"
# arm64 slices only (the SDK ships universal binaries); the loader is opened by absolute path, MoltenVK via the ICD JSON
lipo "$VK_LIB/libvulkan.1.dylib" -thin arm64 -output "$C/Frameworks/libvulkan.1.dylib" 2>/dev/null \
  || cp -L "$VK_LIB/libvulkan.1.dylib" "$C/Frameworks/libvulkan.1.dylib"
lipo "$VK_LIB/libMoltenVK.dylib" -thin arm64 -output "$C/Frameworks/libMoltenVK.dylib" 2>/dev/null \
  || cp -L "$VK_LIB/libMoltenVK.dylib" "$C/Frameworks/libMoltenVK.dylib"
cat > "$C/Resources/vulkan/icd.d/MoltenVK_icd.json" <<'EOF'
{
    "file_format_version": "1.0.0",
    "ICD": {
        "library_path": "../../../Frameworks/libMoltenVK.dylib",
        "api_version": "1.4.0",
        "is_portability_driver": true
    }
}
EOF
# licences: the loader and MoltenVK (Apache 2.0) + Brutal/SDL notices
mv "$C/MacOS/licenses" "$C/Resources/licenses"
cp "$ROOT/tools/licenses/"*.txt "$C/Resources/licenses/"
mkdir -p "$OUT/macOS/licenses" && cp "$C/Resources/licenses/"* "$OUT/macOS/licenses/"

# icon: the logo (art/logo.png, see tools/make_icons.py)
cp "$ROOT/art/logo.png" "$STAGE/icon.png"
ICONSET="$STAGE/PocketSpace.iconset"
mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s "$STAGE/icon.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z $((s * 2)) $((s * 2)) "$STAGE/icon.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$C/Resources/PocketSpace.icns"

cat > "$C/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>Pocket Space</string>
    <key>CFBundleDisplayName</key><string>Pocket Space</string>
    <key>CFBundleIdentifier</key><string>$BUNDLE_ID</string>
    <key>CFBundleExecutable</key><string>PocketSpace</string>
    <key>CFBundleIconFile</key><string>PocketSpace</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundleVersion</key><string>$VERSION</string>
    <key>LSMinimumSystemVersion</key><string>12.0</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.arcade-games</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSHumanReadableCopyright</key><string>Copyright 2026 Pocket Space</string>
</dict>
</plist>
EOF
chmod +x "$C/MacOS/PocketSpace"
xattr -cr "$APP"
codesign --force --deep -s - "$APP"
codesign --verify --deep --strict "$APP"

# ---------------------------------------------------------------- Android
if [ "$SKIP_ANDROID" = 0 ]; then
  echo "== Android (arm64, release keystore $KEYDIR/release.keystore)"
  [ -f "$KEYDIR/release.keystore" ] && [ -f "$KEYDIR/keystore.txt" ] \
    || { echo "Missing $KEYDIR/release.keystore or keystore.txt (see README \"Packaging\")" >&2; exit 1; }
  dotnet publish "$ROOT/src/PocketSpace.Android" -c Release -nologo -v quiet \
    -p:AndroidSdkDirectory="$ANDROID_SDK" -p:JavaSdkDirectory="$JAVA_SDK" \
    -p:AndroidPackageFormats='"apk;aab"' \
    -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$KEYDIR/release.keystore" \
    -p:AndroidSigningKeyAlias=pocketspace \
    -p:AndroidSigningStorePass="file:$KEYDIR/keystore.txt" -p:AndroidSigningKeyPass="file:$KEYDIR/keystore.txt" \
    -o "$STAGE/android"
  mkdir -p "$OUT/Android"
  cp "$STAGE/android/$BUNDLE_ID-Signed.apk" "$OUT/Android/PocketSpace-$VERSION-arm64.apk"
  [ -f "$STAGE/android/$BUNDLE_ID-Signed.aab" ] && cp "$STAGE/android/$BUNDLE_ID-Signed.aab" "$OUT/Android/PocketSpace-$VERSION.aab"
fi

# ---------------------------------------------------------------- README
sed "s/@VERSION@/$VERSION/g" "$ROOT/tools/package-readme.txt" > "$OUT/README.txt"
cp "$OUT/README.txt" "$OUT/macOS/README.txt"
for d in Windows Linux macOS Android; do [ -d "$OUT/$d" ] && cp "$C/Resources/licenses/NOTICE.txt" "$OUT/$d/NOTICE.txt"; done
# BRUTAL License 2.3: NOTICE.txt must ship alongside every copy; fail loudly rather than ship without it
for f in "$OUT"/*/NOTICE.txt "$OUT/Windows/PocketSpace/licenses/NOTICE.txt" "$OUT/Linux/PocketSpace/licenses/NOTICE.txt" \
  "$C/Resources/licenses/NOTICE.txt"; do
  [ -s "$f" ] || { echo "error: missing $f" >&2; exit 1; }
done
for d in Windows Linux macOS Android; do
  [ -d "$OUT/$d" ] && [ ! -s "$OUT/$d/NOTICE.txt" ] && { echo "error: $d has no NOTICE.txt" >&2; exit 1; }
done
tar tzf "$OUT/Linux/PocketSpace-$VERSION-linux-x64.tar.gz" | grep -q 'licenses/NOTICE.txt$' || { echo "error: the Linux tarball has no NOTICE.txt" >&2; exit 1; }
echo "== Done: $OUT"
du -sh "$OUT"/*
