#!/usr/bin/env bash
# Cuts a Pocket Space release on GitHub (origin) for Obtainium and direct downloads. Runs on macOS: locally, or in the
# Release workflow (.github/workflows/release.yml), which is the usual way to release.
#   1. works out the version: --bump major|minor|patch from the current one (ApplicationDisplayVersion in the Android
#      csproj; 0.9 counts as 0.9.0), or an explicit X.Y.Z
#   2. sets the versionName to it and the versionCode to major*1000000 + minor*1000 + patch (0.10.0 -> 10000,
#      1.0.0 -> 1000000); Android only installs an update with a higher versionCode
#   3. commits "Release v<version>" and tags v<version> (Obtainium compares the tag with the installed versionName)
#   4. builds everything with tools/package.sh (APK signed with the release keystore)
#   5. pushes master + the tag and creates the GitHub release with the APK and desktop archives attached
# If the build fails, the release commit and tag are undone and nothing is pushed.
#
# usage: tools/release.sh (--bump major|minor|patch | X.Y.Z) [--notes "text"] [--title "text"] [--prerelease]
#                         [--dry-run] [--out dir]
#   --notes      release notes; without them GitHub generates notes from the commits since the last release
#   --title      appended to the release name: "Pocket Space v0.10.0: <title>"
#   --prerelease marks the GitHub release as a prerelease (Obtainium only installs it with "include prereleases")
#   --dry-run    commits nothing, pushes nothing: builds and lists what would be uploaded
#   --out        keeps the built assets in this folder (default: a temp folder, deleted afterwards)
# needs: a clean master that matches origin, `gh` with write access to origin, the keystore
#        (POCKETSPACE_KEYSTORE_DIR, default ~/.pocketspace), and what tools/package.sh needs.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CSPROJ="$ROOT/src/PocketSpace.Android/PocketSpace.Android.csproj"
VERSION="" BUMP="" NOTES="" TITLE="" PRERELEASE=0 DRY=0 KEEP=""
usage() { echo "usage: tools/release.sh (--bump major|minor|patch | X.Y.Z) [--notes text] [--title text] [--prerelease] [--dry-run] [--out dir]" >&2; exit 1; }
while [ $# -gt 0 ]; do
  case "$1" in
    --bump) BUMP="$2"; shift ;;
    --notes) NOTES="$2"; shift ;;
    --title) TITLE="$2"; shift ;;
    --out) KEEP="$2"; shift ;;
    --prerelease) PRERELEASE=1 ;;
    --dry-run) DRY=1 ;;
    -*) usage ;;
    *) VERSION="$1" ;;
  esac
  shift
done

cd "$ROOT"
CUR="$(sed -n 's:.*<ApplicationDisplayVersion>\(.*\)</ApplicationDisplayVersion>.*:\1:p' "$CSPROJ")"
CUR_CODE="$(sed -n 's:.*<ApplicationVersion>\(.*\)</ApplicationVersion>.*:\1:p' "$CSPROJ")"
IFS=. read -r CMAJ CMIN CPAT <<< "$CUR"
CMAJ=${CMAJ:-0} CMIN=${CMIN:-0} CPAT=${CPAT:-0}
case "$BUMP" in
  major) VERSION="$((CMAJ + 1)).0.0" ;;
  minor) VERSION="$CMAJ.$((CMIN + 1)).0" ;;
  patch) VERSION="$CMAJ.$CMIN.$((CPAT + 1))" ;;
  "") ;;
  *) usage ;;
esac
[[ "$VERSION" =~ ^[0-9]+\.[0-9]{1,3}\.[0-9]{1,3}$ ]] || usage
TAG="v$VERSION"
IFS=. read -r MAJ MIN PAT <<< "$VERSION"
CODE=$(( 10#$MAJ * 1000000 + 10#$MIN * 1000 + 10#$PAT ))
echo "== Pocket Space $CUR (versionCode $CUR_CODE) -> $VERSION (versionCode $CODE)"

WORK="$(mktemp -d)"
OUT="${KEEP:-$WORK/PocketSpace}"
COMMITTED=0
cleanup() {
  local status=$?
  if [ "$COMMITTED" = 1 ]; then # failed between the release commit and the push: undo both
    echo "== Release failed; removing the local release commit and tag $TAG" >&2
    git tag -d "$TAG" >/dev/null 2>&1 || true
    git reset -q --keep HEAD~1 || true
  fi
  rm -rf "$WORK"
  exit $status
}
trap cleanup EXIT

if [ "$DRY" = 0 ]; then
  [ "$(git branch --show-current)" = master ] || { echo "error: not on master" >&2; exit 1; }
  [ -z "$(git status --porcelain --untracked-files=no)" ] || { echo "error: working tree has uncommitted changes" >&2; exit 1; }
  git fetch -q origin master --tags
  [ "$(git rev-parse HEAD)" = "$(git rev-parse origin/master)" ] || { echo "error: master doesn't match origin/master; pull or push first" >&2; exit 1; }
  git rev-parse -q --verify "refs/tags/$TAG" >/dev/null && { echo "error: tag $TAG already exists" >&2; exit 1; }
  [ "$CODE" -gt "$CUR_CODE" ] || { echo "error: versionCode $CODE must be greater than the current $CUR_CODE" >&2; exit 1; }
  if [ -z "${GITHUB_ACTIONS:-}" ]; then # the workflow's token can't report a permission; it is granted contents: write
    PERM="$(gh repo view --json viewerPermission -q .viewerPermission)"
    case "$PERM" in ADMIN|MAINTAIN|WRITE) ;; *) echo "error: gh account has $PERM access to origin; needs WRITE" >&2; exit 1 ;; esac
  fi

  sed -i '' "s:<ApplicationDisplayVersion>.*</ApplicationDisplayVersion>:<ApplicationDisplayVersion>$VERSION</ApplicationDisplayVersion>:; \
             s:<ApplicationVersion>.*</ApplicationVersion>:<ApplicationVersion>$CODE</ApplicationVersion>:" "$CSPROJ"
  git commit -qm "Release $TAG" -- "$CSPROJ"
  git tag "$TAG"
  COMMITTED=1
  echo "== Committed and tagged $TAG"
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
  echo "== Dry run: would release $TAG (versionCode $CODE); assets built as $V since a dry run bumps nothing:"
  ls -lh "${ASSETS[@]}"
  exit 0
fi

git push origin master "$TAG"
COMMITTED=0 # pushed: never undo from here
NAME="Pocket Space $TAG${TITLE:+: $TITLE}"
FLAGS=(--title "$NAME" --verify-tag)
if [ -n "$NOTES" ]; then FLAGS+=(--notes "$NOTES"); else FLAGS+=(--generate-notes); fi
[ "$PRERELEASE" = 1 ] && FLAGS+=(--prerelease)
gh release create "$TAG" "${ASSETS[@]}" "${FLAGS[@]}"
echo "== Released $TAG"
