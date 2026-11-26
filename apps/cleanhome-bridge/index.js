
/* Vetro Shard (API 1, plain ES5 for Node 4.4):
 * Channel list store and tuner bridge for Clean Home.
 *
 * Security invariants:
 * - Every shell command is chosen from constant templates; request text never
 *   enters any shell command.
 * - Channel list persistence uses ctx.config.set only, never the shell.
 * - Strict input validation: body <= 128 KB, <= 1000 channels, major ^\d{1,4}$,
 *   minor 0..65535 (^\d{1,5}$), printable name <= 64 chars.
 * - Unknown routes and HTTP methods are rejected with 404 / 405.
 */
'use strict';

var fs = require('fs');

var MAX_BODY_BYTES = 131072; // 128 KB
var BODY_TIMEOUT_MS = 5000;
var TUNE_COOLDOWN_MS = 1000;
var MAX_CHANNELS = 1000;
var MAX_NAME_LEN = 64;
var POLL_INTERVAL_MS = 250;
var POLL_TIMEOUT_MS = 5000;
var SETTLE_AFTER_FG_MS = 250;
var KEY_GAP_MS = 150;
var PRELOAD_MAX_UPTIME_S = 600;
var PRELOAD_READY_POLL_MS = 3000;
var PRELOAD_FG_POLL_MS = 500;
var PRELOAD_FG_TIMEOUT_MS = 10000;
var PRELOAD_TUNER_HIDE_TIMEOUT_MS = 10000;

var RE_MAJOR = /^\d{1,4}$/;
var RE_MINOR = /^\d{1,5}$/;
var RE_PRINTABLE_NAME = /^[\x20-\x7E\u00A0-\u024F\u2013\u2014\u2018\u2019\u2026]{1,64}$/;
var RE_AUL_STATUS = /pid:\s*(\d+)\s+appid:\s*(\S+)[^=]*?status:\s*(\d+)/g;
var RE_HTTP_ORIGIN = /^https?:\/\//i;
var RE_JSON_CT = /^application\/json(?:\s*;|$)/i;

var APP_ID_HOME = 'tvunlock02.CleanHomeNui';
var APP_ID_TUNER = 'chtuner001.Tuner';
var APP_ID_TV = 'org.tizen.tv-viewer';

var CMD_LAUNCH_TV = '/usr/bin/app_launcher -s org.tizen.tv-viewer';
var CMD_LAUNCH_HOME = '/usr/bin/app_launcher -s tvunlock02.CleanHomeNui';
var CMD_LAUNCH_TUNER = '/usr/bin/app_launcher -s chtuner001.Tuner';
var CMD_APP_STATUS = 'aul_test getallappstatus 2>&1';
var CMD_KEY_RETURN = '/usr/bin/input_keyevent Return';
var DIGIT_CMDS = {
    '0': '/usr/bin/input_keyevent 0',
    '1': '/usr/bin/input_keyevent 1',
    '2': '/usr/bin/input_keyevent 2',
    '3': '/usr/bin/input_keyevent 3',
    '4': '/usr/bin/input_keyevent 4',
    '5': '/usr/bin/input_keyevent 5',
    '6': '/usr/bin/input_keyevent 6',
    '7': '/usr/bin/input_keyevent 7',
    '8': '/usr/bin/input_keyevent 8',
    '9': '/usr/bin/input_keyevent 9'
};

function getHeader(req, lowerName) {
    if (!req || !req.headers) return null;
    if (Object.prototype.hasOwnProperty.call(req.headers, lowerName)) {
        var direct = req.headers[lowerName];
        return direct === undefined || direct === null ? null : String(direct);
    }
    var keys = Object.keys(req.headers);
    for (var i = 0; i < keys.length; i++) {
        if (keys[i].toLowerCase() === lowerName) {
            var val = req.headers[keys[i]];
            return val === undefined || val === null ? null : String(val);
        }
    }
    return null;
}

function sendJson(res, statusCode, obj, extraHeaders) {
    var payload = JSON.stringify(obj);
    var headers = {
        'Content-Type': 'application/json; charset=utf-8',
        'Content-Length': Buffer.byteLength(payload, 'utf8'),
        'Cache-Control': 'no-store'
    };
    if (extraHeaders) {
        var keys = Object.keys(extraHeaders);
        for (var i = 0; i < keys.length; i++) {
            headers[keys[i]] = extraHeaders[keys[i]];
        }
    }
    res.writeHead(statusCode, headers);
    res.end(payload);
}

