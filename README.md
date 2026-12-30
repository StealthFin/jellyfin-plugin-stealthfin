# StealthFin server plugin

Jellyfin server plugin for the StealthFin app. It replaces the Streamyfin plugin
the app used before; the routes keep the same shape under `/StealthFin`.

## What it does

- **App settings:** a form in the dashboard offers the app settings the app
  reads (0.13.0 took out the others),
  with three choices: *Nicht vorgeben* (the plugin says nothing; the user's choice
  or the app's own default holds), *Vorgabe* (counts until the user chooses in the
  app) and *Fest* (always applies, the user cannot change it). Settings the form does not offer stay
  in a JSON box. Stored as before: setting key → `{ "locked": bool, "value": … }`,
  plus further blocks. Without the plugin the app keeps its own
  settings. Keys that look like credentials (api key, password, secret, token)
  only reach administrators. Values stored earlier for keys the form no longer
  offers appear in the JSON box and stay harmless: the app ignores keys it does
  not know.
- **Wish list (0.18.0):** app setting block `seerr` for the Seerr wish list (Seerr 3.4.0 or later), set in the
  dashboard under Startseite, Wunschliste. Every field is `{ "locked": bool, "value": … }`: `enabled` (bool, default
  `false`), `serverUrl` (http or https address, default empty; the form trims blanks and a closing slash and
  checks the format) and `moderation` (bool, default `false`; the user also needs the right in Seerr itself),
  all written locked; `showTab` (bool, app default `true`) with *Nicht vorgeben*, *Vorgabe* or *Fest*. There is no
  API key field: every user signs in with their server account. Keys already stored in the block (such as
  `apiKey` or `autoLogin`) stay in the JSON box and are saved again unchanged; like all credential-like keys they
  only reach administrators, so `config/resolved` gives other users just the four fields. The three fixed fields
  are written when the wish list is on, an address or moderation is set, or the block already had them (so
  switching off is saved); otherwise the block is left out and the app keeps its own settings. The plugin has no
  per-group or per-account defaults: «Vorgabe» is the one default for all users.
- **Refresh rate of the TV (0.21.0):** app setting `matchFrameRate` (`true`: the TV switches its refresh rate to that
  of the film; app default `true`), offered in the form under Wiedergabe & Steuerung as *Vorgabe* only, never *Fest*:
  it depends on the screen at the device. The app takes it until the user chooses on a device, and that choice stays on
  this device. A stored `"locked": true` counts as a default too. Apps that do not know the key ignore it.
- **Start time (0.17.0):** app setting `startTimeout` (whole seconds from play to the first picture before the
  app gives up, `10` to `300`; app default `60`), offered in the form under Wiedergabe & Steuerung.
- **Theme music (0.17.0):** app settings `themeMusicHome` and `themeMusicDetail` (`true`/`false`, app default
  `true`) and `themeMusicVolume` (percent, `0` to `100`, app default `30`), TV only, offered in the form under Titelmusik.
- **One row or two for what was begun (0.24.0):** app setting `mergeNextUp` (`true`: Continue watching and Next up
  are one row of the home; `false`: two rows, Continue watching first and Next up right after it; app default `true`),
  offered in the form under Startseite, as *Nicht vorgeben*, *Vorgabe* or *Fest*, and named as in the app. Served like the
  other settings, left out while unset; apps and plugins that do not know the key go on as before. If the home rows
  are set by the plugin (`HomeRows`), two rows keep the order given there.
- **Version on the settings page (0.24.0):** the page shows «Version x.y.z» under its title, read from the plugin list of
  the dashboard (`/Plugins`, administrators only), so it is the version of the plugin that runs. If it cannot be read,
  the place stays empty.
- **Hide watched on the home (0.16.0):** app setting `homeHideWatched` (`true`: the discovery rows
  of the home leave out watched films and fully watched series; app default `true`), offered in the form
  under Startseite. Served like the other settings, left out while unset.
- **Detail poster (0.15.0):** app setting `detailPoster` (`true`: detail pages also show the
  poster, in the designs that have one; app default `false`), offered in the form under Aussehen.
  Served like the other settings, left out while unset.
- **Episode image (0.14.0):** app setting `episodeImage` (`"series"`: the series image, poster in
  portrait and landscape image in landscape; `"episode"`: the episode still; app default `"series"`),
  offered in the form under Aussehen. Served like the other settings, left out while unset.
