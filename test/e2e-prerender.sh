#!/usr/bin/env bash
# End-to-end check of the image pre-rendering against a throwaway Jellyfin that is
# already running (no Docker needed): after the pre-render task ran, an app-style
# request (maxWidth=<step>&quality=90, no Accept header) must hit the resized-image
# cache (no new file); a width outside the ladder must create one.
# Usage: test/e2e-prerender.sh <base-url> <cache-dir> <media-dir>
#   media-dir holds one folder per movie, "Alpha" (poster 1000x1500, landscape 1280x720, backdrop 2400x1350)
#   and "Beta" (poster 400x600), each with a video file, as local images.
# The server must have the StealthFin plugin installed and be at the startup wizard.
set -euo pipefail

BASE=${1:?base url}
CACHE=${2:?cache dir}
MEDIA=${3:?media dir}
H='Content-Type: application/json'
fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "ok   $*"; }
auth() { echo "MediaBrowser Client=\"e2e\", Device=\"e2e\", DeviceId=\"e2e\", Version=\"1\"${1:+, Token=\"$1\"}"; }
py() { python3 -c "import json,sys;d=json.load(sys.stdin);$1"; }
files() { find "$CACHE" -type f -path '*resized*' | sort; }

if curl -sf $BASE/System/Info/Public | grep -q '"StartupWizardCompleted":false'; then
  curl -sf -X POST $BASE/Startup/Configuration -H "$H" -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null
  curl -sf $BASE/Startup/User >/dev/null
  curl -sf -X POST $BASE/Startup/User -H "$H" -d '{"Name":"tester","Password":"e2e-only"}' >/dev/null
  curl -sf -X POST $BASE/Startup/Complete >/dev/null
fi
TOK=$(curl -sf -X POST $BASE/Users/AuthenticateByName -H "$H" -H "Authorization: $(auth)" -d '{"Username":"tester","Pw":"e2e-only"}' | py 'print(d["AccessToken"])')
A=(-H "Authorization: $(auth "$TOK")")
# No internet fetchers: the images are the local files only.
OPTS='{"LibraryOptions":{"EnableInternetProviders":false,"EnableRealtimeMonitor":false,"MetadataSavers":[],"TypeOptions":[{"Type":"Movie","MetadataFetchers":[],"ImageFetchers":[]}]}}'
curl -s -X POST "$BASE/Library/VirtualFolders?name=Movies&collectionType=movies&paths=$MEDIA&refreshLibrary=true" -H "$H" "${A[@]}" -d "$OPTS" >/dev/null

for _ in $(seq 60); do
  n=$(curl -sf "$BASE/Items?Recursive=true&IncludeItemTypes=Movie" "${A[@]}" | py 'print(d["TotalRecordCount"])')
  [ "$n" = 2 ] && break
  sleep 2
done
[ "$n" = 2 ] || fail "library scan found $n movies"
sleep 15
items() { curl -sf "$BASE/Items?Recursive=true&IncludeItemTypes=Movie&Fields=ImageTags,BackdropImageTags" "${A[@]}"; }
IDA=$(items | py 'print([i["Id"] for i in d["Items"] if "Alpha" in i["Name"]][0])')
IDB=$(items | py 'print([i["Id"] for i in d["Items"] if "Beta" in i["Name"]][0])')
tag() { items | py "i=[i for i in d['Items'] if i['Id']=='$1'][0]; t=i['ImageTags'].get('$2') or (i['BackdropImageTags'] or [''])[0]; print(t)"; }
echo "items: A=$IDA B=$IDB; resized files before the task: $(files | wc -l)"

TASK=$(curl -sf $BASE/ScheduledTasks "${A[@]}" | py 'print([t["Id"] for t in d if t["Key"]=="StealthFinPrerenderImages"][0])') || fail "task not listed"
curl -sf -X POST $BASE/ScheduledTasks/Running/$TASK "${A[@]}" >/dev/null
for _ in $(seq 90); do
  st=$(curl -sf $BASE/ScheduledTasks/$TASK "${A[@]}" | py 'print(d["State"])')
  [ "$st" = Idle ] && break
  sleep 2
done
sleep 3
files > "$CACHE/../after-task.txt"
N0=$(wc -l < "$CACHE/../after-task.txt")
echo "resized files after the task: $N0"
sed 's|.*/||' "$CACHE/../after-task.txt" | tr '\n' ' '; echo

req() { # id type width -> http code (no Accept header, as the app)
  curl -s -o /dev/null -w '%{http_code}' -H 'Accept:' "$BASE/Items/$1/Images/$2?tag=$(tag "$1" "$2")&maxWidth=$3&quality=90"
}
check() { # id type width expect(hit|new)
  local before after c
  before=$(files | wc -l)
  c=$(req "$1" "$2" "$3")
  after=$(files | wc -l)
  [ "$c" = 200 ] || fail "$2 maxWidth=$3 gave HTTP $c"
  if [ "$4" = hit ]; then [ "$before" = "$after" ] || fail "$2 $3: cache miss ($before -> $after)"; echo "ok   $1 $2 maxWidth=$3 cache hit ($before files)"
  else [ $((after - before)) = 1 ] || fail "$2 $3: expected 1 new file ($before -> $after)"; echo "ok   $1 $2 maxWidth=$3 made 1 new file ($before -> $after)"; fi
}
for w in 128 192 256 320 384 448 512 640; do check $IDA Primary $w hit; done
for w in 192 256 320 384 448 576 704; do check $IDA Thumb $w hit; done
for w in 256 384 576 704 960 1280 1920; do check $IDA Backdrop $w hit; done
# B has a poster of 400 px: steps below it are cached, steps at or above are skipped (served as the original)
for w in 128 192 256 320 384; do check $IDB Primary $w hit; done
check $IDA Primary 300 new
check $IDA Backdrop 1000 new
echo "all passed"
