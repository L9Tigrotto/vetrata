"use strict";

var assert = require("assert");
var runTuner = require("./tuner.js");

function makeHarness(options) {
  var opts = options || {};
  var tunes = [];
  var launches = [];
  var hides = 0;
  var exits = 0;
  var events = [];
  var timers = [];
  var cleared = [];
  var nextTimerId = 1;
  var currentReq = opts.noAppControl ? null : {
    appControl: {
      data: opts.data === undefined ? [] : opts.data
    }
  };

  var tz = {
    tvchannel: opts.noTvChannel ? undefined : {
      tune: function (arg, cb, errCb) {
        events.push("tune");
        tunes.push({ arg: arg, cb: cb, errCb: errCb });
        if (opts.tuneThrows) throw new Error("tune failed");
      }
    },
    application: {
      getCurrentApplication: function () {
        return {
          getRequestedAppControl: function () {
            return currentReq;
          },
          hide: function () {
            hides += 1;
            events.push("hide");
          },
          exit: function () {
            exits += 1;
            events.push("exit");
          }
        };
      },
      launch: function (appId, onSuccess, onError) {
        events.push("launch");
        launches.push({ appId: appId, onSuccess: onSuccess, onError: onError });
        if (opts.launchThrows) throw new Error("launch failed");
        if (opts.launchFails) {
          if (onError) onError(new Error("launch rejected"));
        } else {
          if (onSuccess) onSuccess();
        }
      }
    }
  };

  function setTimer(fn, ms) {
    var id = nextTimerId++;
    timers.push({ id: id, fn: fn, ms: ms, active: true });
    return id;
  }

  function clearTimer(id) {
    cleared.push(id);
    for (var i = 0; i < timers.length; i++) {
      if (timers[i].id === id) timers[i].active = false;
    }
  }

  function fireTimer(index) {
    var t = timers[index === undefined ? timers.length - 1 : index];
    if (t && t.active) {
      t.active = false;
      t.fn();
    }
  }

  return {
    tz: tz,
    setTimer: setTimer,
    clearTimer: clearTimer,
    fireTimer: fireTimer,
    setData: function (data) {
      currentReq = { appControl: { data: data } };
    },
    tunes: tunes,
    launches: launches,
    events: events,
    timers: timers,
    cleared: cleared,
    getHides: function () { return hides; },
    getExits: function () { return exits; }
  };
}

function assertNoHideBefore(events, target) {
  var hideIdx = events.indexOf("hide");
  var targetIdx = events.indexOf(target);
  assert.ok(
    targetIdx !== -1 && (hideIdx === -1 || hideIdx > targetIdx),
    "expected no hide before " + target + ", got: " + events.join(", ")
  );
}

var passed = 0;
function test(name, fn) {
  fn();
  passed += 1;
  console.log("PASS: " + name);
}

test("tune onsuccess launches Live TV once and hides after launch without exiting", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.tunes.length, 1);
  assert.deepStrictEqual(h.tunes[0].arg, { major: 6, minor: 0 });
  assert.strictEqual(h.timers.length, 1);
  assert.strictEqual(h.timers[0].ms, 2500);
  assert.strictEqual(h.launches.length, 0);
  assertNoHideBefore(h.events, "tune");
  assert.strictEqual(h.getHides(), 0);
  assert.strictEqual(h.getExits(), 0);

  h.tunes[0].cb.onsuccess();

  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
  assert.strictEqual(h.timers[0].active, false);
});

test("tune onnosignal launches Live TV once and hides after launch without exiting", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.tunes.length, 1);
  assertNoHideBefore(h.events, "tune");
  h.tunes[0].cb.onnosignal();

  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
});

test("stale channel: timer fires after 2.5s, late onsuccess does not relaunch", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["99"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.timers.length, 1);
  assert.strictEqual(h.timers[0].ms, 2500);
  assertNoHideBefore(h.events, "tune");
  h.fireTimer(0);

  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);

  h.tunes[0].cb.onsuccess();
  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
});

test("tune error callback launches Live TV once and hides after launch without exiting", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["1"] },
      { key: "minor", value: ["65534"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);
  assertNoHideBefore(h.events, "tune");

  h.tunes[0].errCb(new Error("not found"));

  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
  assert.strictEqual(h.timers[0].active, false);
});

