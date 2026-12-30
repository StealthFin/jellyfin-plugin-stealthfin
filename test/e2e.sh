#!/usr/bin/env bash
# End-to-end test of the StealthFin plugin against a throwaway Jellyfin in Docker.
# Usage: test/e2e.sh <work-dir> [image]
# E2E_DOCKER_ARGS="--device /dev/dri" E2E_HARDWARE=qsv also tests the chip of the host.
# Creates a fresh server with two test accounts; touches nothing else.
set -euo pipefail

WORK=${1:?work dir}
IMAGE=${2:-jellyfin/jellyfin:12.4}
NAME=${E2E_NAME:-stealthfin-plugin-e2e}
PORT=${E2E_PORT:-18097}
BASE=http://127.0.0.1:$PORT
HERE=$(cd "$(dirname "$0")/.." && pwd)
VER=$(sed -n "s:.*<AssemblyVersion>\(.*\)</AssemblyVersion>.*:\1:p" "$HERE/Jellyfin.Plugin.StealthFin/Jellyfin.Plugin.StealthFin.csproj")
PID=46863e4a-e2cb-4063-84ab-dc7afed43029

fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "ok   $*"; }

docker rm -f $NAME >/dev/null 2>&1 || true
rm -rf "$WORK" && mkdir -p "$WORK/config/plugins/StealthFin_$VER" "$WORK/media/movies"
# The packed plugin (build.sh): dll, meta.json with its imagePath, logo.png.
unzip -q "$HERE/artifacts/StealthFin_$VER.zip" -d "$WORK/config/plugins/StealthFin_$VER"

docker run -d --name $NAME ${E2E_DOCKER_ARGS:-} -p $PORT:8096 -v "$WORK/config:/config" -v "$WORK/media:/media" "$IMAGE" >/dev/null
trap '[ -n "${KEEP:-}" ] || docker rm -f $NAME >/dev/null 2>&1 || true' EXIT

ok=0
for _ in $(seq 120); do
  if curl -sf --max-time 3 $BASE/System/Info/Public 2>/dev/null | grep -q '"Version"'; then
    ok=$((ok + 1)); [ $ok -ge 3 ] && break
  else ok=0; fi
  sleep 2
done
[ $ok -ge 3 ] || fail "server did not come up"
echo "server up: $(curl -s $BASE/System/Info/Public | python3 -c 'import json,sys;print(json.load(sys.stdin)["Version"])')"

H='Content-Type: application/json'
auth() { echo "MediaBrowser Client=\"e2e\", Device=\"$1\", DeviceId=\"$1\", Version=\"1\"${2:+, Token=\"$2\"}"; }

curl -sf -X POST $BASE/Startup/Configuration -H "$H" -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null
curl -sf $BASE/Startup/User >/dev/null
curl -sf -X POST $BASE/Startup/User -H "$H" -d '{"Name":"tester","Password":"e2e-only"}' >/dev/null
curl -sf -X POST $BASE/Startup/Complete >/dev/null

login() {
  curl -sf -X POST $BASE/Users/AuthenticateByName -H "$H" -H "Authorization: $(auth "$1")" \
    -d "{\"Username\":\"$2\",\"Pw\":\"e2e-only\"}" | python3 -c 'import json,sys;d=json.load(sys.stdin);print(d["AccessToken"],d["User"]["Id"])'
}
set -- $(login dev-admin tester); TOKA=$1; ADMINID=$2
A=(-H "Authorization: $(auth dev-admin "$TOKA")")
curl -sf -X POST $BASE/Users/New -H "$H" "${A[@]}" -d '{"Name":"viewer","Password":"e2e-only"}' >/dev/null
set -- $(login dev-viewer viewer); TOKU=$1; VIEWERID=$2
U=(-H "Authorization: $(auth dev-viewer "$TOKU")")
curl -sf -X POST "$BASE/Library/VirtualFolders?name=Movies&collectionType=movies&paths=/media/movies&refreshLibrary=false" "${A[@]}" >/dev/null

code() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
get() { curl -sf "$BASE$1" "${@:2}"; }
py() { python3 -c "import json,sys;d=json.load(sys.stdin);$1"; }
DATA="$WORK/config/plugins/configurations/StealthFin"

# --- Badge --------------------------------------------------------------------
[ "$(code $BASE/StealthFin/ClientIcon)" = 200 ] || fail "badge not served"
[ "$(curl -s -o /dev/null -w '%{content_type}' $BASE/StealthFin/ClientIcon)" = image/png ] || fail "badge not a png"
pass "badge served without sign-in as png"

