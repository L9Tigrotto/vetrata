# cleanhome-bridge (Vetro Shard 1.3.0)

A Vetro API 1 Shard that stores the TV's exported DVB-T channel list, preloads
Clean Home and the hidden web tuner after boot, and serves as the fallback tuner
for `tvunlock02.CleanHomeNui` when `chtuner001.Tuner` cannot be launched.

## What it runs as root

This Shard requests `permissions: ["exec"]` and executes only fixed command
templates on the TV:

- `/usr/bin/app_launcher -s org.tizen.tv-viewer`: brings Live TV to the front.
  Also ends the boot preload when Live TV was on screen before it, once the
  tuner has hidden (AUL status `4`, max 10 s).
- `/usr/bin/app_launcher -s tvunlock02.CleanHomeNui`: preloads Clean Home once
  after boot (only while `/proc/uptime` is under 600 s, the app is not already
  running, and only Live TV, Clean Home, or no app is in the foreground).
- `/usr/bin/app_launcher -s chtuner001.Tuner`: preloads the hidden tuner once
  after boot under the same foreground rule once Clean Home is running (the
  tuner hides itself so Clean Home stays in front).
- `aul_test getallappstatus 2>&1`: polls until `org.tizen.tv-viewer` reaches
  AUL foreground status (`2` or `3`, max 5 s) during tune, and during boot
  preload waits for the UI to come up (every 3 s while uptime is under 600 s)
  and for Clean Home to reach foreground (every 500 ms, max 10 s).
- `/usr/bin/input_keyevent 0` .. `/usr/bin/input_keyevent 9` and
  `/usr/bin/input_keyevent Return`: injects the channel number digits and OK.

Channel list storage uses Vetro's `ctx.config.set` (`config.json`) exclusively;
no channel data ever passes through the shell.

## HTTP routes and security rules

Exposed under `http://127.0.0.1:8099/plugins/cleanhome-bridge/api/`:

- `GET channels`: returns `{ "channels": [...], "updatedAt": <ms> }`.
- `POST channels`: validates and replaces the stored list.
- `POST tune`: fallback when `chtuner001.Tuner` is unavailable; validates
  `{"major": n, "minor": n}`, responds `202 Accepted`, launches
  `org.tizen.tv-viewer`, waits up to 5 s for foreground, and injects the digits
  plus `Return`.

Because Vetro permits loopback requests without pairing, every route enforces:

- Requests with an `http://` or `https://` `Origin` header are rejected (`403`).
  `POST tune` also rejects any `Origin` header (`403`) and requires
  `Content-Type: application/json` (`415`). `POST channels` keeps accepting
  `text/plain` with a `file://` or `null` `Origin` for the web launcher export.
- Request body hard cap of 128 KB (`413` if exceeded) and 5 s read timeout
  (`408`, socket closed).
- `POST tune` enforces a 1 s cooldown (`429` if repeated sooner); `POST channels`
  skips `ctx.config.set` when the validated list equals the stored one.
- Maximum 1000 channels per list.
- `major` strictly an integer matching `^\d{1,4}$` (`1..9999`).
- `minor` strictly an integer `0..65535` (`^\d{1,5}$`, stored only; never sent
  to the shell).
- `name` strictly 1-64 printable characters (no control characters).
- Constant command templates only: no request text is ever interpolated into a
  shell command.
- Unknown routes return `404`; unsupported methods return `405`.

## Install (Vetro Developer mode)

1. Pack `manifest.json` and `index.js` into a `.vplugin` bundle with Vetro's
   packer (`app/scripts/vetro-plugin.cjs` in the Vetro repo, with
   `app/service/plugin-host.js` beside it). Copy the two files to a folder
   named `cleanhome-bridge` first so `test.js` and this README stay out:
   `node vetro-plugin.cjs check <folder>`, then
   `node vetro-plugin.cjs pack <folder> build` -> `build/cleanhome-bridge-1.3.0.vplugin`.
2. Open the Vetro dashboard (`http://<TV-IP>:8099/`), enable **Developer mode**,
   and upload `build/cleanhome-bridge-1.3.0.vplugin` from the Shards page.
3. Switch **Clean Home Channel Bridge** on.
4. Fill the channel list once: from a web app with the `tv.channel` privilege,
   read `tizen.tvchannel.getChannelList` and `POST` it to `channels` (see
   [Channel path](../../docs/native-app.md#channel-path-and-boot-preload)). No exporter is included in this repo.

## Remove

1. Open the Vetro dashboard (`http://<TV-IP>:8099/`) -> **Shards**.
2. Switch **Clean Home Channel Bridge** off and delete it.
3. Disable Developer mode if no longer needed.