test("tune throwing synchronously launches Live TV once and hides after launch without exiting", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["5"] },
      { key: "minor", value: ["0"] }
    ],
    tuneThrows: true
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.tunes.length, 1);
  assertNoHideBefore(h.events, "tune");
  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
  assert.strictEqual(h.timers[0].active, false);
});

test("no app control data skips tune and Live TV launch and only hides without exiting", function () {
  var h1 = makeHarness({ data: [] });
  runTuner(h1.tz, h1.setTimer, h1.clearTimer);
  assert.strictEqual(h1.tunes.length, 0);
  assert.strictEqual(h1.launches.length, 0);
  assert.strictEqual(h1.getExits(), 0);
  assert.ok(h1.getHides() >= 1);

  var h2 = makeHarness({ noAppControl: true });
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  assert.strictEqual(h2.tunes.length, 0);
  assert.strictEqual(h2.launches.length, 0);
  assert.strictEqual(h2.getExits(), 0);
  assert.ok(h2.getHides() >= 1);

  var h3 = makeHarness({ data: [{ key: "minor", value: ["0"] }] });
  runTuner(h3.tz, h3.setTimer, h3.clearTimer);
  assert.strictEqual(h3.tunes.length, 0);
  assert.strictEqual(h3.launches.length, 0);
  assert.strictEqual(h3.getExits(), 0);
  assert.ok(h3.getHides() >= 1);
});

test("no-data launch hides again after 1 s and 3 s, unless a newer run started", function () {
  var h = makeHarness({ data: [] });
  runTuner(h.tz, h.setTimer, h.clearTimer);
  assert.strictEqual(h.getHides(), 1);
  assert.deepStrictEqual(h.timers.map(function (t) { return t.ms; }), [1000, 3000]);
  h.fireTimer(0);
  h.fireTimer(1);
  assert.strictEqual(h.getHides(), 3);
  assert.strictEqual(h.launches.length, 0);

  var h2 = makeHarness({ data: [] });
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  h2.setData([{ key: "major", value: ["6"] }]);
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  var hidesAfterSecondRun = h2.getHides();
  h2.fireTimer(0);
  h2.fireTimer(1);
  assert.strictEqual(h2.getHides(), hidesAfterSecondRun, "stale re-hide must not hide a channel run");
});