# --- Settings -----------------------------------------------------------------
[ "$(code $BASE/StealthFin/v1/config/resolved)" = 401 ] || fail "settings without token"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert sorted(d)==["home"], d' || fail "fresh settings hold more than the default home"
CONF=$(get /Plugins/$PID/Configuration "${A[@]}")
SET='{"episodeImage":{"locked":true,"value":"episode"},"detailPoster":{"locked":false,"value":true},"homeHideWatched":{"locked":true,"value":false},"mergeNextUp":{"locked":false,"value":false},"libraryGroup":{"locked":true,"value":true},"navigationBar":{"locked":false,"value":["Downloads","bogus","settings","settings","more","library","search","more"]},"startTimeout":{"locked":true,"value":20},"matchFrameRate":{"locked":false,"value":false},"themeMusicHome":{"locked":false,"value":false},"themeMusicDetail":{"locked":true,"value":true},"themeMusicVolume":{"locked":false,"value":45},"defaultBitrate":{"locked":true,"value":null},"seerr":{"url":"https://seerr.example","apiKey":"abc","nested":{"password":"x","keep":1}}}'
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['SettingsJson']=sys.argv[1];print(json.dumps(c))" "$SET" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${A[@]}" | py 'assert d["seerr"]["apiKey"]=="abc" and d["seerr"]["nested"]["password"]=="x", d' || fail "admin lacks secrets"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert "apiKey" not in d["seerr"] and "password" not in d["seerr"]["nested"] and d["seerr"]["nested"]["keep"]==1 and d["defaultBitrate"]=={"locked":True,"value":None}, d' || fail "viewer redaction"
get /StealthFin/config "${U[@]}" | py 'assert d["settings"]["seerr"]["url"]=="https://seerr.example" and "apiKey" not in d["settings"]["seerr"], d' || fail "legacy route"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["episodeImage"]=={"locked":True,"value":"episode"}, d' || fail "episodeImage not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["detailPoster"]=={"locked":False,"value":True}, d' || fail "detailPoster not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["homeHideWatched"]=={"locked":True,"value":False}, d' || fail "homeHideWatched not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["mergeNextUp"]=={"locked":False,"value":False}, d' || fail "mergeNextUp not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["libraryGroup"]=={"locked":True,"value":True}, d' || fail "libraryGroup not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["navigationBar"]=={"locked":False,"value":["downloads","settings","more","library","search","favorites","wishlist","genres"]}, d' || fail "navigationBar not cleaned in config/resolved"
WANT=$(sed -n 's:.*<AssemblyVersion>\(.*\)</AssemblyVersion>.*:\1:p' "$(dirname "$0")/../Jellyfin.Plugin.StealthFin/Jellyfin.Plugin.StealthFin.csproj")
get /Plugins "${A[@]}" | py "v=[p['Version'] for p in d if p['Id'].replace('-','').lower()=='46863e4ae2cb406384abdc7afed43029']; assert v and v[0]=='$WANT', (v, '$WANT')" || fail "version of the plugin not in the plugin list (the page shows it from there)"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["startTimeout"]=={"locked":True,"value":20} and d["themeMusicHome"]=={"locked":False,"value":False} and d["themeMusicDetail"]=={"locked":True,"value":True} and d["themeMusicVolume"]=={"locked":False,"value":45}, d' || fail "startTimeout or theme music not in config/resolved"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["matchFrameRate"]=={"locked":False,"value":False}, d' || fail "matchFrameRate not in config/resolved"
SEERR='{"seerr":{"enabled":{"locked":true,"value":true},"serverUrl":{"locked":true,"value":"https://wunsch.example.org"},"moderation":{"locked":true,"value":false},"showTab":{"locked":false,"value":true},"apiKey":"abc","autoLogin":true}}'
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['SettingsJson']=sys.argv[1];print(json.dumps(c))" "$SEERR" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 's=d["seerr"]; assert "apiKey" not in s and {k:s[k] for k in ("enabled","serverUrl","moderation","showTab")}=={"enabled":{"locked":True,"value":True},"serverUrl":{"locked":True,"value":"https://wunsch.example.org"},"moderation":{"locked":True,"value":False},"showTab":{"locked":False,"value":True}}, d' || fail "seerr block: viewer gets four fields, no apiKey"
get /StealthFin/v1/config/resolved "${A[@]}" | py 'assert d["seerr"]["apiKey"]=="abc" and d["seerr"]["autoLogin"] is True and d["seerr"]["enabled"]["value"] is True, d' || fail "seerr block: admin keeps old keys"
pass "seerr block: four fields for users, old keys only for admins"
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);assert c['HomeExcludedLibrariesLocked'] and c['LibraryPlayHiddenLocked'] and c['HiddenLibrariesLocked'];c['HomeExcludedLibraries']=['Movies'];c['LibraryPlayHidden']=['Movies'];c['LibraryPlayHiddenLocked']=False;c['HiddenLibraries']=['Movies'];c['HiddenLibrariesLocked']=False;print(json.dumps(c))" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["homeExcludedLibraries"]=={"locked":True,"value":["Movies"]} and d["libraryPlayHidden"]=={"locked":False,"value":["Movies"]} and d["hiddenLibraries"]=={"locked":False,"value":["Movies"]}, d' || fail "library lists: locked or default"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
pass "settings: admin gets secrets, viewer redacted, legacy route wraps them"

# --- Home rows -----------------------------------------------------------------
# A fresh install: the default rows, found by library type.
get /StealthFin/v1/config/resolved "${U[@]}" | py '
s=d["home"]["value"]["sections"]; assert d["home"]["locked"] is True
assert [x.get("title") for x in s]==["Weiterschauen","Als Nächstes","Kürzlich erschienen in Movies","Neueste in Movies","Bibliotheken"], s
assert s[3]["latest"]["parentId"] and "includeItemTypes" in s[3]["latest"], s[3]
assert s[2]["items"]["releasedOnly"] is True and s[2]["items"]["sortBy"]==["PremiereDate"] and s[2]["items"]["parentId"]==s[3]["latest"]["parentId"], s[2]
assert s[4]=={"title":"Bibliotheken","orientation":"horizontal","libraries":{}}, s[4]' || fail "default home rows"
HOMEROWS='[{"Title":"Continue Watching","Kind":"items","ItemTypes":["Movie","Episode"],"SortBy":"DatePlayed","SortOrder":"Descending","Filter":"IsResumable","Limit":0,"Orientation":"horizontal"},{"Title":"Next Up","Kind":"nextUp","Limit":5,"Orientation":"horizontal"},{"Title":"Neueste in Movies","Kind":"items","LibraryId":"abc123","ItemTypes":["Movie"],"SortBy":"DateCreated","SortOrder":"Ascending","Limit":12,"Orientation":"vertical"},{"Title":"Neu","Kind":"latest","ItemTypes":["Series"],"Orientation":"vertical"},{"Title":"Kommende Folgen","Kind":"upcoming","Limit":3,"Orientation":"horizontal"}]'
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['HomeRows']=json.loads(sys.argv[1]);c['HomeUseBuiltIn']=True;print(json.dumps(c))" "$HOMEROWS" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert "home" not in d, d' || fail "home rows sent while the built-in home is on"
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['HomeRows']=json.loads(sys.argv[1]);c['HomeUseBuiltIn']=False;print(json.dumps(c))" "$HOMEROWS" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py '
h=d["home"]; assert h["locked"] is True; s=h["value"]["sections"]; assert len(s)==5, s
assert s[0]=={"title":"Continue Watching","orientation":"horizontal","items":{"sortBy":["DatePlayed"],"sortOrder":["Descending"],"includeItemTypes":["Movie","Episode"],"filters":["IsResumable"]}}, s[0]
assert s[1]=={"title":"Next Up","orientation":"horizontal","nextUp":{"limit":5}}, s[1]
assert s[2]["items"]=={"sortBy":["DateCreated"],"sortOrder":["Ascending"],"includeItemTypes":["Movie"],"parentId":"abc123","limit":12}, s[2]
assert s[3]["latest"]=={"groupItems":True}, s[3]
assert s[4]=={"title":"Kommende Folgen","orientation":"horizontal","upcoming":{}}, s[4]' || fail "home rows (latest never filters Series)"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert len(d["home"]["value"]["sections"])==5, d' || fail "default rows come back"
pass "home rows: defaults by library type; own rows; nothing sent when the built-in home is on"

