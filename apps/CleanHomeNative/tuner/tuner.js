"use strict";

var LIVE_TV_APP = "org.tizen.tv-viewer";
var TUNE_TIMEOUT_MS = 2500;

var activeRun = 0;
var pendingTimer = null;
var pendingClear = null;
var pendingChannel = null;

function clearPending() {
  if (pendingTimer !== null && pendingClear) {
    try { pendingClear(pendingTimer); } catch (e) {}
  }
  pendingTimer = null;
  pendingClear = null;
  pendingChannel = null;
}

function parseUint(raw) {
  if (raw === null || raw === undefined) return NaN;
  var s = String(raw).trim();
  if (!/^\d+$/.test(s)) return NaN;
  return parseInt(s, 10);
}

function readChannel(tz) {
  var data = null;
  try {
    var req = tz.application.getCurrentApplication().getRequestedAppControl();
    if (req && req.appControl && req.appControl.data) {
      data = req.appControl.data;
    }
  } catch (e) {
    return null;
  }
  if (!data || !data.length) return null;

  var hasMajor = false;
  var rawMajor = null;
  var rawMinor = null;
  for (var i = 0; i < data.length; i++) {
    var item = data[i];
    if (!item || !item.key) continue;
    var val = Array.isArray(item.value) ? item.value[0] : item.value;
    if (item.key === "major") {
      hasMajor = true;
      rawMajor = val;
    } else if (item.key === "minor") {
      rawMinor = val;
    }
  }

  if (!hasMajor) return null;
  var major = parseUint(rawMajor);
  if (isNaN(major) || major < 1 || major > 9999) return false;
  var minor = parseUint(rawMinor);
  return { major: major, minor: isNaN(minor) ? 0 : minor };
}

function hideApp(tz) {
  try { tz.application.getCurrentApplication().hide(); } catch (e) {}
}

function runTuner(tz, setTimer, clearTimer) {
  var ch = readChannel(tz);
  if (
    pendingChannel &&
    ch &&
    pendingChannel.major === ch.major &&
    pendingChannel.minor === ch.minor
  ) {
    return;
  }

  clearPending();
  var token = ++activeRun;
  var opened = false;
  var finished = false;

  function finish() {
    if (token !== activeRun || finished) return;
    finished = true;
    hideApp(tz);
  }

  function openLive() {
    if (token !== activeRun || opened) return;
    opened = true;
    clearPending();
    try {
      tz.application.launch(LIVE_TV_APP, finish, finish);
    } catch (e) {
      finish();
    }
  }

  if (ch === null) {
    finish();
    // At boot hide() can run before the window is shown and be lost (seen once on the TV): repeat it.
    var rehide = function () { if (token === activeRun) hideApp(tz); };
    setTimer(rehide, 1000);
    setTimer(rehide, 3000);
    return;
  }

  // No hide here: the TV fronts the tuner anyway, and hiding shows Clean Home again before Live TV.
  if (!ch || !tz.tvchannel) {
    openLive();
    return;
  }

  pendingClear = clearTimer;
  pendingTimer = setTimer(openLive, TUNE_TIMEOUT_MS);
  pendingChannel = ch;
  try {
    tz.tvchannel.tune(
      { major: ch.major, minor: ch.minor },
      {
        onsuccess: openLive,
        onnosignal: openLive,
        onprograminforeceived: function () {}
      },
      openLive
    );
  } catch (e) {
    openLive();
  }
}

if (typeof module !== "undefined" && module.exports) {
  module.exports = runTuner;
} else if (typeof window !== "undefined") {
  var boot = function () {
    if (window.tizen) {
      runTuner(
        window.tizen,
        function (fn, ms) { return window.setTimeout(fn, ms); },
        function (id) { window.clearTimeout(id); }
      );
    }
  };
  window.addEventListener("appcontrol", boot);
  document.addEventListener("visibilitychange", function () {
    if (document.visibilityState === "visible") boot();
  });
  if (document.readyState === "complete") {
    boot();
  } else {
    window.addEventListener("load", boot);
  }
}
