#!/usr/bin/env bash
# End-to-end test of the StealthFin plugin against a throwaway Jellyfin in Docker.
# Usage: test/e2e.sh <work-dir> [image]
# Creates a fresh server with two test accounts; touches nothing else.
set -euo pipefail

WORK=${1:?work dir}
IMAGE=${2:-jellyfin/jellyfin:12.4}
NAME=stealthfin-plugin-e2e
PORT=18097
BASE=http://127.0.0.1:$PORT
HERE=$(cd "$(dirname "$0")/.." && pwd)
VER=0.6.0.0
PID=46863e4a-e2cb-4063-84ab-dc7afed43029

fail() { echo "FAIL: $*" >&2; exit 1; }
pass() { echo "ok   $*"; }

docker rm -f $NAME >/dev/null 2>&1 || true
rm -rf "$WORK" && mkdir -p "$WORK/config/plugins/StealthFin_$VER" "$WORK/media/movies"
# The packed plugin (build.sh): dll, meta.json with its imagePath, logo.png.
unzip -q "$HERE/artifacts/StealthFin_$VER.zip" -d "$WORK/config/plugins/StealthFin_$VER"

FCMPORT=$((20000 + RANDOM % 20000))
FCMLOG="$WORK/fcm.log"; : > "$FCMLOG"
python3 "$HERE/test/fake_fcm.py" $FCMPORT "$FCMLOG" & FCMPID=$!
docker run -d --name $NAME --add-host host.docker.internal:host-gateway -p $PORT:8096 -v "$WORK/config:/config" -v "$WORK/media:/media" "$IMAGE" >/dev/null
trap '[ -n "${KEEP:-}" ] || docker rm -f $NAME >/dev/null 2>&1 || true; kill $FCMPID 2>/dev/null || true' EXIT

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
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert sorted(d)==["detailPreviewImageEnabled","home"] and d["detailPreviewImageEnabled"]=={"locked":False,"value":False}, d' || fail "fresh settings hold more than the default home and the detail image off"
CONF=$(get /Plugins/$PID/Configuration "${A[@]}")
SET='{"defaultBitrate":{"locked":true,"value":null},"seerr":{"url":"https://seerr.example","apiKey":"abc","nested":{"password":"x","keep":1}}}'
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['SettingsJson']=sys.argv[1];print(json.dumps(c))" "$SET" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${A[@]}" | py 'assert d["seerr"]["apiKey"]=="abc" and d["seerr"]["nested"]["password"]=="x", d' || fail "admin lacks secrets"
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert "apiKey" not in d["seerr"] and "password" not in d["seerr"]["nested"] and d["seerr"]["nested"]["keep"]==1 and d["defaultBitrate"]=={"locked":True,"value":None}, d' || fail "viewer redaction"
get /StealthFin/config "${U[@]}" | py 'assert d["settings"]["seerr"]["url"]=="https://seerr.example" and "apiKey" not in d["settings"]["seerr"], d' || fail "legacy route"
pass "settings: admin gets secrets, viewer redacted, legacy route wraps them"

# --- Language lists of the library filters, plugin image, menu entry -----------
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['LanguageFavorites']=['ger',' eng ','GER'];c['LanguageHidden']=['und','','qaa'];print(json.dumps(c))" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert d["languageFavorites"]=={"locked":True,"value":["ger","eng"]} and d["languageHidden"]=={"locked":True,"value":["und","qaa"]}, d' || fail "language lists"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert "languageFavorites" not in d and "languageHidden" not in d, d' || fail "empty language lists are left out"
# --- Home rows -----------------------------------------------------------------
# A fresh install: the default rows, found by library type.
get /StealthFin/v1/config/resolved "${U[@]}" | py '
s=d["home"]["value"]["sections"]; assert d["home"]["locked"] is True
assert [x.get("title") for x in s]==["Weiterschauen","Als Nächstes","Kürzlich erschienen in Movies","Neueste in Movies","Bibliotheken"], s
assert s[3]["latest"]["parentId"] and "includeItemTypes" in s[3]["latest"], s[3]
assert s[2]["items"]["releasedOnly"] is True and s[2]["items"]["sortBy"]==["PremiereDate"] and s[2]["items"]["parentId"]==s[3]["latest"]["parentId"], s[2]
assert s[4]=={"title":"Bibliotheken","orientation":"horizontal","libraries":{}}, s[4]' || fail "default home rows"
HOMEROWS='[{"Title":"Continue Watching","Kind":"items","ItemTypes":["Movie","Episode"],"SortBy":"DatePlayed","SortOrder":"Descending","Filter":"IsResumable","Limit":0,"Orientation":"horizontal"},{"Title":"Next Up","Kind":"nextUp","Limit":5,"Orientation":"horizontal"},{"Title":"Neueste in Movies","Kind":"items","LibraryId":"abc123","ItemTypes":["Movie"],"SortBy":"DateCreated","SortOrder":"Ascending","Limit":12,"Orientation":"vertical"},{"Title":"Neu","Kind":"latest","ItemTypes":["Series"],"Orientation":"vertical"}]'
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['HomeRows']=json.loads(sys.argv[1]);c['HomeUseBuiltIn']=True;print(json.dumps(c))" "$HOMEROWS" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert "home" not in d, d' || fail "home rows sent while the built-in home is on"
echo "$CONF" | python3 -c "import json,sys;c=json.load(sys.stdin);c['HomeRows']=json.loads(sys.argv[1]);c['HomeUseBuiltIn']=False;print(json.dumps(c))" "$HOMEROWS" |
  curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py '
