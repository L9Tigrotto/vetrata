# Clean Home Native (`tvunlock02.CleanHomeNui`)

Native Tizen .NET NUI launcher, built and used daily on a Samsung Q60A (Tizen 6.0, 1.4 GB RAM, 1920x1080 UI plane). It works with the hidden web tuner (`chtuner001.Tuner`) and the `cleanhome-bridge` Vetro Shard (1.3.0).

## Stack and layout

- Target: `Tizen.NET.Sdk/1.2.1`, `TargetFramework` `tizen80` (Tizen 6.0, .NET Core 3.1, TizenFX API 8). No Tizen .NET workload (that targets API 11+).
- `apps/CleanHomeNative/src/CleanHome.Core/`: `netstandard2.0` pure logic and models (no Tizen/NUI dependency).
- `apps/CleanHomeNative/src/CleanHome.Tizen/`: NUI app (`tvunlock02.CleanHomeNui`).
- `apps/CleanHomeNative/tests/CleanHome.Core.Tests/`: `net10.0` xUnit tests.
- `apps/CleanHomeNative/tuner/`: hidden web tuner (`chtuner001.Tuner`).
- Secrets and optional assets: create the git-ignored Unsplash key file from `src/CleanHome.Tizen/res/config.example.json` (see [ASSETS.md](../apps/CleanHomeNative/ASSETS.md)); optional 1920x1080 family photos go in git-ignored `res/family/`. Pre-rasterised icons, fonts and 9-patch borders are listed in [ASSETS.md](../apps/CleanHomeNative/ASSETS.md).

### API 8 quirks discovered on the TV

- No ThorVG SVG support: all icons are pre-rasterised PNGs ([ASSETS.md](../apps/CleanHomeNative/ASSETS.md)).
- `BorderVisual` ignores `View.CornerRadius`: rounded borders use white `.9.png` overlays ([`tools/make-border-9patch.py`](../tools/make-border-9patch.py)).
- Setting `ImageView.DesiredWidth/Height` triggers a `DivideByZeroException` on icons in API 8 `UpdateImage`: icons load at native size, and full-size picker thumbnails use `UiKit.SetScaledImageUrl`.
- Tizen calls `OnResume` once at launch after the first frame: `Program` ignores `OnResume` unless `OnPause` ran first.
- `dlog` is off on retail TVs: `Program` writes the last unhandled exception to `data/crash.log` (read with `sdb pull`).

## Build, sign, install and launch