test("non-numeric major skips tune, launches Live TV once and hides after launch without exiting", function () {
  var h1 = makeHarness({
    data: [
      { key: "major", value: ["abc"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h1.tz, h1.setTimer, h1.clearTimer);
  assert.strictEqual(h1.tunes.length, 0);
  assert.strictEqual(h1.launches.length, 1);
  assert.strictEqual(h1.launches[0].appId, "org.tizen.tv-viewer");
  assertNoHideBefore(h1.events, "launch");
  assert.strictEqual(h1.getExits(), 0);
  assert.strictEqual(h1.getHides(), 1);

  var h2 = makeHarness({
    data: [
      { key: "major", value: ["12abc"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  assert.strictEqual(h2.tunes.length, 0);
  assert.strictEqual(h2.launches.length, 1);
  assertNoHideBefore(h2.events, "launch");
  assert.strictEqual(h2.getExits(), 0);
  assert.strictEqual(h2.getHides(), 1);
});

test("missing or malformed minor defaults to 0", function () {
  var h1 = makeHarness({
    data: [{ key: "major", value: ["6"] }]
  });
  runTuner(h1.tz, h1.setTimer, h1.clearTimer);
  assert.strictEqual(h1.tunes.length, 1);
  assert.deepStrictEqual(h1.tunes[0].arg, { major: 6, minor: 0 });
  assertNoHideBefore(h1.events, "tune");
  h1.tunes[0].cb.onsuccess();
  assert.strictEqual(h1.launches.length, 1);
  assert.strictEqual(h1.getExits(), 0);
  assert.strictEqual(h1.getHides(), 1);

  var h2 = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["bad"] }
    ]
  });
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  assert.strictEqual(h2.tunes.length, 1);
  assert.deepStrictEqual(h2.tunes[0].arg, { major: 6, minor: 0 });
  assertNoHideBefore(h2.events, "tune");
  h2.tunes[0].cb.onsuccess();
  assert.strictEqual(h2.launches.length, 1);
  assert.strictEqual(h2.getExits(), 0);
  assert.strictEqual(h2.getHides(), 1);
});

test("launch error callback or throw still hides once without exiting", function () {
  var h1 = makeHarness({
    data: [{ key: "major", value: ["6"] }],
    launchFails: true
  });
  runTuner(h1.tz, h1.setTimer, h1.clearTimer);
  assertNoHideBefore(h1.events, "tune");
  h1.tunes[0].cb.onsuccess();
  assert.strictEqual(h1.launches.length, 1);
  assert.strictEqual(h1.getExits(), 0);
  assert.strictEqual(h1.getHides(), 1);

  var h2 = makeHarness({
    data: [{ key: "major", value: ["6"] }],
    launchThrows: true
  });
  runTuner(h2.tz, h2.setTimer, h2.clearTimer);
  assertNoHideBefore(h2.events, "tune");
  h2.tunes[0].cb.onsuccess();
  assert.strictEqual(h2.launches.length, 1);
  assert.strictEqual(h2.getExits(), 0);
  assert.strictEqual(h2.getHides(), 1);
});

test("second run while first is pending cancels first and wins", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["0"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);
  assert.strictEqual(h.tunes.length, 1);
  assert.deepStrictEqual(h.tunes[0].arg, { major: 6, minor: 0 });
  assert.strictEqual(h.timers[0].active, true);
  assertNoHideBefore(h.events, "tune");

  h.setData([
    { key: "major", value: ["1"] },
    { key: "minor", value: ["65534"] }
  ]);
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.timers[0].active, false);
  assert.strictEqual(h.tunes.length, 2);
  assert.deepStrictEqual(h.tunes[1].arg, { major: 1, minor: 65534 });
  assert.deepStrictEqual(h.events, ["tune", "tune"]);

  // Late callback from first run must be ignored.
  h.tunes[0].cb.onsuccess();
  h.tunes[0].errCb(new Error("late"));
  assert.strictEqual(h.launches.length, 0);
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 0);

  // Second run succeeds and launches once.
  h.tunes[1].cb.onsuccess();
  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
  assert.deepStrictEqual(h.events, ["tune", "tune", "launch", "hide"]);
});

test("back-to-back run with same channel while pending is ignored", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["65534"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);
  runTuner(h.tz, h.setTimer, h.clearTimer);

  assert.strictEqual(h.tunes.length, 1);
  assert.strictEqual(h.timers.length, 1);
  assert.strictEqual(h.timers[0].active, true);
  assert.strictEqual(h.launches.length, 0);
  assert.strictEqual(h.getHides(), 0);
  assert.deepStrictEqual(h.events, ["tune"]);

  h.tunes[0].cb.onsuccess();

  assert.strictEqual(h.tunes.length, 1);
  assert.strictEqual(h.launches.length, 1);
  assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
  assert.strictEqual(h.getExits(), 0);
  assert.strictEqual(h.getHides(), 1);
  assert.deepStrictEqual(h.events, ["tune", "launch", "hide"]);
});

test("warm relaunch with same channel after launch runs again", function () {
  var h = makeHarness({
    data: [
      { key: "major", value: ["6"] },
      { key: "minor", value: ["65534"] }
    ]
  });
  runTuner(h.tz, h.setTimer, h.clearTimer);
  h.tunes[0].cb.onsuccess();

  runTuner(h.tz, h.setTimer, h.clearTimer);
  assert.strictEqual(h.tunes.length, 2);
  h.tunes[1].cb.onsuccess();
  assert.strictEqual(h.launches.length, 2);
  assert.strictEqual(h.getHides(), 2);
  assert.strictEqual(h.getExits(), 0);
});

test("out-of-range major skips tune, launches Live TV once and hides after launch without exiting", function () {
  ["0", "10000"].forEach(function (badMajor) {
    var h = makeHarness({
      data: [
        { key: "major", value: [badMajor] },
        { key: "minor", value: ["0"] }
      ]
    });
    runTuner(h.tz, h.setTimer, h.clearTimer);
    assert.strictEqual(h.tunes.length, 0, "major=" + badMajor + " must not tune");
    assert.strictEqual(h.launches.length, 1, "major=" + badMajor + " opens Live TV");
    assert.strictEqual(h.launches[0].appId, "org.tizen.tv-viewer");
    assertNoHideBefore(h.events, "launch");
    assert.strictEqual(h.getExits(), 0);
    assert.strictEqual(h.getHides(), 1);
  });
});

console.log("All " + passed + " tests passed.");
