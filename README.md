# Vetrata

A native home screen for Samsung Tizen TVs, with instant antenna channel
switching, built and used daily on a Samsung Q60A (2021, Tizen 6.0).

*Vetrata* is Italian for a stained-glass window: pieces of glass held together.
It is built on [Vetro](https://github.com/andrearicci93/vetro) ("glass"), whose plugins are
called Shards.

![Home with the saved channels strip](docs/images/channels.jpg)

| | |
| --- | --- |
| ![Home](docs/images/home.jpg) | ![All Apps](docs/images/all-apps.jpg) |
| ![Controls](docs/images/controls.jpg) | ![Wallpaper picker](docs/images/wallpapers.jpg) |

Screenshots taken on the TV with the app's own capture build; wallpaper from
[Unsplash](https://unsplash.com/license).

## What is here

| Part | What it does |
| --- | --- |
| [`apps/CleanHomeNative/`](apps/CleanHomeNative/) | Native Tizen .NET NUI launcher (TizenFX API 8): app dock, All Apps grid, saved channels strip, Controls popover, Unsplash slideshow. A native port of the [Clean Home](https://github.com/DavidNgugi/samsung-tv-unlock) web launcher's design. Italian UI. |
| [`apps/CleanHomeNative/tuner/`](apps/CleanHomeNative/tuner/) | Hidden web app that tunes a channel with the documented `tizen.tvchannel.tune()` and opens Live TV already on it. |
| [`apps/cleanhome-bridge/`](apps/cleanhome-bridge/) | Vetro Shard (root): stores the channel list, tunes by key presses as a fallback, and preloads the launcher and tuner after a TV restart. |
| [`docs/native-app.md`](docs/native-app.md) | Build and install steps, TV benchmarks, the channel path, and the Vetro facts it relies on. |
| [`tools/make-border-9patch.py`](tools/make-border-9patch.py) | Generates the rounded-border 9-patches. |

## Findings that may help others

- **Instant channel change from a native app.** No native or .NET API tunes a
  channel, and Samsung's internal tuner service refuses callers outside its
  own apps. A native app can still launch a tiny hidden web app with an
  `AppControl` carrying the channel; the web app calls the documented
  `tizen.tvchannel.tune()` and then opens `org.tizen.tv-viewer`.
- **Warm relaunch of a web app fires no `appcontrol`** on this TV, only
  `visibilitychange`. Read `getRequestedAppControl()` on visibility.
- **Keep a web app warm** with `background-support="enable"` and `hide()`
  instead of `exit()`; a hidden app still runs its timers and callbacks.
- **No prelaunch since 2019 models**, and headless TV web services need a
  partner certificate, so a root Shard preloads the apps after boot instead.
- **NUI API 8 quirks:** `BorderVisual` ignores `CornerRadius` (use 9-patches);
  setting `ImageView.DesiredWidth/Height` can throw `DivideByZeroException`;
  `OnResume` fires once at launch; no SVG renderer.

## Requirements

- A Samsung Tizen TV (tested only on a Q60A, Tizen 6.0) with [Vetro](https://github.com/andrearicci93/vetro)
  installed. Vetro gives root and runs the bridge Shard; the launcher works
  without it, but saved channels need the bridge's channel list.
- Tizen Studio CLI with a Samsung certificate profile for your TV, to sign
  the app ([Samsung: creating certificates](https://developer.samsung.com/smarttv/develop/getting-started/setting-up-sdk/creating-certificates.html)), and the .NET SDK
  (`Tizen.NET.Sdk` 1.2.1).
- Your own assets (icons, fonts, offline photos) and an Unsplash Access Key:
  [ASSETS.md](apps/CleanHomeNative/ASSETS.md).
- A one-time channel export into the bridge: see
  [Channel path](docs/native-app.md#channel-path-and-boot-preload). No
  exporter is included.

## Setup

1. Install Vetro with [its guide](https://github.com/andrearicci93/vetro/blob/main/app/docs/INSTALLATION.md). It covers Developer mode
   ([Samsung guide](https://developer.samsung.com/smarttv/develop/getting-started/using-sdk/tv-device.html)) and the TV's Host PC IP.
2. Install the Tizen Studio CLI and create a Samsung certificate profile
   ([Samsung guide](https://developer.samsung.com/smarttv/develop/getting-started/setting-up-sdk/creating-certificates.html)). Vetro's manual install path uses the same.
3. Add your assets and Unsplash key: [ASSETS.md](apps/CleanHomeNative/ASSETS.md).
4. Build, sign and install the native app and the tuner:
   [Build, sign, install and launch](docs/native-app.md#build-sign-install-and-launch).
5. Pack the bridge Shard, upload it in Vetro and switch it on:
   [bridge README](apps/cleanhome-bridge/README.md).
6. Export your channel list into the bridge once:
   [Channel path](docs/native-app.md#channel-path-and-boot-preload).
7. In Vetro → Launcher, set the native app (`tvunlock02.CleanHomeNui`) as the
   custom launcher so the Home key opens it.
8. Restart the TV. About 3 minutes later the bridge preloads the app and the
   tuner, then returns to Live TV, so the first channel press is instant.

PC tests (no TV needed):

```
dotnet test apps/CleanHomeNative/CleanHome.sln
node apps/cleanhome-bridge/test.js
node apps/CleanHomeNative/tuner/test.js
```

## License

MIT, see [LICENSE](LICENSE). Assets are not included (see step 3).

## Credits

- Design and behaviour follow [Clean Home](https://github.com/DavidNgugi/samsung-tv-unlock)
  by David Ngugi.
- Root and Shards: [Vetro](https://github.com/andrearicci93/vetro).

Not affiliated with Samsung. Use at your own risk: root changes on a TV can
void support and may be undone by firmware updates.