[ "$(code $BASE/Plugins/$PID/$VER/Image)" = 200 ] || fail "plugin image not served"
get /web/configurationpages?enableInMainMenu=true "${A[@]}" | py 'assert any(p["Name"]=="StealthFin" and p.get("MenuSection")=="server" for p in d), d' || fail "dashboard menu entry"
# Read as a whole first: grep -q stops at the first hit, and curl would fail on the closed pipe.
PAGE=$(curl -sf "$BASE/web/ConfigurationPage?name=StealthFin" "${A[@]}") || fail "settings page not served"
grep -q 'id="SfVersion"' <<<"$PAGE" || fail "settings page has no place for the version"
grep -q '"mergeNextUp"' <<<"$PAGE" || fail "settings page lacks mergeNextUp"
grep -q '"libraryGroup"' <<<"$PAGE" || fail "settings page lacks libraryGroup"
grep -q 'SfNavMode' <<<"$PAGE" || fail "settings page lacks the bar"
grep -q 'SfDcRun' <<<"$PAGE" || fail "settings page lacks the films for the device check"
pass "plugin image; sidebar entry"

# --- The account's own settings, for all its devices ---------------------------
[ "$(code $BASE/StealthFin/v1/settings/mine)" = 401 ] || fail "own settings without token"
get /StealthFin/v1/settings/mine "${U[@]}" | py 'assert d=={"values":{}}, d' || fail "own settings start empty"
curl -sf -X PUT $BASE/StealthFin/v1/settings/mine "${U[@]}" -H "$H" -d '{"values":{"subtitleSize":1.5,"libraryOptions":{"display":"row"},"skipIntro":"auto"}}' |
  py 'assert d["values"]["subtitleSize"]==1.5 and d["values"]["libraryOptions"]=={"display":"row"}, d' || fail "own settings write"
curl -sf -X PUT $BASE/StealthFin/v1/settings/mine "${U[@]}" -H "$H" -d '{"values":{"subtitleSize":2},"remove":["skipIntro"]}' >/dev/null
get /StealthFin/v1/settings/mine "${U[@]}" | py 'assert d["values"]=={"subtitleSize":2,"libraryOptions":{"display":"row"}}, d' || fail "own settings merge and remove"
get /StealthFin/v1/settings/mine "${A[@]}" | py 'assert d=={"values":{}}, d' || fail "own settings leak to another account"
[ "$(code -X PUT $BASE/StealthFin/v1/settings/mine "${U[@]}" -H "$H" -d '{"values":{"seerrApiKey":"x"}}')" = 400 ] || fail "a credential is stored"
[ "$(code -X PUT $BASE/StealthFin/v1/settings/mine "${U[@]}" -H "$H" -d '{"values":{"bad key":1}}')" = 400 ] || fail "a bad key is stored"
pass "own settings: per account, merged, no credentials"

# --- Data of the app, for all devices of the account ----------------------------
PACKAGE=$BASE/StealthFin/v1/data/mine/clips
[ "$(code $PACKAGE)" = 401 ] || fail "app data without token"
curl -sf $PACKAGE "${U[@]}" | py 'assert d=={"revision":0,"data":None}, d' || fail "app data starts empty"
curl -sf -X PUT $PACKAGE "${U[@]}" -H "$H" -d '{"revision":0,"data":"{\"a\":1}"}' | py 'assert d=={"revision":1}, d' || fail "app data write"
curl -sf $PACKAGE "${U[@]}" | py 'assert d=={"revision":1,"data":"{\"a\":1}"}, d' || fail "app data read"
[ "$(code -X PUT $PACKAGE "${U[@]}" -H "$H" -d '{"revision":0,"data":"old"}')" = 409 ] || fail "app data overwrites another device"
curl -s -X PUT $PACKAGE "${U[@]}" -H "$H" -d '{"revision":0,"data":"old"}' | py 'assert d["revision"]==1 and d["data"], d' || fail "conflict without the stored state"
curl -sf $PACKAGE "${A[@]}" | py 'assert d=={"revision":0,"data":None}, d' || fail "app data leaks to another account"
[ "$(code $BASE/StealthFin/v1/data/mine/Bad_Name "${U[@]}")" = 400 ] || fail "a bad name"
[ "$(code -X PUT $PACKAGE "${U[@]}" -H "$H" -d '{"revision":1,"data":{"a":1}}')" = 400 ] || fail "app data that is no text"
python3 -c 'import json;print(json.dumps({"revision":1,"data":"x"*(256*1024+1)}))' >"${TMPDIR:-/tmp}/sf-large.json"
[ "$(code -X PUT $PACKAGE "${U[@]}" -H "$H" -d @"${TMPDIR:-/tmp}/sf-large.json")" = 413 ] || fail "app data without a limit"
python3 -c 'import json;print(json.dumps({"revision":1,"data":"x"*(3*1024*1024)}))' >"${TMPDIR:-/tmp}/sf-large.json"
LARGE=$(code -X PUT $PACKAGE "${U[@]}" -H "$H" -d @"${TMPDIR:-/tmp}/sf-large.json")
# Refused before it is read: the server makes a 500 of it. A 413 is our own answer, after reading.
[ "$LARGE" = 500 ] || fail "a large request is read as a whole ($LARGE)"
curl -sf $PACKAGE "${U[@]}" | py 'assert d["revision"]==1, d' || fail "a refused request changed something"
rm -f "${TMPDIR:-/tmp}/sf-large.json"
pass "app data: per account, no lost changes, limited"