// After 408/413 the rest of the body may still be on the socket; close it so those bytes are never read as a new request.
function sendReject(req, res, statusCode, err) {
    if (!statusCode) return;
    var close = statusCode === 413 || statusCode === 408;
    sendJson(res, statusCode, { ok: false, error: err }, close ? { Connection: 'close' } : null);
    if (close) {
        res.on('finish', function () { req.destroy(); });
    }
}

function readJsonBody(req, maxBytes, timeoutMs, callback) {
    var chunks = [];
    var total = 0;
    var finished = false;
    var timer = setTimeout(function () {
        done('body_timeout', 408, null);
    }, timeoutMs);

    function done(err, statusCode, data) {
        if (finished) return;
        finished = true;
        if (timer !== null) {
            clearTimeout(timer);
            timer = null;
        }
        chunks = [];
        callback(err, statusCode, data);
    }

    req.on('data', function (chunk) {
        if (finished) return;
        var buf = Buffer.isBuffer(chunk) ? chunk : new Buffer(String(chunk), 'utf8');
        total += buf.length;
        if (total > maxBytes) {
            done('body_too_large', 413, null);
            return;
        }
        chunks.push(buf);
    });

    req.on('end', function () {
        if (finished) return;
        var raw = Buffer.concat(chunks, total).toString('utf8');
        if (!raw) {
            done('empty_body', 400, null);
            return;
        }
        var parsed;
        try {
            parsed = JSON.parse(raw);
        } catch (e) {
            done('invalid_json', 400, null);
            return;
        }
        done(null, 200, parsed);
    });

    req.on('aborted', function () {
        done('aborted', 0, null);
    });

    req.on('error', function () {
        done('read_error', 400, null);
    });
}

function isStrictInt(value) {
    return typeof value === 'number' && isFinite(value) && Math.floor(value) === value;
}

function validateMajor(value) {
    if (!isStrictInt(value)) return null;
    if (value < 1 || value > 9999) return null;
    var text = String(value);
    if (!RE_MAJOR.test(text)) return null;
    return value;
}

function validateMinor(value) {
    if (value === undefined || value === null) return 0;
    if (!isStrictInt(value)) return null;
    if (value < 0 || value > 65535) return null;
    var text = String(value);
    if (!RE_MINOR.test(text)) return null;
    return value;
}

function validateName(value) {
    if (typeof value !== 'string') return null;
    var trimmed = value.replace(/^\s+|\s+$/g, '');
    if (trimmed.length < 1 || trimmed.length > MAX_NAME_LEN) return null;
    if (!RE_PRINTABLE_NAME.test(trimmed)) return null;
    return trimmed;
}

function validateChannelList(payload) {
    var list = null;
    if (Array.isArray(payload)) {
        list = payload;
    } else if (payload && typeof payload === 'object' && Array.isArray(payload.channels)) {
        list = payload.channels;
    } else {
        return { ok: false, error: 'expected_channels_array' };
    }

    if (list.length > MAX_CHANNELS) {
        return { ok: false, error: 'too_many_channels' };
    }

    // One odd channel (long name, emoji) must not throw away the other 444: skip and count it.
    var cleaned = [];
    var skipped = 0;
    for (var i = 0; i < list.length; i++) {
        var entry = list[i];
        var major = entry && typeof entry === 'object' ? validateMajor(entry.major) : null;
        var minor = major !== null ? validateMinor(entry.minor) : null;
        var name = major !== null && typeof entry.name === 'string' ? validateName(entry.name.slice(0, MAX_NAME_LEN)) : null;
        if (major === null || minor === null || name === null) {
            skipped++;
            continue;
        }
        cleaned.push({ major: major, minor: minor, name: name });
    }
    if (!cleaned.length) {
        return { ok: false, error: 'no_valid_channels' };
    }

    cleaned.sort(function (a, b) {
        return (a.major - b.major) || (a.minor - b.minor);
    });
    return { ok: true, channels: cleaned, skipped: skipped };
}

