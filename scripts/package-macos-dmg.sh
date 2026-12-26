#!/usr/bin/env bash
# Собирает DMG «перетащите в Программы» из уже упакованного Tasker.app или
# Tasker-<версия>-<rid>.zip. Рядом с образом кладёт его SHA-256.
#
#   scripts/package-macos-dmg.sh [--output DIR] [--rid RID] [--version VER]
#                               [--volume NAME] <Tasker.app | zip>
#
# Версия и архитектура по умолчанию берутся из самого пакета (Info.plist и
# lipo), поэтому имя образа совпадает с именем zip: Tasker-<версия>-<rid>.dmg.
# Для папки с Tasker.app вывод по умолчанию — artifacts/app/<версия>/ в
# репозитории; для zip — папка, где лежит zip.
# create-dmg используется, если установлен (brew install create-dmg); без него
# hdiutil кладёт в образ ссылку на /Applications.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

usage() {
  cat <<'USAGE'
Usage: scripts/package-macos-dmg.sh [options] <Tasker.app | Tasker-<version>-<rid>.zip>

Options:
  --output DIR     output directory (default: artifacts/app/<version> for an
                   app bundle, the zip's directory for a zip archive)
  --rid RID        osx-arm64 or osx-x64 (default: read from the app binary)
  --version VER    version for the file name (default: from the app's Info.plist)
  --volume NAME    DMG volume name (default: "Tasker <version>")
  -h, --help       show this help
USAGE
}

fail() {
  echo "Error: $*" >&2
  exit 1
}

input=""
out=""
rid_arg=""
version_arg=""
volume_arg=""

while [ "$#" -gt 0 ]; do
  case "$1" in
    -o|--output)
      out="${2:?--output needs a directory}"
      shift 2
      ;;
    --rid)
      rid_arg="${2:?--rid needs a value}"
      shift 2
      ;;
    --version)
      version_arg="${2:?--version needs a value}"
      shift 2
      ;;
    --volume)
      volume_arg="${2:?--volume needs a name}"
      shift 2
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    --)
      shift
      break
      ;;
    -*)
      echo "Error: unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
    *)
      [ -z "$input" ] || fail "only one input is expected, got '$input' and '$1'"
      input="$1"
      shift
      ;;
  esac
done
while [ "$#" -gt 0 ]; do
  [ -z "$input" ] || fail "only one input is expected, got '$input' and '$1'"
  input="$1"
  shift
done

[ -n "$input" ] || { usage >&2; exit 2; }
[ -e "$input" ] || fail "input not found: $input"

work="$(mktemp -d "${TMPDIR:-/tmp}/tasker-dmg.XXXXXX")"
cleanup() { rm -rf "$work"; }
trap cleanup EXIT

extracted="$work/extracted"
mkdir -p "$extracted"

input_kind=""
case "$input" in
  *.zip)
    [ -f "$input" ] || fail "not a zip file: $input"
    /usr/bin/ditto -x -k "$input" "$extracted"
    input_kind="zip"
    ;;
  *.app)
    [ -d "$input" ] || fail "not an app bundle: $input"
    /usr/bin/ditto "$input" "$extracted/Tasker.app"
    input_kind="app"
    ;;
  *)
    if [ -d "$input" ] && [ -d "$input/Tasker.app" ]; then
      /usr/bin/ditto "$input/Tasker.app" "$extracted/Tasker.app"
      input_kind="app"
    else
      fail "expected Tasker.app, a directory containing it, or a Tasker zip: $input"
    fi
    ;;
esac

app="$extracted/Tasker.app"
[ -d "$app" ] || fail "the input does not contain Tasker.app at its top level"
[ -x "$app/Contents/MacOS/Tasker" ] || fail "Tasker.app has no executable"
[ -f "$app/Contents/Info.plist" ] || fail "Tasker.app has no Info.plist"

app_version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$app/Contents/Info.plist" 2>/dev/null || true)"
if [ -n "$version_arg" ] && [ -n "$app_version" ] && [ "$version_arg" != "$app_version" ]; then
  fail "the requested version $version_arg does not match the app version $app_version"
fi
version="${version_arg:-$app_version}"
[ -n "$version" ] || fail "could not read CFBundleShortVersionString from Info.plist"
case "$version" in
  *[!0-9A-Za-z.+-]*|"") fail "unsupported version: $version" ;;
esac

archs="$(/usr/bin/lipo -archs "$app/Contents/MacOS/Tasker" 2>/dev/null || true)"
inferred_rid=""
if [ "$archs" = "arm64" ]; then
  inferred_rid="osx-arm64"
elif [ "$archs" = "x86_64" ]; then
  inferred_rid="osx-x64"
fi
rid="${rid_arg:-$inferred_rid}"
if [ -z "$rid" ]; then
  fail "could not infer the architecture from '$archs'; pass --rid osx-arm64 or osx-x64"
fi
case "$rid" in
  osx-arm64|osx-x64) ;;
  *) fail "unknown RID: $rid (expected osx-arm64 or osx-x64)" ;;
esac

if [ -z "$out" ]; then
  if [ "$input_kind" = "zip" ]; then
    out="$(cd "$(dirname "$input")" && pwd)"
  else
    out="$root/artifacts/app/$version"
  fi
fi
mkdir -p "$out"
out="$(cd "$out" && pwd)"

name="Tasker-$version-$rid.dmg"
dmg="$out/$name"
volume="${volume_arg:-Tasker $version}"

plain="$work/dmg-plain"
mkdir -p "$plain"
/usr/bin/ditto "$app" "$plain/Tasker.app"

built=0
if command -v create-dmg >/dev/null 2>&1; then
  rm -f "$dmg"
  if create-dmg \
      --volname "$volume" \
      --window-size 540 380 \
      --icon-size 128 \
      --icon "Tasker.app" 140 180 \
      --app-drop-link 400 180 \
      --no-internet-enable \
      "$dmg" "$plain"; then
    built=1
  else
    echo "create-dmg failed; falling back to hdiutil" >&2
    rm -f "$dmg"
  fi
fi

if [ "$built" -ne 1 ]; then
  full="$work/dmg-full"
  mkdir -p "$full"
  /usr/bin/ditto "$app" "$full/Tasker.app"
  ln -s /Applications "$full/Applications"
  rm -f "$dmg"
  /usr/bin/hdiutil create -quiet -volname "$volume" -srcfolder "$full" -ov -format UDZO "$dmg"
fi

[ -f "$dmg" ] || fail "hdiutil/create-dmg did not produce $dmg"
(cd "$out" && rm -f "$name.sha256" && /usr/bin/shasum -a 256 "$name" > "$name.sha256")
echo "$dmg"
