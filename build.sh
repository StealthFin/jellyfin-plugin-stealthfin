#!/usr/bin/env bash
# Builds the plugin and packs it for Jellyfin: artifacts/StealthFin_<version>.zip
# holds the dll, meta.json and logo.png (the plugin image the dashboard lists).
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
PROJ=$HERE/Jellyfin.Plugin.StealthFin
VERSION=$(sed -n 's:.*<AssemblyVersion>\(.*\)</AssemblyVersion>.*:\1:p' "$PROJ/Jellyfin.Plugin.StealthFin.csproj")
dotnet build "$PROJ" -c Release --nologo -v q
OUT=$HERE/artifacts/StealthFin_$VERSION
rm -rf "$OUT" && mkdir -p "$OUT"
cp "$PROJ/bin/Release/net10.0/Jellyfin.Plugin.StealthFin.dll" "$OUT/"
cp "$PROJ/Resources/logo.png" "$OUT/logo.png"
cat > "$OUT/meta.json" <<JSON
{"category":"General","changelog":"0.13.0: removed everything the new app does not read. Routes: v1/notifications/mine (all of them, incl. test, awaited, pause, mute), device (POST, DELETE), v1/library/video-ranges. Push: Firebase account, FCM sending, new-item notifications, admin alerts. Settings: languageFavorites, languageHidden, the seerr block fields, every dashboard field except inactivityTimeout, subtitleMode, rewindSkipTime, forwardSkipTime, pauseRewindTime, the home rows and the two library lists; the detail-image default for new installs. Kept: config/resolved, config, v1/settings/mine, ClientIcon, image pre-rendering. Old stored values and configurations still load and stay harmless. 0.12.0: Recently released rows in the app show the newest N titles (N = the row field Limit) instead of the titles of the last n days; the setting recentlyReleasedMaxDays is gone from the page and no longer read by the app. 0.11.0: new setting libraryPlayHidden (libraries whose pages show no Abspielen and Zufällig buttons in the app), picked on the dashboard page, always locked. 0.10.0: pre-render parallelism may go up to half the logical cores (default stays 1); new app setting pauseRewindTime (seconds to jump back after a pause: 0, 3, 5, 10, 15; lockable). 0.9.0: image pre-rendering uses the width ladders of the new app (Primary 128-640, Thumb 192-704, Backdrop 256-1920; maxWidth only, quality 90), no logos, steps at or above the original width are skipped. 0.8.2: new app settings tvPosterStoreMaxMB (image store limit of the TV rows) and recentlyReleasedMaxDays (day limit for the Recently released rows, default 90), both lockable. 0.8.0: route v1/library/video-ranges gives the dynamic range (SDR, HDR10, HDR10+, HLG, Dolby Vision; out-of-spec Dolby Vision as its base layer) of the films and episodes of a library, for the app's library filter. 0.7.0.1: licensed under AGPL-3.0-or-later, source at github.com/StealthFin/jellyfin-plugin-stealthfin. 0.7.0: pre-renders the image sizes the app asks for (new items at once, all items nightly, task StealthFin: Bilder vorberechnen).","description":"Server side of the StealthFin app: app settings and image pre-rendering.","guid":"46863e4a-e2cb-4063-84ab-dc7afed43029","imagePath":"logo.png","name":"StealthFin","overview":"Server side of the StealthFin app","owner":"StealthFin","targetAbi":"12.0.0.0","timestamp":"$(date -u +%Y-%m-%dT%H:%M:%SZ)","version":"$VERSION","status":"Active","autoUpdate":false,"assemblies":[]}
JSON
(cd "$OUT" && rm -f "../StealthFin_$VERSION.zip" && zip -q "../StealthFin_$VERSION.zip" Jellyfin.Plugin.StealthFin.dll meta.json logo.png)
echo "$HERE/artifacts/StealthFin_$VERSION.zip"