function channelsEqual(a, b) {
    if (!Array.isArray(a) || !Array.isArray(b) || a.length !== b.length) return false;
    for (var i = 0; i < a.length; i++) {
        if (!a[i] || !b[i]) return false;
        if (a[i].major !== b[i].major || a[i].minor !== b[i].minor || a[i].name !== b[i].name) {
            return false;
        }
    }
    return true;
}

function readProcUptime() {
    try {
        var raw = fs.readFileSync('/proc/uptime', 'utf8');
        var seconds = parseFloat(raw);
        return (typeof seconds === 'number' && isFinite(seconds) && seconds >= 0) ? seconds : null;
    } catch (e) {
        return null;
    }
}

function isForegroundStatus(status) {
    return status === '2' || status === '3';
}

function parseAppStatuses(stdout) {
    var apps = {};
    var count = 0;
    if (typeof stdout !== 'string' || !stdout) return { apps: apps, count: 0 };
    RE_AUL_STATUS.lastIndex = 0;
    var match;
    while ((match = RE_AUL_STATUS.exec(stdout)) !== null) {
        var appId = match[2];
        var status = match[3];
        if (!Object.prototype.hasOwnProperty.call(apps, appId)) {
            count++;
            apps[appId] = status;
        } else if (isForegroundStatus(status)) {
            apps[appId] = status;
        }
    }
    return { apps: apps, count: count };
}

function isAppForeground(stdout, appId) {
    var parsed = parseAppStatuses(stdout);
    return Object.prototype.hasOwnProperty.call(parsed.apps, appId) && isForegroundStatus(parsed.apps[appId]);
}

function canPreload(apps) {
    var keys = Object.keys(apps);
    for (var i = 0; i < keys.length; i++) {
        var id = keys[i];
        if (isForegroundStatus(apps[id]) && id !== APP_ID_TV && id !== APP_ID_HOME) {
            return false;
        }
    }
    return true;
}

// ctx.execute resolves (does not reject) when a command fails: check the result.
function cmdOk(result) {
    return !!(result && !result.timed_out && result.exit_code === 0);
}

function buildDigitCommands(major) {
    var digits = String(major);
    if (!RE_MAJOR.test(digits)) return null;
    var cmds = [];
    for (var i = 0; i < digits.length; i++) {
        var cmd = DIGIT_CMDS[digits.charAt(i)];
        if (!cmd) return null;
        cmds.push(cmd);
    }
    cmds.push(CMD_KEY_RETURN);
    return cmds;
}