h=d["home"]; assert h["locked"] is True; s=h["value"]["sections"]; assert len(s)==4, s
assert s[0]=={"title":"Continue Watching","orientation":"horizontal","items":{"sortBy":["DatePlayed"],"sortOrder":["Descending"],"includeItemTypes":["Movie","Episode"],"filters":["IsResumable"]}}, s[0]
assert s[1]=={"title":"Next Up","orientation":"horizontal","nextUp":{"limit":5}}, s[1]
assert s[2]["items"]=={"sortBy":["DateCreated"],"sortOrder":["Ascending"],"includeItemTypes":["Movie"],"parentId":"abc123","limit":12}, s[2]
assert s[3]["latest"]=={"groupItems":True}, s[3]' || fail "home rows (latest never filters Series)"
echo "$CONF" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
get /StealthFin/v1/config/resolved "${U[@]}" | py 'assert len(d["home"]["value"]["sections"])==5, d' || fail "default rows come back"
pass "home rows: defaults by library type; own rows; nothing sent when the built-in home is on"

[ "$(code $BASE/Plugins/$PID/$VER/Image)" = 200 ] || fail "plugin image not served"
get /web/configurationpages?enableInMainMenu=true "${A[@]}" | py 'assert any(p["Name"]=="StealthFin" and p.get("MenuSection")=="server" for p in d), d' || fail "dashboard menu entry"
pass "languages: favorites and hidden served locked and trimmed; plugin image; sidebar entry"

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

# --- Push devices -------------------------------------------------------------
REG='{"token":"fcm-token-1","deviceId":"phone-1","userId":"x","language":"de","serverUrl":"https://jf.example/","capabilities":{"channels":1,"categories":1}}'
[ "$(code -X POST $BASE/StealthFin/device -H "$H" "${A[@]}" -d "$REG")" = 204 ] || fail "register device"
py 'assert len(d["devices"])==1 and d["devices"][0]["serverUrl"]=="https://jf.example" and d["devices"][0]["channels"]==1, d' < "$DATA/${ADMINID//-/}.json" || fail "device stored"
[ "$(code -X POST $BASE/StealthFin/device -H "$H" "${A[@]}" -d '{"deviceId":"phone-1"}')" = 400 ] || fail "device without token accepted"
[ "$(code -X POST $BASE/StealthFin/device -H "$H" "${U[@]}" -d "$REG")" = 204 ] || fail "register on viewer"
py 'assert d["devices"]==[], d' < "$DATA/${ADMINID//-/}.json" || fail "same install still on admin"
[ "$(code -X DELETE $BASE/StealthFin/device/phone-1 "${U[@]}")" = 204 ] || fail "delete device"
py 'assert d["devices"]==[], d' < "$DATA/${VIEWERID//-/}.json" || fail "device not deleted"
pass "devices: register, validate, move between accounts, delete"

# --- Notification choices -----------------------------------------------------
get /StealthFin/v1/notifications/mine "${A[@]}" | py 'assert len(d["events"])==10 and all(e["enabled"] for e in d["events"]) and d["pause"] is None and d["follow"]=={"favorites":True,"started":True}, d' || fail "admin choices"
LIB=$(get /StealthFin/v1/notifications/mine "${U[@]}" | py 'assert len(d["events"])==3 and len(d["libraries"])==1, d; print(d["libraries"][0]["id"])') || fail "viewer choices"
get /StealthFin/v1/notifications/mine "${U[@]}" -o /dev/null
curl -sf -X PUT $BASE/StealthFin/v1/notifications/mine -H "$H" "${U[@]}" \
  -d "{\"events\":{\"itemAdded\":false,\"taskFailed\":false,\"bogus\":true},\"mutedLibraries\":[\"$LIB\",\"nope\"],\"follow\":{\"favorites\":false,\"started\":true}}" |
  py 'e={x["key"]:x["enabled"] for x in d["events"]}; assert e["itemAdded"] is False and "taskFailed" not in e and d["libraries"][0]["enabled"] is False and d["follow"]["favorites"] is False, d' || fail "update choices"