- **Pause rewind (0.10.0):** app setting `pauseRewindTime` (seconds the player jumps
  back after a pause, as text: `"0"` off, `"3"`, `"5"`, `"10"`, `"15"`; app default `"0"`),
  offered in the form next to the skip lengths.
- **Libraries kept off the home:** pick libraries by name in the dashboard; their
  titles stay out of Continue watching, Next up and the recently added or
  released rows on every device. Served to the app as the setting
  `homeExcludedLibraries`, locked (default) or, since 0.17.0, as a default the user may change.
- **Libraries without «Abspielen» and «Zufällig» (0.11.0):** pick libraries by name
  in the dashboard («Bibliotheken ohne Abspielen»); their pages show no
  «Abspielen» and «Zufällig» buttons in the app. Served in `config/resolved` as the
  setting `libraryPlayHidden`: `{ "locked": true, "value": ["<name>", ...] }`
  (locked by default; since 0.17.0 it can be a default the user may change)
  (names trimmed, distinct ignoring case; left out when the list is empty).
- **Libraries hidden in the app (0.25.0):** pick libraries by name in the dashboard
  («Bibliotheken ausblenden», group «Aussehen»); the app leaves them out of its overview of the
  libraries, of the rows of the home page, of the genres and of the search. Titles that are opened
  directly stay reachable. Order only, no child protection: the server still lists them. Served in
  `config/resolved` as the setting `hiddenLibraries`: `{ "locked": true, "value": ["<name>", ...] }`
  (locked by default, or a default the user may change; names trimmed, distinct ignoring case; left
  out when the list is empty).