if [ -n "${E2E_HARDWARE:-}" ]; then
  get /System/Configuration/encoding "${A[@]}" | python3 -c "import json,sys;c=json.load(sys.stdin);c['HardwareAccelerationType']=sys.argv[1];c['EnableHardwareEncoding']=True;c['HardwareDecodingCodecs']=['h264','hevc'];print(json.dumps(c))" "$E2E_HARDWARE" |
    curl -sf -X POST $BASE/System/Configuration/encoding -H "$H" "${A[@]}" -d @- >/dev/null
fi

# --- Conversion info -----------------------------------------------------------
ROUTE=/StealthFin/v1/playback/conversion
docker exec $NAME sh -c 'mkdir -p "/media/movies/Test -codec:v:0 film (2020)" && /usr/lib/jellyfin-ffmpeg/ffmpeg -v error -y -f lavfi -i testsrc2=size=1280x720:rate=25 -f lavfi -i sine=frequency=440 -t 1200 -c:v libx264 -preset ultrafast -c:a ac3 "/media/movies/Test -codec:v:0 film (2020)/Test -codec:v:0 film (2020).mkv"' || fail "test film"
curl -sf -X POST $BASE/Library/Refresh "${A[@]}" >/dev/null
FILM=
for _ in $(seq 60); do
  FILM=$(get "/Items?recursive=true&includeItemTypes=Movie&fields=MediaSources&userId=$VIEWERID" "${U[@]}" | py 'i=[x for x in d["Items"] if x.get("MediaSources",[{}])[0].get("MediaStreams")];print(i[0]["Id"] if i else "")')
  [ -n "$FILM" ] && break; sleep 1
done
[ -n "$FILM" ] || fail "test film not in the library"
[ "$(code "$BASE$ROUTE?playSessionId=x")" = 401 ] || fail "conversion info without token"
[ "$(code "$BASE$ROUTE?playSessionId=x" "${U[@]}")" = 404 ] || fail "conversion info without a conversion"
[ "$(code "$BASE$ROUTE" "${U[@]}")" = 404 ] || fail "conversion info without an id"
# conversion <copy the picture: true or false>: starts one and sets PLAY to its id
conversion() {
  local info url list
  info=$(curl -sf -X POST "$BASE/Items/$FILM/PlaybackInfo?userId=$VIEWERID" -H "$H" "${U[@]}" -d "{\"EnableDirectPlay\":false,\"EnableDirectStream\":false,\"AllowVideoStreamCopy\":$1,\"AllowAudioStreamCopy\":false,\"DeviceProfile\":{\"MaxStreamingBitrate\":200000000,\"TranscodingProfiles\":[{\"Type\":\"Video\",\"Context\":\"Streaming\",\"Protocol\":\"hls\",\"Container\":\"mp4\",\"VideoCodec\":\"h264\",\"AudioCodec\":\"aac\"}]}}")
  PLAY=$(echo "$info" | py 'print(d["PlaySessionId"])')
  url=$(echo "$info" | py 'print(d["MediaSources"][0]["TranscodingUrl"])')
  list=$(curl -sf "$BASE$url" "${U[@]}" | grep -v '^#' | head -1)
  curl -sf "$BASE${url%%/master*}/$list" "${U[@]}" -o "$WORK/list.m3u8"
  curl -sf --max-time 60 "$BASE${url%%/master*}/$(grep -v '^#' "$WORK/list.m3u8" | head -1)" "${U[@]}" -o /dev/null || fail "no picture from the conversion"
}
conversion false
SAID=$(get "$ROUTE?playSessionId=$PLAY" "${U[@]}") || fail "conversion info missing"
echo "     $SAID"
echo "$SAID" | EXPECT=${E2E_HARDWARE:-none} py '
import os; e=os.environ["EXPECT"]; v,a=d["video"],d["audio"]
# The server may decode with another interface of the same chip, such as vaapi before qsv.
assert d["version"]==1 and not v["copied"] and v["hardware"]==e and (v["decoder"]=="software")==(e=="none"), d
assert not a["copied"] and "aac" in a["encoder"] and a["hardware"]=="none", d' || fail "conversion info is wrong"
case $SAID in *media*|*cache*|*Test*) fail "conversion info gives a path away" ;; esac
[ "$(code "$BASE$ROUTE?playSessionId=$PLAY" "${A[@]}")" = 404 ] || fail "conversion info for another device"
curl -sf -X DELETE "$BASE/Videos/ActiveEncodings?deviceId=dev-viewer&playSessionId=$PLAY" "${U[@]}" >/dev/null
sleep 2
[ "$(code "$BASE$ROUTE?playSessionId=$PLAY" "${U[@]}")" = 404 ] || fail "conversion info after the end"
conversion true
get "$ROUTE?playSessionId=$PLAY" "${U[@]}" | py 'assert d["video"]["copied"] and "decoder" not in d["video"] and not d["audio"]["copied"], d' || fail "conversion info: copied picture"
pass "conversion info: what really runs, only for the device that plays, no paths"

