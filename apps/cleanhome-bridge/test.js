// Self-test for the cleanhome-bridge Vetro Shard: node apps/cleanhome-bridge/test.js
// Plain Node (no packages) with a fake ctx (config + execute).
"use strict";
var assert = require("assert");
var EventEmitter = require("events").EventEmitter;
var factory = require("./index.js");
var JSON_HEADERS = { "content-type": "application/json; charset=utf-8" };

function makeHarness(execImpl, opts) {
  opts = opts || {};
  var stored = {};
  var setCalls = 0;
  var commands = [];
  var ctx = {
    id: "cleanhome-bridge",
    dir: __dirname,
    readUptime: opts.readUptime || function () { return 1000; },
    bodyTimeoutMs: opts.bodyTimeoutMs,
    config: {
      get: function () { return JSON.parse(JSON.stringify(stored)); },
      set: function (obj) { setCalls++; stored = JSON.parse(JSON.stringify(obj)); }
    },
    execute: function (cmd, timeoutMs) {
      commands.push({ cmd: cmd, timeoutMs: timeoutMs });
      if (execImpl) return execImpl(cmd, timeoutMs, commands.length);
      return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
    }
  };
  var shard = factory(ctx);
  if (shard.start) shard.start();
  return {
    shard: shard,
    commands: commands,
    getSetCalls: function () { return setCalls; },
    getStored: function () { return stored; }
  };
}

function send(shard, method, sub, chunks, headers) {
  return new Promise(function (resolve) {
    var req = new EventEmitter();
    var destroyed = false;
    function markDestroy() { destroyed = true; }
    req.method = method;
    req.headers = headers || {};
    req.destroy = markDestroy;
    req.pause = function () {};
    req.socket = { destroy: markDestroy };
    req.connection = req.socket;

    var resHeaders = {};
    var bodyParts = [];
    var ended = false;
    var finishers = [];
    var res = {
      on: function (ev, fn) { if (ev === "finish") finishers.push(fn); },
      statusCode: 200,
      writeHead: function (code, h) {
        this.statusCode = code;
        if (h) Object.keys(h).forEach(function (k) { resHeaders[k.toLowerCase()] = h[k]; });
      },
      setHeader: function (k, v) { resHeaders[k.toLowerCase()] = v; },
      getHeader: function (k) { return resHeaders[k.toLowerCase()]; },
      write: function (chunk) { if (chunk) bodyParts.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(String(chunk))); },
      end: function (chunk) {
        if (ended) return;
        ended = true;
        if (chunk) bodyParts.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(String(chunk)));
        var status = this.statusCode;
        // Node emits 'finish' once the reply is flushed, after end() returns, so handlers added right after end() still run.
        process.nextTick(function () {
          finishers.forEach(function (fn) { fn(); });
          var text = Buffer.concat(bodyParts).toString("utf8");
          var json = null;
          try { json = JSON.parse(text); } catch (e) {}
          resolve({ handled: true, status: status, text: text, json: json, destroyed: destroyed });
        });
      }
    };

    var ret = shard.route(req, res, sub);
    if (ret === false) {
      resolve({ handled: false, status: 0, text: "", json: null, destroyed: destroyed });
      return;
    }

    process.nextTick(function () {
      var list = Array.isArray(chunks) ? chunks : (chunks !== undefined ? [chunks] : []);
      for (var i = 0; i < list.length; i++) {
        if (destroyed || ended) break;
        req.emit("data", Buffer.isBuffer(list[i]) ? list[i] : Buffer.from(String(list[i])));
      }
      if (!destroyed && !ended) req.emit("end");
    });
  });
}

// Reports the tuner as hidden (AUL status 4) once it has been launched.
function withTunerHidden(impl) {
  var tunerLaunched = false;
  return function (cmd, t) {
    if (cmd === "/usr/bin/app_launcher -s chtuner001.Tuner") tunerLaunched = true;
    var p = impl(cmd, t);
    if (!tunerLaunched || cmd.indexOf("aul_test") < 0) return p;
    return p.then(function (r) {
      return { exit_code: r.exit_code, timed_out: r.timed_out, stdout: r.stdout + "pid: 30 appid: chtuner001.Tuner status: 4\n" };
    });
  };
}