module.exports = function (ctx) {
    var running = false;
    var tuneSeq = 0;
    var pollTimer = null;
    var keyTimer = null;
    var preloadSeq = 0;
    var preloadTimer = null;
    var preloadState = '';
    var preloadReturnTv = false;
    var lastTuneAt = 0;
    var lastTuneMajor = 0;
    var lastError = '';
    var readUptimeFn = (ctx && typeof ctx.readUptime === 'function') ? ctx.readUptime : readProcUptime;
    var bodyTimeoutMs = (ctx && typeof ctx.bodyTimeoutMs === 'number' && ctx.bodyTimeoutMs > 0) ? ctx.bodyTimeoutMs : BODY_TIMEOUT_MS;

    function clearTimers() {
        if (pollTimer !== null) {
            clearTimeout(pollTimer);
            pollTimer = null;
        }
        if (keyTimer !== null) {
            clearTimeout(keyTimer);
            keyTimer = null;
        }
    }

    function clearPreloadTimer() {
        if (preloadTimer !== null) {
            clearTimeout(preloadTimer);
            preloadTimer = null;
        }
    }

    function getUptime() {
        try {
            var val = readUptimeFn();
            return (typeof val === 'number' && isFinite(val) && val >= 0) ? val : null;
        } catch (e) {
            return null;
        }
    }

    // Back to Live TV when it was on screen before the preload, so the user keeps watching.
    function endPreload(pseq, state) {
        if (!running || pseq !== preloadSeq) return;
        preloadState = state;
        if (!preloadReturnTv) return;
        ctx.execute(CMD_LAUNCH_TV, 3000).then(function (result) {
            if (pseq === preloadSeq && !cmdOk(result)) preloadState = state + ',failed:return_tv';
        }, function () {
            if (pseq === preloadSeq) preloadState = state + ',failed:return_tv';
        });
    }

    // Wait until the tuner has hidden itself (AUL status 4); on timeout Live TV covers it anyway.
    function pollTunerHidden(pseq, startedAt) {
        if (!running || pseq !== preloadSeq) return;
        function retryOrEnd() {
            if (!running || pseq !== preloadSeq) return;
            if (Date.now() - startedAt >= PRELOAD_TUNER_HIDE_TIMEOUT_MS) {
                endPreload(pseq, 'done:tuner_not_hidden');
                return;
            }
            preloadTimer = setTimeout(function () {
                preloadTimer = null;
                pollTunerHidden(pseq, startedAt);
            }, PRELOAD_FG_POLL_MS);
        }
        ctx.execute(CMD_APP_STATUS, 1500).then(function (result) {
            if (!running || pseq !== preloadSeq) return;
            if (cmdOk(result) && parseAppStatuses(result.stdout).apps[APP_ID_TUNER] === '4') {
                endPreload(pseq, 'done');
                return;
            }
            retryOrEnd();
        }, retryOrEnd);
    }

    function launchPreloadTuner(pseq) {
        if (!running || pseq !== preloadSeq) return;
        ctx.execute(CMD_LAUNCH_TUNER, 3000).then(function (result) {
            if (!running || pseq !== preloadSeq) return;
            if (!cmdOk(result)) {
                endPreload(pseq, 'failed:launch_tuner');
                return;
            }
            pollTunerHidden(pseq, Date.now());
        }, function () {
            endPreload(pseq, 'failed:launch_tuner');
        });
    }

    function pollHomeForeground(pseq, startedAt, needTuner) {
        if (!running || pseq !== preloadSeq) return;
        function retryOrFail() {
            if (!running || pseq !== preloadSeq) return;
            if (Date.now() - startedAt >= PRELOAD_FG_TIMEOUT_MS) {
                endPreload(pseq, 'failed:home_fg');
                return;
            }
            preloadTimer = setTimeout(function () {
                preloadTimer = null;
                pollHomeForeground(pseq, startedAt, needTuner);
            }, PRELOAD_FG_POLL_MS);
        }
        ctx.execute(CMD_APP_STATUS, 1500).then(function (result) {
            if (!running || pseq !== preloadSeq) return;
            if (cmdOk(result) && isAppForeground(result.stdout, APP_ID_HOME)) {
                if (needTuner) {
                    launchPreloadTuner(pseq);
                } else {
                    endPreload(pseq, 'done');
                }
                return;
            }
            retryOrFail();
        }, retryOrFail);
    }

    function launchPreloadApps(pseq, apps) {
        if (!running || pseq !== preloadSeq) return;
        var homeRunning = Object.prototype.hasOwnProperty.call(apps, APP_ID_HOME);
        var tunerRunning = Object.prototype.hasOwnProperty.call(apps, APP_ID_TUNER);
        if (homeRunning && tunerRunning) {
            preloadState = 'already_running';
            return;
        }
        if (!homeRunning) {
            ctx.execute(CMD_LAUNCH_HOME, 3000).then(function (result) {
                if (!running || pseq !== preloadSeq) return;
                if (!cmdOk(result)) {
                    endPreload(pseq, 'failed:launch_home');
                    return;
                }
                pollHomeForeground(pseq, Date.now(), !tunerRunning);
            }, function () {
                endPreload(pseq, 'failed:launch_home');
            });
            return;
        }
        launchPreloadTuner(pseq);
    }

    function pollPreloadReady(pseq) {
        if (!running || pseq !== preloadSeq) return;
        function retryOrFail() {
            if (!running || pseq !== preloadSeq) return;
            var upAfter = getUptime();
            if (upAfter === null || upAfter >= PRELOAD_MAX_UPTIME_S) {
                preloadState = 'failed:ready_timeout';
                return;
            }
            preloadTimer = setTimeout(function () {
                preloadTimer = null;
                if (!running || pseq !== preloadSeq) return;
                var upNow = getUptime();
                if (upNow === null || upNow >= PRELOAD_MAX_UPTIME_S) {
                    preloadState = 'failed:ready_timeout';
                    return;
                }
                pollPreloadReady(pseq);
            }, PRELOAD_READY_POLL_MS);
        }
        ctx.execute(CMD_APP_STATUS, 3000).then(function (result) {
            if (!running || pseq !== preloadSeq) return;
            if (cmdOk(result)) {
                var parsed = parseAppStatuses(result.stdout);
                if (parsed.count > 0) {
                    if (!canPreload(parsed.apps)) {
                        preloadState = 'skipped_busy';
                        return;
                    }
                    var tvStatus = parsed.apps[APP_ID_TV];
                    preloadReturnTv = tvStatus === '2' || tvStatus === '3';
                    launchPreloadApps(pseq, parsed.apps);
                    return;
                }
            }
            retryOrFail();
        }, retryOrFail);
    }

    function runPreload(pseq) {
        if (!running || pseq !== preloadSeq) return;
        var up = getUptime();
        if (up === null || up >= PRELOAD_MAX_UPTIME_S) {
            preloadState = 'skipped_uptime';
            return;
        }
        pollPreloadReady(pseq);
    }

    function loadStoredChannels() {
        try {
            var cfg = ctx.config.get() || {};
            if (Array.isArray(cfg.channels)) {
                return {
                    channels: cfg.channels,
                    updatedAt: typeof cfg.updatedAt === 'number' ? cfg.updatedAt : 0
                };
            }
        } catch (e) {
            lastError = 'config_read_failed';
        }
        return { channels: [], updatedAt: 0 };
    }

    function sendKeySequence(seq, cmds, idx) {
        if (!running || seq !== tuneSeq || idx >= cmds.length) return;
        ctx.execute(cmds[idx], 1500).then(function (result) {
            if (!running || seq !== tuneSeq) return;
            // A dropped digit would tune the wrong channel (105 -> 15): stop instead.
            if (!cmdOk(result)) {
                lastError = 'key_inject_failed';
                return;
            }
            if (idx + 1 < cmds.length) {
                keyTimer = setTimeout(function () {
                    keyTimer = null;
                    sendKeySequence(seq, cmds, idx + 1);
                }, KEY_GAP_MS);
            }
        }, function () {
            if (seq === tuneSeq) lastError = 'key_inject_failed';
        });
    }

    function pollForTvViewer(seq, cmds, startedAt) {
        if (!running || seq !== tuneSeq) return;
        ctx.execute(CMD_APP_STATUS, 1500).then(function (result) {
            if (!running || seq !== tuneSeq) return;
            var stdout = result && typeof result.stdout === 'string' ? result.stdout : '';
            if (isAppForeground(stdout, APP_ID_TV)) {
                keyTimer = setTimeout(function () {
                    keyTimer = null;
                    sendKeySequence(seq, cmds, 0);
                }, SETTLE_AFTER_FG_MS);
                return;
            }
            if (Date.now() - startedAt >= POLL_TIMEOUT_MS) {
                lastError = 'tv_viewer_timeout';
                return;
            }
            pollTimer = setTimeout(function () {
                pollTimer = null;
                pollForTvViewer(seq, cmds, startedAt);
            }, POLL_INTERVAL_MS);
        }, function () {
            if (!running || seq !== tuneSeq) return;
            if (Date.now() - startedAt >= POLL_TIMEOUT_MS) {
                lastError = 'status_poll_failed';
                return;
            }
            pollTimer = setTimeout(function () {
                pollTimer = null;
                pollForTvViewer(seq, cmds, startedAt);
            }, POLL_INTERVAL_MS);
        });
    }

    function startTune(major) {
        var cmds = buildDigitCommands(major);
        if (!cmds) return false;

        clearTimers();
        var seq = ++tuneSeq;
        var startedAt = Date.now();
        lastTuneAt = startedAt;
        lastTuneMajor = major;
        lastError = '';

        ctx.execute(CMD_LAUNCH_TV, 3000).then(function (result) {
            if (!running || seq !== tuneSeq) return;
            if (!cmdOk(result)) {
                lastError = 'launch_failed';
                return;
            }
            pollForTvViewer(seq, cmds, startedAt);
        }, function () {
            if (!running || seq !== tuneSeq) return;
            lastError = 'launch_failed';
        });
        return true;
    }

    return {
        start: function () {
            if (running) return;
            running = true;
            lastError = '';
            clearPreloadTimer();
            var pseq = ++preloadSeq;
            preloadState = 'waiting';
            preloadTimer = setTimeout(function () {
                preloadTimer = null;
                runPreload(pseq);
            }, 0);
        },

        stop: function () {
            running = false;
            tuneSeq++;
            preloadSeq++;
            clearTimers();
            clearPreloadTimer();
        },

        status: function () {
            var stored = loadStoredChannels();
            return {
                channels: stored.channels.length,
                updatedAt: stored.updatedAt,
                lastTuneMajor: lastTuneMajor,
                lastTuneAt: lastTuneAt,
                lastError: lastError,
                preload: preloadState
            };
        },

        route: function (req, res, sub) {
            var path = typeof sub === 'string' ? sub : '';
            var method = (req && req.method) ? String(req.method).toUpperCase() : '';
            var origin = getHeader(req, 'origin');

            if (origin !== null && RE_HTTP_ORIGIN.test(origin.replace(/^\s+/, ''))) {
                sendJson(res, 403, { ok: false, error: 'forbidden_origin' });
                return true;
            }

            if (path === 'channels') {
                if (method === 'GET') {
                    var stored = loadStoredChannels();
                    sendJson(res, 200, stored);
                    return true;
                }
                if (method === 'POST') {
                    readJsonBody(req, MAX_BODY_BYTES, bodyTimeoutMs, function (err, statusCode, body) {
                        if (err) {
                            sendReject(req, res, statusCode, err);
                            return;
                        }
                        var check = validateChannelList(body);
                        if (!check.ok) {
                            sendJson(res, 400, { ok: false, error: check.error });
                            return;
                        }
                        var existing = loadStoredChannels();
                        if (channelsEqual(existing.channels, check.channels)) {
                            sendJson(res, 200, {
                                ok: true,
                                count: check.channels.length,
                                skipped: check.skipped,
                                updatedAt: existing.updatedAt
                            });
                            return;
                        }
                        var updatedAt = Date.now();
                        try {
                            ctx.config.set({
                                channels: check.channels,
                                updatedAt: updatedAt
                            });
                        } catch (e) {
                            lastError = 'config_write_failed';
                            sendJson(res, 500, { ok: false, error: 'config_write_failed' });
                            return;
                        }
                        sendJson(res, 200, {
                            ok: true,
                            count: check.channels.length,
                            skipped: check.skipped,
                            updatedAt: updatedAt
                        });
                    });
                    return true;
                }
                sendJson(res, 405, { ok: false, error: 'method_not_allowed' }, { Allow: 'GET, POST' });
                return true;
            }

            if (path === 'tune') {
                if (method !== 'POST') {
                    sendJson(res, 405, { ok: false, error: 'method_not_allowed' }, { Allow: 'POST' });
                    return true;
                }
                if (origin !== null) {
                    sendJson(res, 403, { ok: false, error: 'forbidden_origin' });
                    return true;
                }
                var contentType = getHeader(req, 'content-type');
                if (contentType === null || !RE_JSON_CT.test(contentType.replace(/^\s+|\s+$/g, ''))) {
                    sendJson(res, 415, { ok: false, error: 'unsupported_media_type' });
                    return true;
                }
                readJsonBody(req, MAX_BODY_BYTES, bodyTimeoutMs, function (err, statusCode, body) {
                    if (err) {
                        sendReject(req, res, statusCode, err);
                        return;
                    }
                    if (!body || typeof body !== 'object' || Array.isArray(body)) {
                        sendJson(res, 400, { ok: false, error: 'invalid_payload' });
                        return;
                    }
                    var major = validateMajor(body.major);
                    var minor = validateMinor(body.minor);
                    if (major === null || minor === null) {
                        sendJson(res, 400, { ok: false, error: 'invalid_channel' });
                        return;
                    }
                    if (!running) {
                        sendJson(res, 503, { ok: false, error: 'shard_stopped' });
                        return;
                    }
                    var elapsed = Date.now() - lastTuneAt;
                    if (lastTuneAt > 0 && elapsed >= 0 && elapsed < TUNE_COOLDOWN_MS) {
                        sendJson(res, 429, { ok: false, error: 'rate_limited' });
                        return;
                    }
                    if (!startTune(major)) {
                        sendJson(res, 400, { ok: false, error: 'invalid_channel' });
                        return;
                    }
                    sendJson(res, 202, { ok: true, major: major, minor: minor });
                });
                return true;
            }

            sendJson(res, 404, { ok: false, error: 'not_found' });
            return true;
        }
    };
};