# --- Dynamic range of a library ------------------------------------------------
RANGES=/StealthFin/v1/library/video-ranges
# mkvideo <dir> <file name> <sdr|hdr10|hlg>: a 2 second test video with that range
mkvideo() {
  local params="" dir; dir=$(dirname "$1/$2")
  case $3 in
    hdr10) params="colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc" ;;
    hlg) params="colorprim=bt2020:transfer=arib-std-b67:colormatrix=bt2020nc" ;;
  esac
  if [ "$3" = sdr ]; then
    docker exec $NAME sh -c "mkdir -p '$dir' && /usr/lib/jellyfin-ffmpeg/ffmpeg -v error -y -f lavfi -i testsrc2=size=320x180:rate=25 -t 2 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -an '$1/$2'" || fail "test video $3"
  else
    docker exec $NAME sh -c "mkdir -p '$dir' && /usr/lib/jellyfin-ffmpeg/ffmpeg -v error -y -f lavfi -i testsrc2=size=320x180:rate=25 -t 2 -c:v libx265 -preset ultrafast -pix_fmt yuv420p10le -x265-params '$params:log-level=error' -an '$1/$2'" || fail "test video $3"
  fi
}
# Every film gets a rating of its own, so that no rating found on the internet changes the test.
nfo() { docker exec $NAME sh -c "printf '<$2><mpaa>$3</mpaa></$2>' > '$1.nfo'"; }
mkvideo /media/hdr "Ten (2020)/Ten (2020).mkv" hdr10
mkvideo /media/hdr "Loop (2020)/Loop (2020).mkv" hlg
mkvideo /media/hdr "Plain (2020)/Plain (2020).mkv" sdr
mkvideo /media/hdr "Adult (2020)/Adult (2020).mkv" hdr10
nfo "/media/hdr/Ten (2020)/Ten (2020)" movie PG
nfo "/media/hdr/Loop (2020)/Loop (2020)" movie PG
nfo "/media/hdr/Plain (2020)/Plain (2020)" movie PG
nfo "/media/hdr/Adult (2020)/Adult (2020)" movie R
nfo "/media/movies/Test -codec:v:0 film (2020)/Test -codec:v:0 film (2020)" movie PG
mkvideo /media/secret "Hidden (2020)/Hidden (2020).mkv" hdr10
nfo "/media/secret/Hidden (2020)/Hidden (2020)" movie PG
mkvideo "/media/shows/Show (2020)/Season 1" "Show (2020) S01E01.mkv" hdr10
mkvideo "/media/shows/Show (2020)/Season 1" "Show (2020) S01E02.mkv" sdr
nfo "/media/shows/Show (2020)/tvshow" tvshow PG
# The second episode (SDR) is above the viewer's age limit: the series has no SDR pair for the viewer.
nfo "/media/shows/Show (2020)/Season 1/Show (2020) S01E02" episodedetails R
mkvideo "/media/secretshows/Secret Show (2020)/Season 1" "Secret Show (2020) S01E01.mkv" hdr10
nfo "/media/secretshows/Secret Show (2020)/tvshow" tvshow PG
for lib in "Hdr:movies:/media/hdr" "Secret:movies:/media/secret" "Shows:tvshows:/media/shows" "SecretShows:tvshows:/media/secretshows"; do
  IFS=: read -r n t pth <<<"$lib"
  curl -sf -X POST "$BASE/Library/VirtualFolders?name=$n&collectionType=$t&paths=$pth&refreshLibrary=false" "${A[@]}" >/dev/null
done
folder() { get /Library/VirtualFolders "${A[@]}" | py "print([f['ItemId'] for f in d if f['Name']=='$1'][0])"; }
LHDR=$(folder Hdr); LSECRET=$(folder Secret); LSECRETSHOWS=$(folder SecretShows); LSHOWS=$(folder Shows); LMOVIES=$(folder Movies)
# The viewer sees Movies, Hdr and Shows, not Secret, and no film above a PG rating.
get /Users/$VIEWERID "${A[@]}" | python3 -c "import json,sys;p=json.load(sys.stdin)['Policy'];p['EnableAllFolders']=False;p['EnabledFolders']=sys.argv[1:];p['MaxParentalRating']=10;p['BlockUnratedItems']=[];print(json.dumps(p))" "$LMOVIES" "$LHDR" "$LSHOWS" |
  curl -sf -X POST $BASE/Users/$VIEWERID/Policy -H "$H" "${A[@]}" -d @- >/dev/null
curl -sf -X POST $BASE/Library/Refresh "${A[@]}" >/dev/null
for _ in $(seq 90); do
  N=$(get "/Items?recursive=true&includeItemTypes=Movie,Episode&userId=$ADMINID" "${A[@]}" | py 'print(sum(1 for x in d["Items"] if x.get("RunTimeTicks")))')
  [ "$N" -ge 9 ] && break; sleep 2
done
[ "$N" -ge 9 ] || fail "range test videos not in the library ($N)"
names() { get "/Items?recursive=true&includeItemTypes=Movie,Episode,Series&fields=Path&userId=$ADMINID" "${A[@]}" | py 'print(json.dumps({x["Id"]:x["Path"].split("/")[-1].split(" ")[0]+(str(x["IndexNumber"]) if x["Type"]=="Episode" else "") for x in d["Items"]}))'; }
NAMES=$(names)
# kinds <json answer> -> "name:kind" sorted
kinds() { echo "$1" | NAMES="$NAMES" py 'import os;n=json.loads(os.environ["NAMES"]);print(",".join(sorted(n[i]+":"+k for i,k in d["items"])))'; }

[ "$(code "$BASE$RANGES?parentId=$LHDR")" = 401 ] || fail "ranges without token"
[ "$(code "$BASE$RANGES" "${U[@]}")" = 400 ] || fail "ranges without parentId"
[ "$(code "$BASE$RANGES?parentId=nonsense" "${U[@]}")" = 400 ] || fail "ranges with a bad parentId"
MANY=$(python3 -c 'import uuid;print("&".join("parentId="+uuid.uuid4().hex for _ in range(51)))')
[ "$(code "$BASE$RANGES?$MANY" "${U[@]}")" = 400 ] || fail "ranges with 51 libraries"
MANY=$(python3 -c 'import uuid;print("&".join("parentId="+uuid.uuid4().hex for _ in range(50)))')
[ "$(code "$BASE$RANGES?$MANY" "${U[@]}")" = 200 ] || fail "ranges with 50 libraries"