function waitFor(predicate, timeoutMs) {
  var start = Date.now();
  return new Promise(function (resolve) {
    function poll() {
      if (predicate() || Date.now() - start >= timeoutMs) { resolve(); return; }
      setTimeout(poll, 30);
    }
    poll();
  });
}

function run() {
  return Promise.resolve()
    // 1. Unknown routes and disallowed methods
    .then(function () {
      var h = makeHarness();
      return Promise.all([
        send(h.shard, "GET", "unknown"),
        send(h.shard, "GET", "../etc/passwd"),
        send(h.shard, "DELETE", "channels"),
        send(h.shard, "PUT", "channels"),
        send(h.shard, "GET", "tune"),
        send(h.shard, "DELETE", "tune")
      ]).then(function (rs) {
        assert.ok(rs[0].handled === false || rs[0].status === 404, "unknown route rejected");
        assert.ok(rs[1].handled === false || rs[1].status === 404, "path traversal route rejected");
        [2, 3, 4, 5].forEach(function (i) {
          assert.ok(rs[i].status === 405 || rs[i].status === 400 || rs[i].status === 404, "method rejected #" + i);
        });
        assert.strictEqual(h.commands.length, 0, "no exec on bad routes/methods");
        assert.strictEqual(h.getSetCalls(), 0, "no config write on bad routes/methods");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 2. Valid POST channels -> stored via ctx.config.set (never shell), read back via GET channels
    .then(function () {
      var h = makeHarness();
      var payload = JSON.stringify({
        channels: [
          { major: 1, minor: 65534, name: "Rai 1" },
          { major: 5, minor: 0, name: "Canale 5 HD" }
        ]
      });
      return send(h.shard, "POST", "channels", payload).then(function (r) {
        assert.strictEqual(r.status, 200, "valid channels accepted");
        assert.strictEqual(h.getSetCalls(), 1, "saved via ctx.config.set");
        assert.strictEqual(h.commands.length, 0, "channels never touch shell");
        return send(h.shard, "GET", "channels");
      }).then(function (r) {
        assert.strictEqual(r.status, 200, "GET channels returns 200");
        assert.ok(r.json && Array.isArray(r.json.channels) && r.json.channels.length === 2, "2 channels returned");
        assert.strictEqual(r.json.channels[0].major, 1);
        assert.strictEqual(r.json.channels[0].name, "Rai 1");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 3. Rejects bad channel fields
    .then(function () {
      var h = makeHarness();
      var tooMany = [];
      for (var i = 1; i <= 1001; i++) tooMany.push({ major: (i % 9999) + 1, minor: 0, name: "Ch" + i });
      var badBodies = [
        "not json",
        JSON.stringify({}),
        JSON.stringify({ channels: [{ major: 0, minor: 0, name: "Zero" }] }),
        JSON.stringify({ channels: [{ major: 10000, minor: 0, name: "FiveDigits" }] }),
        JSON.stringify({ channels: [{ major: "1; id", minor: 0, name: "Inject" }] }),
        JSON.stringify({ channels: [{ major: 1, minor: -1, name: "NegMinor" }] }),
        JSON.stringify({ channels: [{ major: 1, minor: 0, name: "" }] }),
        JSON.stringify({ channels: [{ major: 1, minor: 0, name: "Bad\x00Null" }] }),
        JSON.stringify({ channels: [{ major: 1, minor: 0, name: 42 }] }),
        JSON.stringify({ channels: tooMany })
      ];
      return badBodies.reduce(function (p, body, idx) {
        return p.then(function () {
          return send(h.shard, "POST", "channels", body).then(function (r) {
            assert.strictEqual(r.status, 400, "bad channels body #" + idx + " rejected with 400 (got " + r.status + ")");
          });
        });
      }, Promise.resolve()).then(function () {
        assert.strictEqual(h.getSetCalls(), 0, "bad channel payloads never persisted");
        assert.strictEqual(h.commands.length, 0, "bad channel payloads never call execute");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 3b. Long names are cut to 64 chars (as the web export does); a bad entry is skipped, the rest kept
    .then(function () {
      var h = makeHarness();
      var body = JSON.stringify({ channels: [
        { major: 1, minor: 0, name: new Array(70).join("A") },
        { major: 0, minor: 0, name: "Zero" },
        { major: 2, minor: 0, name: "Rai 2" }
      ] });
      return send(h.shard, "POST", "channels", body).then(function (r) {
        assert.strictEqual(r.status, 200, "mixed list accepted");
        assert.strictEqual(r.json.count, 2, "valid entries kept");
        assert.strictEqual(r.json.skipped, 1, "bad entry skipped");
        assert.strictEqual(h.getStored().channels[0].name.length, 64, "long name cut to 64");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 4. Rejects oversized bodies (> 128 KB) with 413 and closes the socket
    .then(function () {
      var h = makeHarness();
      var chunk = Buffer.alloc(40000, 0x61); // 40 KB * 4 = 160 KB > 128 KB
      return send(h.shard, "POST", "channels", [chunk, chunk, chunk, chunk]).then(function (r) {
        assert.strictEqual(r.status, 413, "oversized body returns 413 (got " + r.status + ")");
        assert.strictEqual(r.destroyed, true, "oversized body closes request socket");
        assert.strictEqual(h.getSetCalls(), 0, "oversized body never saved");
        assert.strictEqual(h.commands.length, 0, "oversized body never runs exec");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 5. POST tune rejects bad numbers and never puts request text into shell commands
    .then(function () {
      var h = makeHarness(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 42 appid: org.tizen.tv-viewer status: 2\n" });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      });

      return Promise.all([
        send(h.shard, "POST", "tune", JSON.stringify({ major: "5; touch /tmp/pwn", minor: 0 }), JSON_HEADERS),
        send(h.shard, "POST", "tune", JSON.stringify({ major: 0, minor: 0 }), JSON_HEADERS),
        send(h.shard, "POST", "tune", JSON.stringify({ major: 10000, minor: 0 }), JSON_HEADERS),
        send(h.shard, "POST", "tune", JSON.stringify({ major: 5, minor: -1 }), JSON_HEADERS),
        send(h.shard, "POST", "tune", JSON.stringify({ major: 5, minor: "0; id" }), JSON_HEADERS),
        send(h.shard, "POST", "tune", JSON.stringify({ major: 5, minor: 70000 }), JSON_HEADERS),
        send(h.shard, "POST", "tune", "bad json", JSON_HEADERS)
      ]).then(function (rs) {
        rs.forEach(function (r, idx) {
          assert.strictEqual(r.status, 400, "bad tune #" + idx + " returns 400");
        });
        assert.strictEqual(h.commands.length, 0, "no exec on bad tune");

        // Valid tune carrying hostile extra fields must only issue constant-template commands.
        var body = JSON.stringify({ major: 501, minor: 0, name: "$(rm -rf /)", extra: "; id" });
        return send(h.shard, "POST", "tune", body, JSON_HEADERS);
      }).then(function (r) {
        assert.ok(r.status === 200 || r.status === 202, "valid tune accepted (got " + r.status + ")");
        return waitFor(function () {
          return h.commands.some(function (c) { return c.cmd.indexOf("input_keyevent Return") >= 0; });
        }, 2500);
      }).then(function () {
        var allowed = [
          /^\/usr\/bin\/app_launcher -s org\.tizen\.tv-viewer$/,
          /^aul_test getallappstatus(?:\s+2>&1)?$/,
          /^\/usr\/bin\/input_keyevent (?:[0-9]|Return)$/
        ];
        assert.ok(h.commands.length >= 6, "launch + poll + 3 digits + Return executed");
        h.commands.forEach(function (entry) {
          var ok = allowed.some(function (re) { return re.test(entry.cmd); });
          assert.ok(ok, "command matches strict template: " + entry.cmd);
          assert.strictEqual(entry.cmd.indexOf("rm"), -1, "request text never in command");
          assert.strictEqual(entry.cmd.indexOf("$("), -1, "subshell never in command");
        });
        var keys = h.commands
          .map(function (c) { var m = /^\/usr\/bin\/input_keyevent (\S+)$/.exec(c.cmd); return m ? m[1] : null; })
          .filter(Boolean);
        assert.deepStrictEqual(keys, ["5", "0", "1", "Return"], "digits and Return injected in order");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 6. POST tune stops immediately when execute reports a non-zero exit code
    .then(function () {
      var h = makeHarness(function (cmd) {
        if (cmd.indexOf("app_launcher") >= 0) {
          return Promise.resolve({ exit_code: 1, timed_out: false, stdout: "failed" });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      });

      return send(h.shard, "POST", "tune", JSON.stringify({ major: 12, minor: 0 }), JSON_HEADERS)
        .then(function () { return waitFor(function () { return false; }, 350); })
        .then(function () {
          var keyInjects = h.commands.filter(function (c) { return c.cmd.indexOf("input_keyevent") >= 0; });
          assert.strictEqual(keyInjects.length, 0, "tune stops after non-zero launch exit_code");
          if (h.shard.stop) h.shard.stop();
        });
    })

    // 7. POST tune stops key sequence if an input_keyevent returns non-zero exit_code
    .then(function () {
      var h = makeHarness(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 42 appid: org.tizen.tv-viewer status: 2\n" });
        }
        if (cmd.indexOf("input_keyevent 5") >= 0) {
          return Promise.resolve({ exit_code: 1, timed_out: false, stdout: "key error" });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      });

      return send(h.shard, "POST", "tune", JSON.stringify({ major: 501, minor: 0 }), JSON_HEADERS)
        .then(function () { return waitFor(function () { return false; }, 800); })
        .then(function () {
          var keys = h.commands
            .map(function (c) { var m = /^\/usr\/bin\/input_keyevent (\S+)$/.exec(c.cmd); return m ? m[1] : null; })
            .filter(Boolean);
          assert.deepStrictEqual(keys, ["5"], "tune aborts remaining digits and Return after non-zero key exit_code");
          if (h.shard.stop) h.shard.stop();
        });
    })

    // 8. Preload skips when uptime >= 600 s or unreadable
    .then(function () {
      var h1 = makeHarness(null, { readUptime: function () { return 600; } });
      var h2 = makeHarness(null, { readUptime: function () { return null; } });
      return waitFor(function () {
        return h1.shard.status().preload === "skipped_uptime" && h2.shard.status().preload === "skipped_uptime";
      }, 500).then(function () {
        assert.strictEqual(h1.shard.status().preload, "skipped_uptime", "uptime 600 skips preload");
        assert.strictEqual(h2.shard.status().preload, "skipped_uptime", "unreadable uptime skips preload");
        assert.strictEqual(h1.commands.length, 0, "no commands at uptime 600");
        assert.strictEqual(h2.commands.length, 0, "no commands on unreadable uptime");
        h1.shard.stop();
        h2.shard.stop();
      });
    })

    // 9. Preload launches nothing when both apps are already running
    .then(function () {
      var h = makeHarness(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 10 appid: tvunlock02.CleanHomeNui status: 2\npid: 11 appid: chtuner001.Tuner status: 4\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }, { readUptime: function () { return 120; } });

      return waitFor(function () { return h.shard.status().preload === "already_running"; }, 500).then(function () {
        assert.strictEqual(h.shard.status().preload, "already_running", "both apps running reported");
        assert.strictEqual(h.commands.length, 1, "only status poll ran");
        assert.strictEqual(h.commands[0].cmd, "aul_test getallappstatus 2>&1");
        h.shard.stop();
      });
    })

    // 10. Preload launches Clean Home first, waits for foreground (status 2/3), then launches tuner
    .then(function () {
      var statusCalls = 0;
      var homeLaunched = false;
      var h = makeHarness(withTunerHidden(function (cmd) {
        if (cmd === "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui") {
          homeLaunched = true;
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
        }
        if (cmd.indexOf("aul_test") >= 0) {
          statusCalls++;
          if (!homeLaunched) {
            return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 5 appid: com.samsung.tv.home status: 4\n" });
          }
          if (statusCalls === 2) {
            return Promise.resolve({
              exit_code: 0,
              timed_out: false,
              stdout: "pid: 5 appid: com.samsung.tv.home status: 4\npid: 20 appid: tvunlock02.CleanHomeNui status: 4\n"
            });
          }
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 5 appid: com.samsung.tv.home status: 4\npid: 20 appid: tvunlock02.CleanHomeNui status: 2\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }), { readUptime: function () { return 120; } });

      return waitFor(function () { return h.shard.status().preload === "done"; }, 2000).then(function () {
        assert.strictEqual(h.shard.status().preload, "done", "preload completes");
        var cmds = h.commands.map(function (c) { return c.cmd; });
        assert.deepStrictEqual(cmds, [
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui",
          "aul_test getallappstatus 2>&1",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s chtuner001.Tuner",
          "aul_test getallappstatus 2>&1"
        ], "Clean Home launched first, tuner launched only after Clean Home reaches foreground");
        h.shard.stop();
      });
    })

    // 11. Preload retries when root agent is not ready yet, then succeeds
    .then(function () {
      var attempts = 0;
      var homeLaunched = false;
      var h = makeHarness(withTunerHidden(function (cmd) {
        if (cmd === "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui") {
          homeLaunched = true;
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
        }
        if (cmd.indexOf("aul_test") >= 0) {
          attempts++;
          if (attempts === 1) {
            return Promise.resolve({ exit_code: 1, timed_out: false, stdout: "agent not ready" });
          }
          if (!homeLaunched) {
            return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 5 appid: com.samsung.tv.home status: 4\n" });
          }
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 20 appid: tvunlock02.CleanHomeNui status: 3\n" });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }), { readUptime: function () { return 180; } });

      return waitFor(function () { return h.shard.status().preload === "done"; }, 5000).then(function () {
        assert.strictEqual(h.shard.status().preload, "done", "preload succeeds after agent becomes ready");
        var cmds = h.commands.map(function (c) { return c.cmd; });
        assert.deepStrictEqual(cmds, [
          "aul_test getallappstatus 2>&1",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s chtuner001.Tuner",
          "aul_test getallappstatus 2>&1"
        ], "retried status poll before launching Clean Home and tuner");
        h.shard.stop();
      });
    })

    // 12. stop() mid-sequence cancels timers and issues no further command
    .then(function () {
      var homeLaunched = false;
      var h = makeHarness(function (cmd) {
        if (cmd === "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui") {
          homeLaunched = true;
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
        }
        if (cmd.indexOf("aul_test") >= 0) {
          if (!homeLaunched) {
            return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 5 appid: com.samsung.tv.home status: 4\n" });
          }
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 5 appid: com.samsung.tv.home status: 4\npid: 20 appid: tvunlock02.CleanHomeNui status: 4\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }, { readUptime: function () { return 120; } });

      return waitFor(function () { return h.commands.length >= 3; }, 1000).then(function () {
        assert.strictEqual(h.commands.length, 3, "reached foreground poll before stop");
        h.shard.stop();
        return waitFor(function () { return false; }, 700);
      }).then(function () {
        assert.strictEqual(h.commands.length, 3, "no further commands after stop()");
      });
    })

    // 13. Live TV on screen before the preload: back to Live TV once the tuner has hidden
    .then(function () {
      var h = makeHarness(withTunerHidden(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 5 appid: org.tizen.tv-viewer status: 3\npid: 20 appid: tvunlock02.CleanHomeNui status: 4\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }), { readUptime: function () { return 120; } });

      return waitFor(function () { return h.commands.length >= 4; }, 2000).then(function () {
        assert.strictEqual(h.shard.status().preload, "done");
        assert.deepStrictEqual(h.commands.map(function (c) { return c.cmd; }), [
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s chtuner001.Tuner",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s org.tizen.tv-viewer"
        ], "Clean Home already running: tuner only, then Live TV again");
        h.shard.stop();
      });
    })

    // 14. Origin and Content-Type guards reject cross-origin/non-JSON abuse while keeping web launcher export working
    .then(function () {
      var h = makeHarness();
      var chBody = JSON.stringify({ channels: [{ major: 1, minor: 0, name: "Rai 1" }] });
      var tuneBody = JSON.stringify({ major: 1, minor: 0 });
      return Promise.all([
        send(h.shard, "GET", "channels", undefined, { origin: "http://evil.example" }),
        send(h.shard, "POST", "channels", chBody, { origin: "http://evil.example", "content-type": "text/plain" }),
        send(h.shard, "POST", "channels", chBody, { origin: "https://evil.example", "content-type": "application/json" }),
        send(h.shard, "POST", "tune", tuneBody, { origin: "http://evil.example", "content-type": "application/json" }),
        send(h.shard, "POST", "tune", tuneBody, { origin: "https://evil.example", "content-type": "application/json" }),
        send(h.shard, "POST", "tune", tuneBody, { origin: "file://", "content-type": "application/json" }),
        send(h.shard, "POST", "tune", tuneBody, { origin: "null", "content-type": "application/json" }),
        send(h.shard, "POST", "tune", tuneBody),
        send(h.shard, "POST", "tune", tuneBody, { "content-type": "text/plain; charset=utf-8" })
      ]).then(function (rs) {
        for (var i = 0; i < 7; i++) {
          assert.strictEqual(rs[i].status, 403, "origin rejected #" + i + " (got " + rs[i].status + ")");
        }
        assert.strictEqual(rs[7].status, 415, "tune without Content-Type rejected with 415");
        assert.strictEqual(rs[8].status, 415, "tune with text/plain rejected with 415");
        assert.strictEqual(h.getSetCalls(), 0, "rejected requests never write config");
        assert.strictEqual(h.commands.length, 0, "rejected requests never run commands");

        // Web launcher channel export sends text/plain with a file:// or null Origin.
        return send(h.shard, "POST", "channels", chBody, {
          origin: "file://",
          "content-type": "text/plain; charset=utf-8"
        });
      }).then(function (r) {
        assert.strictEqual(r.status, 200, "web launcher file:// export accepted");
        return send(h.shard, "POST", "channels", chBody, {
          origin: "null",
          "content-type": "text/plain; charset=utf-8"
        });
      }).then(function (r) {
        assert.strictEqual(r.status, 200, "web launcher null Origin export accepted");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 15. Body read timeout replies 408 and destroys the socket; aborted requests are ignored cleanly
    .then(function () {
      var h = makeHarness(null, { bodyTimeoutMs: 60 });
      var timedOut = new Promise(function (resolve) {
        var req = new EventEmitter();
        var destroyed = false;
        req.method = "POST";
        req.headers = {};
        req.destroy = function () { destroyed = true; };
        var finishers = [];
        var res = {
          statusCode: 200,
          on: function (ev, fn) { if (ev === "finish") finishers.push(fn); },
          writeHead: function (code) { this.statusCode = code; },
          end: function () {
            var code = this.statusCode;
            process.nextTick(function () {
              finishers.forEach(function (fn) { fn(); });
              resolve({ status: code, destroyed: destroyed });
            });
          }
        };
        h.shard.route(req, res, "channels");
        req.emit("data", Buffer.from('{"channels":'));
      });

      var abortedEnded = false;
      var abortedDestroyed = false;
      var req2 = new EventEmitter();
      req2.method = "POST";
      req2.headers = {};
      req2.destroy = function () { abortedDestroyed = true; };
      var res2 = {
        on: function () {},
        writeHead: function () { abortedEnded = true; },
        end: function () { abortedEnded = true; }
      };
      h.shard.route(req2, res2, "channels");
      req2.emit("data", Buffer.from('{"channels":'));
      req2.emit("aborted");
      req2.emit("data", Buffer.from('[{"major":1,"minor":0,"name":"Rai 1"}]}'));
      req2.emit("end");

      return timedOut.then(function (r) {
        assert.strictEqual(r.status, 408, "stalled body returns 408");
        assert.strictEqual(r.destroyed, true, "stalled body destroys socket");
        return waitFor(function () { return false; }, 100);
      }).then(function () {
        assert.strictEqual(abortedEnded, false, "aborted request writes no response");
        assert.strictEqual(abortedDestroyed, false, "aborted request timer cleared");
        assert.strictEqual(h.getSetCalls(), 0, "timed out and aborted requests never write config");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 16. POST tune rejects rapid repeat within 1 s with 429
    .then(function () {
      var h = makeHarness();
      var body = JSON.stringify({ major: 5, minor: 0 });
      return send(h.shard, "POST", "tune", body, JSON_HEADERS).then(function (r1) {
        assert.strictEqual(r1.status, 202, "first tune accepted");
        return send(h.shard, "POST", "tune", body, JSON_HEADERS);
      }).then(function (r2) {
        assert.strictEqual(r2.status, 429, "second tune within 1 s returns 429");
        var launches = h.commands.filter(function (c) { return c.cmd.indexOf("app_launcher") >= 0; });
        assert.strictEqual(launches.length, 1, "cooldown prevents spawning a second app_launcher");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 17. POST channels skips ctx.config.set when the validated list equals the stored list
    .then(function () {
      var h = makeHarness();
      var first = JSON.stringify({
        channels: [
          { major: 5, minor: 0, name: "Canale 5" },
          { major: 1, minor: 0, name: "Rai 1" }
        ]
      });
      var sameSorted = JSON.stringify({
        channels: [
          { major: 1, minor: 0, name: "Rai 1" },
          { major: 5, minor: 0, name: "Canale 5" }
        ]
      });
      var changed = JSON.stringify({
        channels: [
          { major: 1, minor: 0, name: "Rai 1 HD" },
          { major: 5, minor: 0, name: "Canale 5" }
        ]
      });
      var savedAt = 0;
      return send(h.shard, "POST", "channels", first).then(function (r) {
        assert.strictEqual(r.status, 200);
        assert.strictEqual(h.getSetCalls(), 1, "initial channel list written");
        savedAt = r.json.updatedAt;
        return send(h.shard, "POST", "channels", sameSorted);
      }).then(function (r) {
        assert.strictEqual(r.status, 200);
        assert.strictEqual(h.getSetCalls(), 1, "identical channel list skips ctx.config.set");
        assert.strictEqual(r.json.updatedAt, savedAt, "unchanged list keeps stored updatedAt");
        return send(h.shard, "POST", "channels", changed);
      }).then(function (r) {
        assert.strictEqual(r.status, 200);
        assert.strictEqual(h.getSetCalls(), 2, "changed channel list writes config");
        if (h.shard.stop) h.shard.stop();
      });
    })

    // 18. Preload skips with skipped_busy when another app (e.g. YouTube) is foreground, even if Clean Home is in background
    .then(function () {
      var h1 = makeHarness(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 50 appid: 9Ur5IzDKqV.TizenYouTube status: 2\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }, { readUptime: function () { return 120; } });

      var h2 = makeHarness(function (cmd) {
        if (cmd.indexOf("aul_test") >= 0) {
          return Promise.resolve({
            exit_code: 0,
            timed_out: false,
            stdout: "pid: 50 appid: 9Ur5IzDKqV.TizenYouTube status: 3\npid: 20 appid: tvunlock02.CleanHomeNui status: 4\n"
          });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }, { readUptime: function () { return 120; } });

      return waitFor(function () {
        return h1.shard.status().preload === "skipped_busy" && h2.shard.status().preload === "skipped_busy";
      }, 500).then(function () {
        assert.strictEqual(h1.shard.status().preload, "skipped_busy", "YouTube foreground skips preload");
        assert.strictEqual(h2.shard.status().preload, "skipped_busy", "YouTube foreground skips tuner launch when Home is background");
        assert.strictEqual(h1.commands.length, 1, "only status poll ran when YouTube foreground");
        assert.strictEqual(h2.commands.length, 1, "tuner not launched over YouTube");
        h1.shard.stop();
        h2.shard.stop();
      });
    })

    // 19. Live TV foreground keeps full preload sequence and returns to Live TV
    .then(function () {
      var homeLaunched = false;
      var h = makeHarness(withTunerHidden(function (cmd) {
        if (cmd === "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui") {
          homeLaunched = true;
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
        }
        if (cmd.indexOf("aul_test") >= 0) {
          if (!homeLaunched) {
            return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 5 appid: org.tizen.tv-viewer status: 2\n" });
          }
          return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "pid: 20 appid: tvunlock02.CleanHomeNui status: 2\n" });
        }
        return Promise.resolve({ exit_code: 0, timed_out: false, stdout: "" });
      }), { readUptime: function () { return 120; } });

      return waitFor(function () { return h.commands.length >= 6; }, 2000).then(function () {
        assert.strictEqual(h.shard.status().preload, "done");
        assert.deepStrictEqual(h.commands.map(function (c) { return c.cmd; }), [
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s tvunlock02.CleanHomeNui",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s chtuner001.Tuner",
          "aul_test getallappstatus 2>&1",
          "/usr/bin/app_launcher -s org.tizen.tv-viewer"
        ], "Live TV foreground runs full preload then returns to Live TV");
        h.shard.stop();
      });
    })

    .then(function () {
      console.log("cleanhome-bridge self-test: ok");
    });
}

run().catch(function (err) {
  console.error(err && err.stack ? err.stack : err);
  process.exit(1);
});
