#if SCREENSHOT
using System;
using System.IO;
using Tizen.NUI;

namespace CleanHome.Tizen.Diagnostics
{
    // Screenshot builds only (-p:Screenshot=true): saves the window to data/shot-NN.png every few seconds,
    // so README images can be taken while someone moves around the app. The video plane is not captured.
    internal sealed class ScreenshotRunner
    {
        private const uint IntervalMs = 6000;
        private const int MaxShots = 100;

        private readonly string _dataDir;
        private readonly Timer _timer;
        private Capture _capture;
        private int _count;

        public ScreenshotRunner(string dataDir)
        {
            _dataDir = dataDir;
            _timer = new Timer(IntervalMs);
            _timer.Tick += (s, e) => Shoot();
            _timer.Start();
            Log("start " + dataDir);
        }

        private bool Shoot()
        {
            if (_count >= MaxShots) return false;
            _count++;
            var path = System.IO.Path.Combine(_dataDir, "shot-" + _count.ToString("00") + ".png");
            try
            {
                _capture?.Dispose();
                _capture = new Capture();
                _capture.Finished += (s, e) => Log("finished " + path + " ok=" + e.Success);
                _capture.Start(Window.Instance.GetDefaultLayer(), new Size(1920f, 1080f), path);
                Log("started " + path);
            }
            catch (Exception ex)
            {
                Log("failed " + path + " " + ex.GetType().Name + ": " + ex.Message);
            }
            return _count < MaxShots;
        }

        private void Log(string line)
        {
            try { File.AppendAllText(System.IO.Path.Combine(_dataDir, "shots.log"), DateTime.Now.ToString("HH:mm:ss ") + line + "\n"); } catch { }
        }
    }
}
#endif