ADM=$(get "$RANGES?parentId=$LHDR" "${A[@]}")
echo "     $ADM"
echo "$ADM" | LHDR="$LHDR" py 'import os;assert d["version"]==1 and d["kinds"]==["SDR","HDR10","HDR10Plus","HLG","DV"] and d["libraries"]==[os.environ["LHDR"]] and all(len(i)==2 for i in d["items"]), d' || fail "ranges: shape"
[ "$(kinds "$ADM")" = "Adult:HDR10,Loop:HLG,Plain:SDR,Ten:HDR10" ] || fail "ranges of the admin: $(kinds "$ADM")"
VIEW=$(get "$RANGES?parentId=$LHDR,$LSECRET" "${U[@]}")
echo "$VIEW" | LHDR="$LHDR" py 'import os;assert d["libraries"]==[os.environ["LHDR"]], d' || fail "ranges: a library the viewer may not see is served"
[ "$(kinds "$VIEW")" = "Loop:HLG,Plain:SDR,Ten:HDR10" ] || fail "ranges of the viewer: $(kinds "$VIEW")"
get "$RANGES?parentId=$LSECRET" "${U[@]}" | py 'assert d["libraries"]==[] and d["items"]==[], d' || fail "ranges of a library the viewer may not see"
get "$RANGES?parentId=$LSECRET" "${A[@]}" | py 'assert len(d["items"])==1 and d["items"][0][1]=="HDR10", d' || fail "ranges of the secret library for the admin"
SHOWS=$(get "$RANGES?parentId=$LSHOWS&parentId=$LMOVIES" "${U[@]}")
[ "$(kinds "$SHOWS")" = "Show1:HDR10,Show:HDR10,Test:SDR" ] || fail "ranges of episodes, series and the first library (viewer): $(kinds "$SHOWS")"
ADMSHOWS=$(get "$RANGES?parentId=$LSHOWS" "${A[@]}")
[ "$(kinds "$ADMSHOWS")" = "Show1:HDR10,Show2:SDR,Show:HDR10,Show:SDR" ] || fail "series with mixed episodes: one pair per kind: $(kinds "$ADMSHOWS")"
case $ADM$VIEW$SHOWS in *media*|*mkv*|*Ten*|*Test*) fail "ranges give a path or a name away" ;; esac
# Folders that are no library of the viewer: the root, and folders inside a library the viewer may not see.
ROOT=$(get /Items/Root "${A[@]}" | py 'print(d["Id"])')
PHYS=$(get "/Users/$ADMINID/Items/$LSECRET" "${A[@]}" | py 'print(d["ParentId"])')
SECRETIDS=$(get "/Items?recursive=true&fields=Path&userId=$ADMINID" "${A[@]}" | py 'print(" ".join(x["Id"] for x in d["Items"] if "/media/secret" in x.get("Path","")))')
inside() { get "/Items?recursive=true&includeItemTypes=$1&fields=Path&userId=$ADMINID" "${A[@]}" | py 'print([x["Id"] for x in d["Items"] if "/media/secretshows" in x["Path"]][0])'; }
for folder in "$ROOT" "$PHYS" "$(inside Series)" "$(inside Season)" "$LSECRET" "$LSECRETSHOWS"; do
  ANS=$(get "$RANGES?parentId=$folder" "${U[@]}")
  echo "$ANS" | SECRETIDS="$SECRETIDS" py 'import os;s=set(os.environ["SECRETIDS"].split());bad=[i for i,k in d["items"] if i in s];assert not bad, ("leak", d)' || fail "ranges: a folder that is no library of the viewer gives ids of a locked library ($folder)"
  echo "$ANS" | FOLDER="$folder" py 'import os;assert os.environ["FOLDER"] not in d["libraries"], d' || fail "ranges: a folder that is no library of the viewer is served ($folder)"
done
for folder in "$ROOT" "$PHYS" "$(inside Series)" "$(inside Season)"; do
  get "$RANGES?parentId=$folder" "${A[@]}" | py 'assert d["libraries"]==[] and d["items"]==[], d' || fail "ranges: a folder that is no library is served to the admin ($folder)"
done
[ "$(code "$BASE$RANGES?parentId=" "${U[@]}")" = 400 ] || fail "ranges with an empty parentId"
[ "$(code "$BASE$RANGES?parentId=$LHDR&parentId=" "${U[@]}")" = 400 ] || fail "ranges with a second, empty parentId"
pass "video ranges: only libraries of the account are served, no folders inside or above them"

# A later change of the library shows at once (the answer is kept in memory until then).
mkvideo /media/hdr "Late (2020)/Late (2020).mkv" hlg
nfo "/media/hdr/Late (2020)/Late (2020)" movie PG
curl -sf -X POST $BASE/Library/Refresh "${A[@]}" >/dev/null
for _ in $(seq 60); do
  [ "$(get "$RANGES?parentId=$LHDR" "${U[@]}" | py 'print(len(d["items"]))')" = 4 ] && break; sleep 2
done
NAMES=$(names)
[ "$(kinds "$(get "$RANGES?parentId=$LHDR" "${U[@]}")")" = "Late:HLG,Loop:HLG,Plain:SDR,Ten:HDR10" ] || fail "ranges after a new film"
mkvideo /media/hdr "Ten (2020)/Ten (2020).mkv" hlg
docker exec $NAME touch -d '2030-01-01' "/media/hdr/Ten (2020)/Ten (2020).mkv"
curl -sf -X POST "$BASE/Library/Refresh" "${A[@]}" >/dev/null
for _ in $(seq 60); do
  [ "$(kinds "$(get "$RANGES?parentId=$LHDR" "${U[@]}")")" = "Late:HLG,Loop:HLG,Plain:SDR,Ten:HLG" ] && break; sleep 2
done
[ "$(kinds "$(get "$RANGES?parentId=$LHDR" "${U[@]}")")" = "Late:HLG,Loop:HLG,Plain:SDR,Ten:HLG" ] || fail "ranges after a changed film"
# A removed series takes its episodes out of the memory.
get "$RANGES?parentId=$LSECRETSHOWS" "${A[@]}" | py 'assert len(d["items"])==2, d' || fail "ranges of the second series library before the removal"
curl -sf -X DELETE "$BASE/Items/$(inside Series)" "${A[@]}" >/dev/null || fail "removing the series"
for _ in $(seq 30); do
  [ "$(get "$RANGES?parentId=$LSECRETSHOWS" "${A[@]}" | py 'print(len(d["items"]))')" = 0 ] && break; sleep 1
