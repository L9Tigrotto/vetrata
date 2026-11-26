# Assets (not included)

The icons, fonts and fallback photos the app uses come from the upstream Clean
Home web launcher or are third-party brand logos, so they are not in this repo.
The app builds without them; missing images show as empty tiles or monograms.

Tizen 6.0 (API 8) has no SVG renderer in NUI, so every icon must be a PNG
(transparent background, sRGB). Put your own files at these paths under
`src/CleanHome.Tizen/`:

| Path | What | Size |
| --- | --- | --- |
| `shared/res/icon.png` | app icon | square, any size |
| `res/fonts/Outfit-Light.ttf`, `res/fonts/Outfit-Medium.ttf` | [Outfit](https://fonts.google.com/specimen/Outfit) (OFL) | — |
| `res/fallback/landscape-1.jpg`, `landscape-2.jpg`, `autumn.jpg`, `christmas.jpg` | offline wallpapers | 1920x1080 |
| `res/icons/netflix.png`, `plex.png`, `appletv.png` | logos for known apps | 128x128 |
| `res/icons/youtube-card.png`, `primevideo-card.png`, `livetv-card.png` | dock cards | 256x256 |
| `res/icons/tv.png` | TV tile | 96x96 |
| `res/icons/ambient.png`, `wifi-on.png`, `gear.png`, `edit.png`, `wallpaper.png`, `theme.png`, `refresh.png`, `home.png` | Controls icons | 64x64 |

Fonts: NUI asks fontconfig for family `Outfit` plus a weight, so the TTF name
IDs 1/16 must read `Outfit` and 2/17 `Light` / `Medium`.

The tuner (`tuner/config.xml`) also expects a `tuner/icon.png`.

## Rounded border 9-patches (included)

API 8 `BorderVisual` ignores `View.CornerRadius`, so `UiKit.MakeBorderOverlay`
uses white 9-patch overlays in `res/ui/border-*.9.png`. Regenerate them with
`python tools/make-border-9patch.py`.

## Unsplash key and family photos

- Copy `src/CleanHome.Tizen/res/config.example.json` to `res/config.json`
  (git-ignored) and put your Unsplash Access Key in it.
- Optional: 1920x1080 `.jpg`/`.png` files in `src/CleanHome.Tizen/res/family/`
  (git-ignored) enable *Carosello foto*; it is hidden when the folder is empty.