Connect `sdb` to the TV first, either through Vetro's tunnel (`<TV-IP>:26201`) or directly (`<TV-IP>:26101`, after setting the TV's Host PC IP to `<PC-IP>`, then back to `127.0.0.1` afterwards). Signing uses your Samsung certificate profile (`<cert-profile>`, from Tizen Studio's Certificate Manager). Always pass an absolute path to `tizen package -o` because the CLI resolves relative paths against its own folder.

### Native app (`.tpk`)

Normal Release builds omit all `PERF_BENCH` code and HTTP POSTs. A screenshot build (`-p:Screenshot=true`) saves the window to `data/shot-NN.png` every 6 s (100 at most); pull them with `sdb pull`, then reinstall the normal build.

```powershell
$TV = "<TV-IP>:26201"

dotnet build apps\CleanHomeNative\src\CleanHome.Tizen\CleanHome.Tizen.csproj -c Release

New-Item -ItemType Directory -Force apps\CleanHomeNative\out | Out-Null
tizen package -t tpk -s <cert-profile> -o "$PWD\apps\CleanHomeNative\out" -- `
  apps\CleanHomeNative\src\CleanHome.Tizen\bin\Release\tizen80\tvunlock02.CleanHomeNui-1.0.0.tpk

tizen install -n "$PWD\apps\CleanHomeNative\out\tvunlock02.CleanHomeNui-1.0.0.tpk" -s $TV
sdb -s $TV shell 0 execute tvunlock02.CleanHomeNui
```

`tizen run -p` fails with "null application" for this `.tpk`, so launch with `sdb shell 0 execute`. Installs and the Vetro `sdb` tunnel fail occasionally; retrying succeeds.

### Hidden web tuner (`.wgt`)

Pack a copy without `test.js`, and rename the output: the CLI names it
`Clean Home Tuner.wgt`, and `tizen install` fails on a path with spaces.

```powershell
$TV = "<TV-IP>:26201"
$Stage = "$PWD\build\tuner-src"
New-Item -ItemType Directory -Force $Stage, "$PWD\build\tuner" | Out-Null
Copy-Item apps\CleanHomeNative\tuner\* $Stage -Exclude test.js
tizen package -t wgt -s <cert-profile> -o "$PWD\build\tuner" -- $Stage
Move-Item -Force "$PWD\build\tuner\Clean Home Tuner.wgt" "$PWD\build\tuner\chtuner001.wgt"
tizen install -n "$PWD\build\tuner\chtuner001.wgt" -s $TV
```

### PC tests (no TV)

```powershell
dotnet test apps\CleanHomeNative\CleanHome.sln
node apps\cleanhome-bridge\test.js
node apps\CleanHomeNative\tuner\test.js
```

## Final TV benchmark and startup numbers (Q60A)

Measured on a QE43Q60A with `PERF_BENCH` Release builds, bridge Shard installed, Unsplash key set, one run per mode (2026-11-22).

| Metric | Bench 1 | Final Native | Web (Q60A) |
| --- | --- | --- | --- |
| First frame on screen (`framePresented`) | ~1.30-1.50 s | 1.14-1.35 s | 642 ms (own zero) |
| First Unsplash photo (`photoLoaded`) | 2.0-2.9 s | 1.08-2.0 s (mid ~1.3 s) | 1.4 s |
| `startup` long frames (> 30 ms) / worst | 2 / 43 ms | 2 / 48 ms | 4 / 380 ms |
| `paint` / `grid` / `ctrl` drops | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0-2 / 0 |
| `controls` first frame / settled | 46 / ~80 ms | 48 / ~110 ms | 34 / 320 ms |
| `resume` long frames (> 30 ms) | 1 (69 ms) | 1 (37 ms) | 0 |
| RSS at first photo / 10 s after hide | 67 / 46 MB | 68-72 / 45 MB | 120-200+ MB |

Startup breakdown (cold start):

| Phase | Time | Ours? |
| --- | --- | --- |
| Process start to `OnCreate` (.NET runtime start) | ~975 ms | No (platform) |
| `OnCreate` | ~270 ms (down from ~430 ms) | Yes |
| `OnCreate` end to first layout | ~480 ms | No (same with stage hidden) |
| First layout to frame on screen | ~400-500 ms | No (same with stage hidden) |

Conclusions:

- All native marks start at `OnCreate`; roughly 1 s of .NET start-up runs before that, while web times start inside an already running browser. Only a camera from key press to picture compares cold starts fairly.
- Custom Outfit fonts, JIT (the TV keeps AOT images in `bin/.native_image/`) and the Home scene itself were ruled out as startup bottlenecks. What remains on our side is ~270 ms of `OnCreate`; the rest is platform cost.
- Native beats the web app on memory (68-72 MB vs 120-200+ MB, dropping to 45 MB 10 s after hide) and focus/scroll stability (0 drops across dock, grid and Controls).

## Channel path and boot preload

1. **Channel list export:** Vetro has no channel reader, so a web app with the `tv.channel` privilege reads `tizen.tvchannel.getChannelList` and POSTs `{"channels":[{"major":6,"minor":0,"name":"Italia 1"}, ...]}` to `cleanhome-bridge` (`POST http://127.0.0.1:8099/plugins/cleanhome-bridge/api/channels`, `Content-Type: text/plain` from a `file://` origin). The original setup used the upstream Clean Home web launcher for this, which is not part of this repo. The native app fetches the stored list via `GET channels`.
2. **Primary tune (hidden web tuner):** `StageController.TuneChannel` launches `chtuner001.Tuner` via `AppControl` with `major` and `minor` extra data. The tuner calls documented `tizen.tvchannel.tune()`, opens `org.tizen.tv-viewer` on success, no-signal, error or after a 2.5 s timeout, then calls `hide()` (never `exit()`, with `background-support="enable"` so it stays warm).
3. **Fallback tune (bridge Shard):** if `LaunchTuner` fails (tuner not installed or refused), the native app calls `cleanhome-bridge` (`POST tune`), which launches `org.tizen.tv-viewer`, waits for foreground (max 5 s) and injects digits + `Return` via `input_keyevent`.
4. **Why no private Samsung API:** no documented native/.NET channel tune API exists, and Samsung's internal tuner bus refuses callers outside Samsung's own apps (tested 2026-11-25). Headless Tizen TV web services require a partner certificate, and prelaunch ended after 2019 models.
5. **Warm relaunch quirk:** on this Q60A, neither `window` nor `document` receives `appcontrol` on a warm relaunch of the tuner; only `document`'s `visibilitychange` (`visibilityState === "visible"`) fires. `tuner.js` listens to `load`, `appcontrol` and `visibilitychange`, ignoring a duplicate boot while a run for the same `(major, minor)` is still pending. On a no-channel launch (boot preload), it calls `hide()` and repeats it at 1 s and 3 s because an early `hide()` at boot can be lost before the window is shown.
6. **Boot preload (`cleanhome-bridge` 1.3.0):** once after boot (while `/proc/uptime` < 600 s and only Live TV, Clean Home or nothing is in the foreground), the Shard launches `tvunlock02.CleanHomeNui`, waits for foreground, launches `chtuner001.Tuner`, waits for the tuner to hide (AUL status `4`, max 10 s), and launches `org.tizen.tv-viewer` again if Live TV was on screen before preload.

## Vetro facts we depend on

Read from Vetro 0.5.0 (`vetrotvapp.app`) installed on this TV:

- Vetro runs a Node 4.4 service as root with an HTTP dashboard on port 8099 (`http://<TV-IP>:8099/`). Require pairing is enabled (unpaired LAN requests get `401`).
- **Loopback rule:** requests from `127.x` or the TV's own IP with a missing or opaque `Origin` and an IP or `localhost` `Host` header bypass pairing. `.NET`'s `HttpClient` sends no `Origin`.
- **Shards (API 1):** a folder with `manifest.json` (`id` 2-32 chars matching folder name, `apiVersion: 1`, `permissions: []` or `["exec"]`) and plain ES5 `index.js` (no `let`/`const`, arrow functions, `async`, or classes), packed into `.vplugin` (max 20 files, 512 KB) and uploaded in Vetro Developer mode. `ctx` provides `config.get()`/`config.set()` (persisted in `config.json`) and `execute(cmd, timeoutMs)`. Three consecutive uncaught errors disable the Shard; promise rejections inside the Shard must be handled.
- **Root commands:** `/usr/bin/app_launcher -s <appId>`; `/usr/bin/input_keyevent <X-keysym>` (`0`-`9`, `Return`, `Up`/`Down`/`Left`/`Right`, `XF86*`; `KEY_*` names are silently ignored); `aul_test getallappstatus 2>&1` (AUL status `2` = focus, `3` = visible, `4` = background, `8` = service; foreground = `2` or `3`).