done
get "$RANGES?parentId=$LSECRETSHOWS" "${A[@]}" | py 'assert d["items"]==[], d' || fail "ranges after a series was removed"
curl -s -o /dev/null -D - "$BASE$RANGES?parentId=$LHDR" "${U[@]}" | grep -i '^server-timing' | sed 's/^/     /'
pass "video ranges: kinds, own libraries and age limit only, no names or paths, changes show"

# --- Titles for the device check ------------------------------------------------
CHECK=/StealthFin/v1/check/films
# First without the search: the answers of 0.30.0, to the letter.
CONFON=$CONF
CONF=$(echo "$CONF" | py 'assert d["DeviceCheckSearch"] is True and d["DeviceCheckChoices"]==[], d;d["DeviceCheckSearch"]=False;print(json.dumps(d))') || fail "check films: the search is not on by default"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
[ "$(code $BASE$CHECK)" = 401 ] || fail "check films without token"
get $CHECK "${U[@]}" | py 'assert d=={"films":[]}, d' || fail "check films: an empty list is not an empty answer"
# Ids that are no title (invalid, empty, unknown, double) give an empty answer, not an error.
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['DeviceCheckFilms']=['nonsense','','00000000000000000000000000000000','0123456789abcdef0123456789abcdef','0123456789ABCDEF0123456789ABCDEF'];print(json.dumps(c))" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get $CHECK "${U[@]}" | py 'assert d=={"films":[]}, d' || fail "check films: unknown ids are served"
# A real list: the order stays, a double, an unknown id, a series and what the viewer may not see (another library,
# above the age limit) are left out; the admin sees all films.
NAMES=$(names)
CHECKIDS=$(echo "$NAMES" | py 'n={v:k for k,v in d.items()};print(json.dumps([n["Plain"],n["Hidden"],n["Adult"],"0123456789abcdef0123456789abcdef",n["Plain"].upper(),n["Ten"],n["Show"]]))')
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['DeviceCheckFilms']=json.loads(sys.argv[1]);print(json.dumps(c))" "$CHECKIDS" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get $CHECK "${U[@]}" | NAMES="$NAMES" py 'import os;n={v:k for k,v in json.loads(os.environ["NAMES"]).items()};assert d=={"films":[n["Plain"],n["Ten"]]}, d' || fail "check films of the viewer"
get $CHECK "${A[@]}" | NAMES="$NAMES" py 'import os;n={v:k for k,v in json.loads(os.environ["NAMES"]).items()};assert d=={"films":[n["Plain"],n["Hidden"],n["Adult"],n["Ten"]]}, d' || fail "check films of the admin"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
pass "check films: not without token, an empty or unusable list gives an empty answer, only titles the account may see"

# --- The plugin looks for the titles itself ---------------------------------------
SEARCH=$BASE/StealthFin/v1/check/search
# mkfilm <path> <sdr|hdr10|hlg> <sound codec>: 400 seconds long, one picture per second
mkfilm() {
  local video="-c:v libx264 -preset ultrafast -pix_fmt yuv420p"
  case $2 in
    hdr10) video="-c:v libx265 -preset ultrafast -pix_fmt yuv420p10le -x265-params colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc:log-level=error" ;;
    hlg) video="-c:v libx265 -preset ultrafast -pix_fmt yuv420p10le -x265-params colorprim=bt2020:transfer=arib-std-b67:colormatrix=bt2020nc:log-level=error" ;;
  esac
  docker exec $NAME sh -c "mkdir -p '$(dirname "$1")' && /usr/lib/jellyfin-ffmpeg/ffmpeg -v error -y -f lavfi -i testsrc2=size=320x180:rate=1 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 400 $video -c:a $3 '$1'" || fail "test film $1"
}
mkfilm "/media/hdr/Long (2020)/Long (2020).mkv" hdr10 eac3
nfo "/media/hdr/Long (2020)/Long (2020)" movie PG
mkfilm "/media/secret/Vault (2020)/Vault (2020).mkv" hdr10 libopus
nfo "/media/secret/Vault (2020)/Vault (2020)" movie PG
# Two versions of one film. Only the second one has HLG and FLAC.
mkfilm "/media/hdr/Twin (2020)/Twin (2020) - A.mkv" sdr aac
mkfilm "/media/hdr/Twin (2020)/Twin (2020) - B.mkv" hlg flac
docker exec $NAME sh -c "printf '<movie><mpaa>PG</mpaa></movie>' > '/media/hdr/Twin (2020)/movie.nfo'"
mkfilm "/media/hdr/Pair (2020)/Pair (2020).mkv" sdr pcm_s16le
nfo "/media/hdr/Pair (2020)/Pair (2020)" movie PG
# A copy that broke off: the only VP9 film, its header still says 400 seconds.
docker exec $NAME sh -c "mkdir -p '/media/hdr/Cut (2020)' && /usr/lib/jellyfin-ffmpeg/ffmpeg -v error -y -f lavfi -i testsrc2=size=1920x1080:rate=1 -t 400 -c:v libvpx-vp9 -deadline realtime -cpu-used 8 -b:v 2M -an /tmp/whole.mkv && head -c 600000 /tmp/whole.mkv > '/media/hdr/Cut (2020)/Cut (2020).mkv'" || fail "test film Cut"
nfo "/media/hdr/Cut (2020)/Cut (2020)" movie PG
echo "$CONFON" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
curl -sf -X POST $BASE/Library/Refresh "${A[@]}" >/dev/null
for _ in $(seq 90); do
  N=$(get "/Items?recursive=true&includeItemTypes=Movie&fields=MediaSources&userId=$ADMINID" "${A[@]}" | py 'print(sum(1 for x in d["Items"] if (x.get("RunTimeTicks") or 0)>=3000000000))')
  [ "$N" -ge 6 ] && break; sleep 2
