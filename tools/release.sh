#!/usr/bin/env bash
# Cuts a Pocket Space release on GitHub (origin) for Obtainium and direct downloads.
#   1. sets the Android versionName (ApplicationDisplayVersion) to <version> and the versionCode (ApplicationVersion)
#      to major*10000 + minor*100 + patch, reading the minor as a decimal (two digits: 0.7 = 0.70 -> 7000,
#      0.71 -> 7100, 0.8 -> 8000, 1.2.3 -> 12003); it must rise every release
#   2. commits "Release v<version>" and tags v<version> (Obtainium compares the tag with the installed versionName)
#   3. builds everything with tools/package.sh (APK signed with the release keystore)
#   4. pushes master + the tag and creates the GitHub release with the APK and desktop archives attached
#
# usage: tools/release.sh <version> [--notes "text"] [--prerelease] [--dry-run]
#   --dry-run    bumps nothing, commits nothing, pushes nothing: builds and lists what would be uploaded
#   --prerelease marks the GitHub release as a prerelease (Obtainium only installs it with "include prereleases")
# needs: a clean tree on master, `gh` logged in with write access to origin, the keystore in ~/.pocketspace.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CSPROJ="$ROOT/src/PocketSpace.Android/PocketSpace.Android.csproj"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
OUT="$WORK/PocketSpace"
VERSION="" NOTES="" PRERELEASE=0 DRY=0
while [ $# -gt 0 ]; do
  case "$1" in
    --notes) NOTES="$2"; shift ;;
    --prerelease) PRERELEASE=1 ;;
    --dry-run) DRY=1 ;;
    -*) echo "unknown option $1" >&2; exit 1 ;;
    *) VERSION="$1" ;;
  esac
  shift
done
[[ "$VERSION" =~ ^[0-9]+\.[0-9]{1,2}(\.[0-9]+)?$ ]] || { echo "usage: tools/release.sh <major.minor[.patch]> [--notes text] [--prerelease] [--dry-run]" >&2; exit 1; }
TAG="v$VERSION"
IFS=. read -r MAJ MIN PAT <<< "$VERSION"
[ ${#MIN} = 1 ] && MIN="${MIN}0" # 0.8 is 0.80, after 0.71
CODE=$(( MAJ * 10000 + 10#$MIN * 100 + ${PAT:-0} ))

cd "$ROOT"
CUR_CODE="$(sed -n 's:.*<ApplicationVersion>\(.*\)</ApplicationVersion>.*:\1:p' "$CSPROJ")"
if [ "$DRY" = 0 ]; then
  [ "$(git branch --show-current)" = master ] || { echo "error: not on master" >&2; exit 1; }
  [ -z "$(git status --porcelain --untracked-files=no)" ] || { echo "error: working tree has uncommitted changes" >&2; exit 1; }
  git rev-parse -q --verify "refs/tags/$TAG" >/dev/null && { echo "error: tag $TAG already exists" >&2; exit 1; }
  [ "$CODE" -gt "$CUR_CODE" ] || { echo "error: versionCode $CODE must be greater than the current $CUR_CODE" >&2; exit 1; }
  PERM="$(gh repo view --json viewerPermission -q .viewerPermission)"
  case "$PERM" in ADMIN|MAINTAIN|WRITE) ;; *) echo "error: gh account has $PERM access to origin; needs WRITE" >&2; exit 1 ;; esac

  sed -i '' "s:<ApplicationDisplayVersion>.*</ApplicationDisplayVersion>:<ApplicationDisplayVersion>$VERSION</ApplicationDisplayVersion>:; \
             s:<ApplicationVersion>.*</ApplicationVersion>:<ApplicationVersion>$CODE</ApplicationVersion>:" "$CSPROJ"
  git commit -qm "Release $TAG" -- "$CSPROJ"
  git tag "$TAG"
  echo "== Committed and tagged $TAG (versionCode $CODE)"
fi

"$ROOT/tools/package.sh" "$OUT"
V="$(sed -n 's:.*<ApplicationDisplayVersion>\(.*\)</ApplicationDisplayVersion>.*:\1:p' "$CSPROJ")"

# release assets: one APK (Obtainium picks the .apk), plus zipped desktop builds
ASSETS=("$OUT/Android/PocketSpace-$V-arm64.apk")
(cd "$OUT/Windows" && zip -qr "../PocketSpace-$V-win-x64.zip" .) && ASSETS+=("$OUT/PocketSpace-$V-win-x64.zip")
ditto -c -k --keepParent "$OUT/macOS/PocketSpace.app" "$OUT/PocketSpace-$V-macos-arm64.zip" && ASSETS+=("$OUT/PocketSpace-$V-macos-arm64.zip")
ASSETS+=("$OUT/Linux/PocketSpace-$V-linux-x64.tar.gz")
for a in "${ASSETS[@]}"; do [ -s "$a" ] || { echo "error: missing asset $a" >&2; exit 1; }; done

if [ "$DRY" = 1 ]; then
  echo "== Dry run: would release $TAG (versionCode $CODE); assets built as $V since a dry run bumps nothing:"; ls -lh "${ASSETS[@]}"; exit 0
fi

git push origin master "$TAG"
FLAGS=(--title "Pocket Space $TAG" --notes "${NOTES:-Pocket Space $TAG}" --verify-tag)
[ "$PRERELEASE" = 1 ] && FLAGS+=(--prerelease)
gh release create "$TAG" "${ASSETS[@]}" "${FLAGS[@]}"
echo "== Released $TAG"