- **Films for the device check (0.31.0, a list since 0.30.0):** the app's check «Gerät testen» plays short pieces of films
  and asks what the person sees and hears. The plugin names a film for each format of the check, so that all devices use
  the same ones and do not have to look for them.
  - **Answer:** `GET /StealthFin/v1/check/films` (needs a token like the other v1 routes) gives
    `{ "films": ["<id>", …], "notFound": ["<format>", …] }`. `films` has at most 30 ids of films and episodes (32 hex
    digits as in the other routes); for each format the first one that has it is meant. There are 28 formats, so one film
    for each always fits; titles nobody needs for a format go first when there are too many. An empty list is a normal
    answer. No names and no paths. Apps from the time of 0.30.0 read `films` as before and ignore the rest.
  - **`notFound`** has the formats that no title the account may see covers. It is only there if the search is on, went
    through the whole library, and nothing changed there since (nor is the server scanning). Without the field nothing is
    known, and an app should look itself. `[]` only means that no format is surely missing, not that each one has a
    film: an app looks itself for a format that neither `films` covers nor `notFound` names. The names are fixed and never change;
    new ones may be added, and an app ignores those it does not know. In doubt a format is left out.
    That is so when a file the account may see has it but is of a kind the search does not pick (disc image, link, rare
    ending, 10-bit H.264, 4:2:2, a file that was cut off), and when the server does not fully know a visible file: one whose streams it has not
    read yet leaves out every format it might have. This starts no further searches; the next change of the library does. The names:
    `picture.H264.SDR`, `picture.HEVC.SDR`, `picture.HEVC.SDR.4K`, `picture.HEVC.HDR10`, `picture.HEVC.HDR10_PLUS`,
    `picture.HEVC.HLG`, `picture.HEVC.HDR10.DV8`, `picture.HEVC.HLG.DV8`, `picture.HEVC.HDR10.DV7`, `picture.HEVC.DV5`,
    `picture.AV1.SDR`, `picture.AV1.SDR.4K`, `picture.AV1.HDR10`, `picture.AV1.HLG`, `picture.AV1.HDR10.DV10`,
    `picture.VP9.SDR`, `sound.AC3`, `sound.EAC3`, `sound.EAC3.ATMOS`, `sound.TRUEHD`, `sound.TRUEHD.ATMOS`, `sound.DTS`,
    `sound.DTS_HD`, `sound.DTS_HD.DTS_X`, `sound.AAC`, `sound.FLAC`, `sound.OPUS`, `sound.PCM`.
  - **Who sees what:** an account only gets titles it may see itself (library access, age limit). If it may not see a
    chosen or found film, it gets the next best one. The answer is the same as if the hidden film did not exist. This
    holds for every single version of a film too: one in a library the account does not have counts for nothing, and a
    visible version of a hidden film is named by its own id.
  - **The search** uses only what the server stored about the picture and the sounds; no file is opened or looked for.
    HDR10+, Dolby Atmos, DTS-HD and DTS:X count only where the server names them. All versions of a title count. A film is
    at least 5 minutes long and a file a device can read directly (no disc, disc image or link; no H.264 with 10 bits, no
    4:2:2). A file far too small for its length is not picked either (since 0.31.1): below 80 bit/s for each column of
    the picture, so 150 kbit/s at 1920, it was cut off by a broken copy or download. Without a size, a length or a width
    in the database it counts as whole. Preferred are films over episodes and shorts, usual containers, at most 40 Mbit/s, and beside the format under
    test a sound or picture that nearly every device plays; among equals the lower bit rate. It reads 500 titles at a time
    with a pause between, in the background, and keeps the result in memory. It starts a minute after the server, and
    again after a change of the library once that has been quiet for a minute, at most every 10 minutes and never during a
    scan. The route only reads the last result and never waits.
  - **Settings:** `DeviceCheckSearch` (default `true`): off, only chosen titles are named and there is no `notFound`.
    `DeviceCheckChoices`: a list of `{ Format, Film }` with the titles chosen for single formats; they go first.
    `DeviceCheckFilms`: the ordered list of 0.30.0, which counts after the choices for every format it covers; the page
    turns it into choices when somebody changes one. All are cleaned when they are read. None is an app setting.
  - **Page:** the group «Gerät testen» (before the technical part) has the switch «Fehlende Filme selbst suchen», the
    button «Filme suchen» with the state of the search, and one line per format with its film. «Ändern» proposes films
    with this format and searches by name (through the server's normal API, as the signed-in administrator). A chosen
    film that no longer has its format says so. Titles of the list of 0.30.0 that no format needs are
    named above the formats, with the note that they are dropped when a changed choice is saved.
    «Automatisch» gives the format back to the search. Titles from the library are only ever put into the page as text.
    The page uses three routes for administrators (403 for others): `GET/POST/DELETE v1/check/search` (state, start,
    stop), `GET v1/check/suggestions?format=<format>` and `GET v1/check/formats?ids=<id>,…` (1 to 50).
- **Bar of the app (0.29.0):** app setting `navigationBar` for the bar of the app on phone and tablet (upright at
  most five buttons: Home always first and not in the list, «Mehr» last, up to three chosen ones between them), offered
  in the form under Startseite as «Leiste», after the rows of the home page, as *Nicht vorgeben*, *Vorgabe* or *Fest*:
  `{ "locked": bool, "value":
  ["search", "favorites", "library", "more", "wishlist", "genres", "downloads", "settings"] }`. The IDs are `search`,
  `favorites`, `library`, `wishlist`, `genres`, `downloads`, `settings` and exactly once `more`, the boundary: before
  it 0 to 3 buttons for the bar, behind it the rest, shown under «Mehr». The list above is the default; *Nicht
  vorgeben* leaves the key out. The server cleans every list it serves (the account's own settings, `v1/settings/mine`,
  stay as the app sent them): unknown and double IDs go (case and blanks ignored),
  missing ones come last, without `more` the boundary stands after the first three, more than three before it move
  behind it; a broken value never raises an error (not a list: the default; an entry without a value or one that
  cannot be read at all: left out). The
  page has two lists, «In der Leiste» and «In Mehr», with *Hoch* and *Runter* buttons (keyboard works); a full bar
  sends its last button to «Mehr» when another comes in. Needs an app from the version with the settable bar
  (0.272.0); older apps ignore the key. Served like the other settings; no stored key or
  route changed.
- **Group libraries of the same kind (0.27.0):** app setting `libraryGroup` (`true`: all movie libraries
  are one tile in the app and all series libraries another; libraries of both kinds, a kind with only
  one library and hidden libraries do not count; the rows of the home page stay one per library; app
  default `false`), offered in the form under Aussehen («Gleiche Arten zusammenfassen») after «Bibliotheken
  ausblenden», as *Nicht vorgeben*, *Vorgabe* or *Fest*. Served like the other settings, left out while
  unset; apps and plugins that do not know the key go on as before.
- **Row «Kommende Folgen» (0.26.0):** a kind of home row, `upcoming`, for the dashboard
  page: the next episode of each series that has not come out yet, with the date (the app asks the
  server's list of coming episodes). Served in the rows of the home as `{ "upcoming": {} }`.
  It is only there if it is added to the list of rows: the default rows, a stored list and
  the built-in home do not change. An app that does not know the kind leaves the section out.
  No new setting.
- **Home rows:** group «Startseite» on the dashboard page: rows (title, kind
  library query / next up / upcoming episodes / latest, library, item types, sort, filter, limit,
  orientation) can be added, edited, deleted and moved; a button fills the list
  with the default rows. A fresh install sends these defaults (Continue
  watching, Next up, Latest and Recently released per movie and per series
  library, found by library type when the app asks, and the Libraries tiles).
  A row without a title is named by the app, in its own language: the default rows are stored without
  titles, and the page shows the name the app gives them. They still go out with the words earlier versions
  stored («Weiterschauen», «Neueste in …»): the app knows them and shows its own name, older apps show them
  as before. A title already stored stays as it is.
  With «Nicht vorgeben», nothing is sent and the app builds
  its own home; with «Fest» (default), the rows go out as the locked setting `home` (`{ sections: [...] }`). The old Streamyfin
  settings are not imported.
- **Dashboard page:** built like the app's settings: the same groups in the same order (those without a plugin
  setting are left out), one line per setting with text, «Nicht vorgeben / Vorgabe / Fest» and value in the same
  columns, the technical part (image pre-rendering, JSON) last. It takes its colors from the dashboard theme, light
  or dark; entry in the dashboard sidebar.
  The plugin carries the StealthFin logo as its plugin image.
- **Own settings per account:** `GET/PUT /StealthFin/v1/settings/mine` keep the
  settings a user changed in the app (key to value), so every device of the
  account shows them. PUT merges `values` and drops the keys in `remove`;
  credential-like keys are refused.
- **Data of the app per account:** `GET/PUT /StealthFin/v1/data/mine/{name}` keep a text of the app for the account, so
  that all its devices share it. The plugin stores it as it is and never looks into it. GET answers `{ revision, data }`,
  0 and null if there is none. PUT sends `data` with the `revision` it has read; if another device has written since, the
  answer is 409 with what is stored. At most 10 names per account and 256 KB each.
- **Conversion info:** `GET /StealthFin/v1/playback/conversion?playSessionId=…` tells the device that plays what the
  server started its running conversion with: `{ version, video: { copied, encoder, hardware, decoder }, audio:
  { copied, encoder, hardware } }`. `hardware` is about the encoder, `none` for software; `decoder` is `software` or the
  method of the chip, as asked for (ffmpeg may still fall back to software by itself). `video` or `audio` is missing if
  the film has none, `decoder` if the picture is copied. 404 without a running conversion of this device, also once the
  server has converted the film to its end. Only names of codecs, never the arguments or paths.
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
- **Dynamic range of a library (0.23.0):** `GET /StealthFin/v1/library/video-ranges?parentId=<library>[&parentId=…]`
  (also comma separated; 1 to 50 libraries, else 400) tells the app which films and episodes are SDR, HDR10, HDR10+, HLG or
  Dolby Vision, for its filter. Answer: `{ "version": 1, "kinds": ["SDR","HDR10","HDR10Plus","HLG","DV"], "libraries":
  [<ids served>], "items": [[<item id>, <kind>], …] }`, ids as 32 hex digits. Items are films and episodes, each with the
  range of its first video stream, followed by series pairs. Decision: for every series with episodes the account may see, `items`
  also holds one pair `[<series id>, <kind>]` per kind among those episodes (a series with SDR and DV episodes appears
  twice), each pair once; the episodes stay in the list. The pairs are built from the episodes this account may see
  on this request (the memory holds only each episode's series, not who may see it), so nothing about a blocked episode shows; a series the account may
  not see gets no pair. Items without a video stream or without a known range are
  left out. Only ids of libraries the account may see count as `parentId`; any other id (a folder inside a library, the
  root, a library the account may not see, an unknown id) is missing from `libraries` and gives no items, without an
  error, like an invisible library. An empty `parentId` value is a 400. Every account gets only what it may see itself
  (library access, age limit). The range is the server's own
  (`VideoRangeType` of the stored stream data); Dolby Vision the server marks out of spec counts as its base layer. When an
  item has several versions or video tracks, only the first video stream (lowest index) of the item itself, its main
  version, counts. The plugin reads only what the server already stored (no file is opened) and no path or file name is in
  the answer or the log. What was read per item (range kind, or none for an item without a video stream, and the series of an
  episode) is kept in memory, one reader at a time, and dropped for every item the library reports as added, changed or
  removed (a removed series takes its episodes along, any other removed folder clears all); a change during a read only keeps
  the affected items out of memory. The lists of items per account are not kept. The answer carries `Server-Timing` (`ranges`, in ms). Needs no
  setting.
Pushes, the notification choices, awaited titles and the language lists were taken out in 0.13.0: the app does not use them.

Data lives in `<config>/plugins/configurations/StealthFin/`: `<userId>.json` has
the settings, `<userId>.packages.json` the data of the app. Both are deleted
together with the account.

## API

All routes except the badge need a normal Jellyfin token and act on that
token's account. Answers are camelCase JSON.

| Method | Path | Purpose |
|---|---|---|
| GET | `/StealthFin/ClientIcon` | App badge (PNG), no sign-in |
| GET | `/StealthFin/v1/config/resolved` | Settings for the caller |
| GET | `/StealthFin/v1/library/video-ranges?parentId=…` | Dynamic range (SDR, HDR10, HDR10Plus, HLG, DV) of films and episodes of 1 to 50 libraries |
| GET | `/StealthFin/v1/check/films` | Ids of the films for the app's device check and the formats without one (only what the caller may see) |
| GET/POST/DELETE | `/StealthFin/v1/check/search` | Administrators: state of the search for these films, start it, stop it |
| GET | `/StealthFin/v1/check/suggestions?format=…` | Administrators: films that have a format |
| GET | `/StealthFin/v1/check/formats?ids=…` | Administrators: the formats of 1 to 50 titles |
| GET/PUT | `/StealthFin/v1/settings/mine` | The account's own settings, for all its devices |
| GET/PUT | `/StealthFin/v1/data/mine/{name}` | A text of the app for the account, for all its devices |
| GET | `/StealthFin/config` | `{ "settings": … }`, for older apps |

## Texts and languages

Every text of the dashboard page and of the scheduled task has an ID and stands in `strings/`, by the same rules as in
the app:

- `strings/<language>.csv` holds the texts of one language, with the columns `id,text`. German (`de.csv`) is the base.
- `strings/context.csv` explains every text for those who translate: `id,context,location,max_length,placeholders`,
  in English. It does not go into the plugin.

**Change a text:** edit its line in `strings/de.csv`. If its meaning changes, adjust `context.csv` too. A setting has the
same name as in the app: change it in both.

**Add a text:** add a line to both files and use the ID: `data-t="…"` in the markup of the page, `t('…', { name: value })`
in its script (`h(…)` where it puts HTML together), `Texts.Get("…", language)` on the server. Whole sentences only, with
named placeholders (`{name}`), each explained in the context. A text that counts has the forms `#one` and `#other` and the
placeholder `count`. Texts hold no HTML: where a part is bold or code, an element with `data-p="name"` inside the element
with `data-t` takes the place of the placeholder.

**Add a language:** copy `strings/de.csv` to `strings/<tag>.csv` (`fr`, `pt-BR`), translate the texts and give plural texts
the forms of the language (`#zero`, `#one`, `#two`, `#few`, `#many`, `#other`). Nothing else changes. Lines may be missing.

The build puts all languages into the page, so it loads nothing more. The page takes the language the dashboard shows, the
scheduled task the display language of the server. If the language or one text is missing, the German text is used; if
that is missing too, the ID shows. Numbers, times and lists are written as usual in the language.

`TextsTests` checks all of this: IDs, contexts, placeholders, plural forms, length, no sharp s in German, and no visible
text in the page itself.

## Build and test

```bash
dotnet build Jellyfin.Plugin.StealthFin -c Release
dotnet test test/Jellyfin.Plugin.StealthFin.Tests   # unit tests
test/e2e.sh /tmp/sf-e2e        # throwaway Jellyfin 12.4 in Docker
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
