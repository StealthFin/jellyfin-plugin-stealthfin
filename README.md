# StealthFin server plugin

Jellyfin server plugin for the StealthFin app. It replaces the Streamyfin plugin
the app used before; the routes keep the same shape under `/StealthFin`.

## What it does (0.12.0)

- **App settings:** a form in the dashboard offers every simple app setting
  with three choices: *App-Standard* (the plugin says nothing; the app's own
  default or the user's choice holds), *Vorgabe* (applied once, the user may
  change it; applied again when the default here changes) and *Fest* (always
  applies, the user cannot change it). Settings the form does not offer stay
  in a JSON box. Stored as before: setting key → `{ "locked": bool, "value": … }`,
  plus blocks such as `seerr`. Without the plugin the app keeps its own
  settings. Keys that look like credentials (api key, password, secret, token)
  only reach administrators.
- **Pause rewind (0.10.0):** app setting `pauseRewindTime` (seconds the player jumps
  back after a pause, as text: `"0"` off, `"3"`, `"5"`, `"10"`, `"15"`; app default `"0"`),
  offered in the form next to the skip lengths.
- **Libraries kept off the home:** pick libraries by name in the dashboard; their
  titles stay out of Continue watching, Next up and the recently added or
  released rows on every device. Served to the app as the locked setting
  `homeExcludedLibraries`.
- **Libraries without «Abspielen» and «Zufällig» (0.11.0):** pick libraries by name
  in the dashboard («Abspielen und Zufällig ausblenden in»); their pages show no
  «Abspielen» and «Zufällig» buttons in the app. Served in `config/resolved` as the
  locked setting `libraryPlayHidden`: `{ "locked": true, "value": ["<name>", ...] }`
  (names trimmed, distinct ignoring case; left out when the list is empty).
- **Home rows:** group «Startseite» on the dashboard page: rows (title, kind
  library query / next up / latest, library, item types, sort, filter, limit,
  orientation) can be added, edited, deleted and moved; a button fills the list
  with the default rows. A fresh install sends these defaults (Continue
  watching, Next up, Latest and Recently released per movie and per series
  library, found by library type when the app asks, and the Libraries tiles).
  With «Eingebaute Startseite verwenden» on, nothing is sent and the app builds
  its own home; off (default), the rows go out as the locked setting `home` (`{ sections: [...] }`). The old Streamyfin
  settings are not imported.
- **Language lists of the library filters:** favorites (listed first, in this
  order) and hidden languages (left out), as language codes; one list for the
  audio and the subtitle filter. Served as the locked settings
  `languageFavorites` and `languageHidden`. The app lists only languages that
  occur in the library, once per language, named in the app's language.
- **Dashboard page:** built like the app's settings (same categories, groups,
  order and wording), in the app's colors; entry in the dashboard sidebar.
  The plugin carries the StealthFin logo as its plugin image.
- **Own settings per account:** `GET/PUT /StealthFin/v1/settings/mine` keep the
  settings a user changed in the app (key to value), so every device of the
  account shows them. PUT merges `values` and drops the keys in `remove`;
  credential-like keys are refused.
- **Push devices:** the app registers its push token per device. One install
  belongs to one account at a time.
- **Notification choices and awaited titles:** stored per account.
- **Badge:** `GET /StealthFin/ClientIcon` serves the app's badge, which the app
  names as its `IconUrl`, so the dashboard shows the StealthFin logo.

- **Image pre-rendering (0.9.0):** fills the server's resized-image cache with
  the widths the app asks for, as `maxWidth` ladders (list in
  `Images/ImageVariants.cs`): Primary 128, 192, 256, 320, 384, 448, 512, 640;
  Thumb 192, 256, 320, 384, 448, 576, 704; Backdrop 256, 384, 576, 704, 960,
  1280, 1920 px. Every variant sets only `maxWidth` (no width, height or fill),
  quality 90, output as the image endpoint chooses for a request without an
  Accept header (JPEG), so the app's request
  `/Items/{id}/Images/{type}?tag=...&maxWidth=<step>&quality=90` finds the
  same cache file. Logos are not rendered. Episodes get Primary and Thumb (their
  backdrop belongs to the series). Steps at or above the original image's width
  are skipped (the server serves the original there); an image whose width the
  server does not know gets all steps. Work goes through the server's own image
  processor. New and changed items are rendered once the library has been quiet
  for 60 s; the scheduled task «StealthFin: Bilder vorberechnen» (default
  daily 03:30) checks everything and renders only what is missing or whose
  image changed; it can be cancelled and continues where it stopped. On/off,
  parallelism (1 up to half the logical cores of the server) and the pause per item are set in the dashboard.
  Progress is kept in `<data>/StealthFin/prerender-state.json`. Cache files of
  the older size list (0.7 and 0.8) stay in the server's cache until it cleans it.