curl -sf -X POST $BASE/StealthFin/v1/notifications/mine/pause -H "$H" "${U[@]}" -d '{"hours":8}' | py 'assert d["pause"]["until"], d' || fail "pause 8h"
curl -sf -X POST $BASE/StealthFin/v1/notifications/mine/pause -H "$H" "${U[@]}" -d '{"hours":null}' | py 'assert d["pause"]=={"until":None}, d' || fail "pause open"
[ "$(code -X POST $BASE/StealthFin/v1/notifications/mine/pause -H "$H" "${U[@]}" -d '{"hours":-1}')" = 400 ] || fail "negative pause"
curl -sf -X DELETE $BASE/StealthFin/v1/notifications/mine/pause "${U[@]}" | py 'assert d["pause"] is None, d' || fail "resume"
SHOW=0123456789abcdef0123456789abcdef
curl -sf -X POST $BASE/StealthFin/v1/notifications/mine/shows/$SHOW/mute "${U[@]}" | py 'assert d["mutedShows"]==[{"id":"'$SHOW'","name":"'$SHOW'"}], d' || fail "mute show"
[ "$(code -X POST $BASE/StealthFin/v1/notifications/mine/shows/not-an-id/mute "${U[@]}")" = 400 ] || fail "bad show id"
curl -sf -X DELETE $BASE/StealthFin/v1/notifications/mine/shows/01234567-89ab-cdef-0123-456789abcdef/mute "${U[@]}" | py 'assert d["mutedShows"]==[], d' || fail "unmute show (dashed id)"
pass "choices: events by role, libraries, follow, pause, mute"

# --- Awaited titles -----------------------------------------------------------
AW=$BASE/StealthFin/v1/notifications/mine/awaited
curl -sf -X POST $AW -H "$H" "${U[@]}" -d '{"mediaType":"movie","tmdbId":603,"title":"Test Movie","year":1999}' | py 'assert len(d)==1 and d[0]["arrived"] is False and d[0]["title"]=="Test Movie", d' || fail "await"
curl -sf -X POST $AW -H "$H" "${U[@]}" -d '{"mediaType":"movie","tmdbId":603,"title":"Test Movie"}' | py 'assert len(d)==1, d' || fail "await twice"
curl -sf -X POST $AW -H "$H" "${U[@]}" -d '{"mediaType":"tv","tmdbId":1399,"tvdbId":121361,"title":"Show"}' | py 'assert len(d)==2, d' || fail "await tv"
[ "$(code -X POST $AW -H "$H" "${U[@]}" -d '{"mediaType":"book","tmdbId":1,"title":"x"}')" = 400 ] || fail "bad media type"
get /StealthFin/v1/notifications/mine/awaited "${A[@]}" | py 'assert d==[], d' || fail "awaited leaks to admin"
curl -sf -X DELETE $AW/movie/603 "${U[@]}" | py 'assert [a["tmdbId"] for a in d]==[1399], d' || fail "stop awaiting"
pass "awaited titles: add, dedupe, validate, per account, remove"