done
[ "$N" -ge 6 ] || fail "long test films not in the library ($N)"
[ "$(code $SEARCH)" = 401 ] || fail "search state without token"
for how in GET POST DELETE; do [ "$(code -X $how $SEARCH "${U[@]}")" = 403 ] || fail "search open to a user ($how)"; done
[ "$(code "$BASE/StealthFin/v1/check/suggestions?format=sound.AC3" "${U[@]}")" = 403 ] || fail "suggestions open to a user"
[ "$(code "$BASE/StealthFin/v1/check/formats?ids=$FILM" "${U[@]}")" = 403 ] || fail "formats open to a user"
[ "$(code "$BASE/StealthFin/v1/check/suggestions?format=nonsense" "${A[@]}")" = 400 ] || fail "suggestions for an unknown format"
# The gaps count once a search has ended and the server has stopped changing its library.
searched() {
  for _ in $(seq 60); do
    curl -sf -X POST $SEARCH "${A[@]}" >/dev/null || fail "search does not start"
    sleep 2
    SEEN=$(get $CHECK "${U[@]}")
    echo "$SEEN" | grep -q '"notFound"' && break
  done
}
searched
echo "     $(curl -sf $SEARCH "${A[@]}" | py 'd["formats"]=sum(1 for f in d["formats"] if f["found"]);print(d)')"
NAMES=$(names)
echo "$SEEN" | NAMES="$NAMES" py '
import os; n=json.loads(os.environ["NAMES"]); films={n[i] for i in d["films"]}; gaps=set(d["notFound"])
assert films=={"Test","Long","Twin","Pair"}, (films, d)
assert not gaps & {"picture.H264.SDR","picture.HEVC.HDR10","picture.HEVC.HLG","sound.AC3","sound.EAC3","sound.AAC","sound.FLAC","sound.PCM"}, gaps
# The film that was cut off is not named, but nobody calls its format missing either.
assert "picture.VP9.SDR" not in gaps, gaps
assert {"sound.OPUS","picture.HEVC.DV5","sound.TRUEHD.ATMOS","picture.HEVC.SDR"} <= gaps, gaps' || fail "found films of the viewer: $SEEN"
get $CHECK "${A[@]}" | NAMES="$NAMES" py 'import os;n=json.loads(os.environ["NAMES"]);assert "Vault" in {n[i] for i in d["films"]} and "sound.OPUS" not in d["notFound"], d' || fail "found films of the admin"
case $SEEN in *media*|*mkv*|*Long*) fail "check films give a path or a name away" ;; esac
# A chosen film that the viewer may not see: another one takes its place, and the answer stays the one from before.
VAULT=$(echo "$NAMES" | py 'print([k for k,v in d.items() if v=="Vault"][0])')
echo "$CONFON" | python3 -c "import json,sys;c=json.load(sys.stdin);c['DeviceCheckChoices']=[{'Format':'picture.HEVC.HDR10','Film':sys.argv[1]}];print(json.dumps(c))" "$VAULT" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
[ "$(get $CHECK "${U[@]}")" = "$SEEN" ] || fail "a chosen film the viewer may not see changes the answer"
get $CHECK "${A[@]}" | VAULT="$VAULT" py 'import os;assert d["films"][0]==os.environ["VAULT"], d' || fail "a chosen film does not go first"
curl -sf $SEARCH "${A[@]}" | VAULT="$VAULT" py 'import os;f={x["id"]:x for x in d["formats"]}["picture.HEVC.HDR10"];assert f["chosen"]==os.environ["VAULT"] and f["found"], f' || fail "state of a chosen format"
get "/StealthFin/v1/check/formats?ids=$VAULT" "${A[@]}" | VAULT="$VAULT" py 'import os;assert d["formats"][os.environ["VAULT"]]==["picture.HEVC.HDR10","sound.OPUS"], d' || fail "formats of a film"
get "/StealthFin/v1/check/suggestions?format=sound.OPUS" "${A[@]}" | VAULT="$VAULT" py 'import os;assert d["films"]==[os.environ["VAULT"]], d' || fail "suggestions for a format"
echo "$CONFON" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
pass "check films: the plugin finds films itself, also other versions, only visible ones, a hidden choice is replaced and does not show"
# The hidden film becomes a version of a visible one: still nothing of it may show, neither found nor chosen.
PAIR=$(echo "$NAMES" | py 'print([k for k,v in d.items() if v=="Pair"][0])')
BEFORE=$SEEN
curl -sf -X POST "$BASE/Videos/MergeVersions?ids=$PAIR,$VAULT" "${A[@]}" >/dev/null || fail "versions are not merged"
[ "$(get "/Items/$PAIR?userId=$ADMINID" "${A[@]}" | py 'print(len(d["MediaSources"]))')" = 2 ] || fail "the film does not have two versions"
sleep 2
searched
[ "$SEEN" = "$BEFORE" ] || fail "a hidden version changes the answer: $BEFORE -> $SEEN"
for film in $PAIR $VAULT; do
  echo "$CONFON" | python3 -c "import json,sys;c=json.load(sys.stdin);c['DeviceCheckChoices']=[{'Format':'sound.OPUS','Film':sys.argv[1]}];print(json.dumps(c))" "$film" |
    curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
  get $CHECK "${U[@]}" | VAULT="$VAULT" py 'import os;assert os.environ["VAULT"] not in d["films"] and "sound.OPUS" in d["notFound"] and "sound.PCM" not in d["notFound"], d' || fail "a chosen film tells about its hidden version"
done
get $CHECK "${A[@]}" | py 'assert not {"sound.OPUS","sound.PCM"} & set(d["notFound"]), d' || fail "the admin does not get both versions"
echo "$CONFON" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
pass "check films: a hidden version of a visible film does not show"

# --- Account deleted ----------------------------------------------------------
[ -f "$DATA/${VIEWERID//-/}.packages.json" ] || fail "app data is not in a file of its own"
curl -sf -X DELETE $BASE/Users/$VIEWERID "${A[@]}" >/dev/null
sleep 1
ls "$DATA/${VIEWERID//-/}"* >/dev/null 2>&1 && fail "data kept after account deleted"
pass "data deleted with the account"

echo "all passed"