- **Dynamic range for the library filter (0.8.0):**
  `GET /StealthFin/v1/library/video-ranges?parentId=<library id>` (repeat
  `parentId` or separate ids with commas, at most 50) lists the films and
  episodes below those libraries that the caller may see, each with the range
  of its first video stream: `SDR`, `HDR10`, `HDR10Plus`, `HLG` or `DV` (every
  valid Dolby Vision variant; Dolby Vision the server marks out of spec,
  `DOVIInvalid`, counts as its base layer, the way the server plays it). The range is the server's own `VideoRangeType`; the
  streams come from one database query (per-item stream queries if the server
  does not offer its database context). Items the server has not probed yet
  are left out, so are libraries the caller cannot see. Answer:
  `{ "version": 1, "kinds": [...], "libraries": [ids], "items": [[id, kind], ...] }`,
  ids as 32 hex digits; header `Server-Timing` gives the time it took.
- **Push (Firebase Cloud Messaging, Android):** with the service account of the
  app's Firebase project set in the dashboard, the plugin sends
  - new films and episodes, once the library is quiet for a while
    (default 120 s); a season comes as one notification; episodes only of
    followed shows (favourite or started, as the person chose; both off: all);
    muted libraries and shows are left out;
  - titles a person waited for, as their own notification (told after a pause);
  - to administrators: account locked, failed sign-in, someone came online,
    someone started playing, failed task, plugin installed/updated/removed
    (never about their own sessions).
  Messages are data-only (title, message, body, channelId, categoryId), in
  German or English by the device's language. Tokens Firebase no longer knows
  are forgotten.

Not in this version: the Seerr events (`seerrRequests`, `seerrPending`) and
pushes to iOS (StealthFin has no Firebase on iOS).

Data lives in `<config>/plugins/configurations/StealthFin/<userId>.json` and is
deleted together with the account.

## API

All routes except the badge need a normal Jellyfin token and act on that
token's account. Answers are camelCase JSON.

| Method | Path | Purpose |
|---|---|---|
| GET | `/StealthFin/ClientIcon` | App badge (PNG), no sign-in |
| GET | `/StealthFin/v1/config/resolved` | Settings for the caller |
| GET | `/StealthFin/config` | `{ "settings": … }`, for older apps |
| POST | `/StealthFin/device` | `{ token, deviceId, language, serverUrl, capabilities }` |
| DELETE | `/StealthFin/device/{deviceId}` | Forget a device (sign out) |
| GET/PUT | `/StealthFin/v1/notifications/mine` | Read / replace events, muted libraries, follow |
| POST/DELETE | `/StealthFin/v1/notifications/mine/pause` | `{ "hours": 8 }` or `null`; lift |
| POST/DELETE | `/StealthFin/v1/notifications/mine/shows/{seriesId}/mute` | Mute / unmute a show |
| GET/POST | `/StealthFin/v1/notifications/mine/awaited` | List / add `{ mediaType, tmdbId, title, … }` |
| DELETE | `/StealthFin/v1/notifications/mine/awaited/{movie\|tv}/{tmdbId}` | Stop waiting |
| GET | `/StealthFin/v1/library/video-ranges?parentId=…` | `{ version, kinds, libraries, items: [[id, kind]] }` for the library filter |
| POST | `/StealthFin/v1/notifications/mine/test` | Test push to the caller's devices (`{ "reached": n }`, 409 without service account) |

## Build and test

```bash
dotnet build Jellyfin.Plugin.StealthFin -c Release
dotnet test test/Jellyfin.Plugin.StealthFin.Tests   # unit tests
test/e2e.sh /tmp/sf-e2e        # throwaway Jellyfin 12.4 in Docker, fake FCM on the host
test/e2e-prerender.sh <url> <cache-dir> <media-dir>   # image cache hits, on a throwaway server (see the script header)
```

Install: copy `Jellyfin.Plugin.StealthFin.dll` into
`<config>/plugins/StealthFin_<version>/` and restart the server.

The released 0.7.0.0 DLL was built with .NET SDK 11.0.100; that SDK
reproduces its code exactly.

Targets Jellyfin 12.0 and later (built against `Jellyfin.Controller` 12.0.0).

## License

The StealthFin plugin is free software, licensed under the GNU Affero
General Public License v3.0 or later. See the LICENSE file.

Source code: https://github.com/StealthFin/jellyfin-plugin-stealthfin
Each released version is tagged there with the same version number.

The name "StealthFin" and the StealthFin logo are not covered by this
license. All rights in the name and logo are reserved. Modified versions
must use a different name and logo.

## Build and package

`./build.sh` builds (Release) and writes `artifacts/StealthFin_<version>.zip`
with the dll, `meta.json` (including `imagePath` for the plugin image) and
`logo.png`. Unpack it into the server's `plugins/StealthFin_<version>/`.
A plugin catalog manifest needs `imageUrl` for the logo in the catalog.