# --- Push ---------------------------------------------------------------------
[ "$(code -X POST $BASE/StealthFin/v1/notifications/mine/test "${A[@]}")" = 409 ] || fail "test push without account"
KEY=$(openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 2>/dev/null)
FAKE=http://host.docker.internal:$FCMPORT
get /Plugins/$PID/Configuration "${A[@]}" | python3 -c "
import json,sys
c=json.load(sys.stdin)
c['FirebaseServiceAccountJson']=json.dumps({'project_id':'p','client_email':'sa@p.iam','private_key':sys.argv[1],'token_uri':sys.argv[2]+'/token'})
c['FcmBaseUrl']=sys.argv[2]; c['NewItemDelaySeconds']=2
print(json.dumps(c))" "$KEY" "$FAKE" | curl -sf -X POST $BASE/Plugins/$PID/Configuration -H "$H" "${A[@]}" -d @- >/dev/null
reg() { curl -sf -X POST $BASE/StealthFin/device -H "$H" "${@:4}" -d "{\"token\":\"$1\",\"deviceId\":\"$2\",\"language\":\"$3\",\"capabilities\":{\"channels\":1,\"categories\":1}}"; }
reg tok-admin dev-admin de "${A[@]}"
reg gone-1 dev-viewer en "${U[@]}"
sent() { python3 -c "
import json,sys
for l in open(sys.argv[1]):
    m=json.loads(l)
    if m['token']==sys.argv[2]: print(json.dumps(m['data']))" "$FCMLOG" "$1"; }
get /StealthFin/v1/notifications/mine/test "${A[@]}" -X POST | py 'assert d=={"reached":1}, d' || fail "test push"
sent tok-admin | py 'assert d["title"]=="StealthFin" and d["message"]=="Push kommt an." and d["channelId"]=="new-content" and d["categoryId"]=="general" and json.loads(d["body"])=={}, d' || fail "test push content"
get /StealthFin/v1/notifications/mine/test "${U[@]}" -X POST | py 'assert d=={"reached":0}, d' || fail "gone token reached"
py 'assert d["devices"]==[], d' < "$DATA/${VIEWERID//-/}.json" || fail "gone token kept"
pass "push: needs an account, signs in, writes data-only messages, forgets gone tokens"

reg tok-viewer dev-viewer en "${U[@]}"
: > "$FCMLOG"
curl -sf -X POST $BASE/StealthFin/v1/notifications/mine/awaited -H "$H" "${U[@]}" -d '{"mediaType":"movie","tmdbId":603,"title":"Test Movie"}' >/dev/null
curl -sf -X PUT $BASE/StealthFin/v1/notifications/mine -H "$H" "${A[@]}" -d '{"follow":{"favorites":false,"started":false},"events":{"sessionStarted":false}}' >/dev/null
FF=/usr/lib/jellyfin-ffmpeg/ffmpeg
gen() { docker exec $NAME sh -c "mkdir -p \"$(dirname "$1")\" && $FF -loglevel error -f lavfi -i testsrc=duration=5:size=160x120:rate=5 -c:v libx264 -preset ultrafast \"$1\""; }
mkdir -p "$WORK/media/shows"
curl -sf -X POST "$BASE/Library/VirtualFolders?name=Shows&collectionType=tvshows&paths=/media/shows&refreshLibrary=false" "${A[@]}" >/dev/null
gen "/media/movies/Testfilm (2020)/Testfilm (2020).mkv"
printf '<?xml version="1.0" encoding="utf-8"?><movie><title>Testfilm</title><year>2020</year><tmdbid>603</tmdbid><uniqueid type="tmdb" default="true">603</uniqueid></movie>' > "$WORK/media/movies/Testfilm (2020)/Testfilm (2020).nfo"
for e in 1 2; do gen "/media/shows/Testserie/Season 01/Testserie S01E0$e.mkv"; done
curl -sf -X POST $BASE/Library/Refresh "${A[@]}" >/dev/null
for _ in $(seq 60); do
  [ -n "$(sent tok-admin | grep -c 'Neuer Film' | grep -v '^0$')" ] && [ -n "$(sent tok-viewer)" ] && [ -n "$(sent tok-admin | grep 'neue Folgen')" ] && break
  sleep 2
done
sent tok-admin | grep 'Neuer Film' | py 'b=json.loads(d["body"]); assert d["message"]=="Testfilm (2020)" and b["type"]=="movie" and len(b["id"])==32, d' || fail "new movie to admin"
sent tok-admin | grep 'neue Folgen' | py 'b=json.loads(d["body"]); assert d["title"]=="2 neue Folgen: Testserie" and d["categoryId"]=="episode" and b["type"]=="episode" and b["seasonIndex"]==1, d' || fail "new episodes to admin"
sent tok-viewer | py 'assert d["title"]=="Now here: Test Movie", d' || fail "awaited title to viewer"
[ -z "$(sent tok-viewer | grep 'New movie')" ] || fail "viewer told twice about the awaited film"
[ -z "$(sent tok-viewer | grep -i 'episode')" ] || fail "viewer told about a show it does not follow"
get /StealthFin/v1/notifications/mine/awaited "${U[@]}" | py 'assert [a["tmdbId"] for a in d]==[1399], d' || fail "awaited title kept"
pass "new items: film, season grouped, awaited title instead of new film, follow respected"

: > "$FCMLOG"
curl -s -o /dev/null -X POST $BASE/Users/AuthenticateByName -H "$H" -H "Authorization: $(auth dev-x)" -d '{"Username":"viewer","Pw":"wrong"}'
for _ in $(seq 10); do [ -n "$(sent tok-admin)" ] && break; sleep 1; done
sent tok-admin | py 'assert d["title"]=="Anmeldung fehlgeschlagen" and d["channelId"]=="account", d' || fail "sign-in failed alert"
[ -z "$(sent tok-viewer)" ] || fail "admin alert reached a viewer"
pass "admin alerts: failed sign-in to administrators only"

# --- Account deleted ----------------------------------------------------------
curl -sf -X DELETE $BASE/Users/$VIEWERID "${A[@]}" >/dev/null
sleep 1
[ ! -f "$DATA/${VIEWERID//-/}.json" ] || fail "data kept after account deleted"
pass "data deleted with the account"

echo "all passed"
