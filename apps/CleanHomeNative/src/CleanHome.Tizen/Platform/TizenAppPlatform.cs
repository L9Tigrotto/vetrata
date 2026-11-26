using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using CleanHome.Tizen.Diagnostics;
using Tizen.Applications;

namespace CleanHome.Tizen.Platform
{
    public sealed class TizenAppPlatform : IAppPlatform, IDisposable
    {
        private readonly PerfLog _perf;
        private readonly ConcurrentDictionary<string, string> _iconCache =
            new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        private bool _eventsSubscribed;
        private bool _disposed;

        public event EventHandler PackageChanged;

        public TizenAppPlatform(PerfLog perf)
        {
            _perf = perf;
            SubscribePackageEvents();
        }

        public async Task<IReadOnlyList<RawAppInfo>> GetInstalledApplicationsAsync(CancellationToken ct = default)
        {
            _perf?.Mark("getAppsInfoStart");
            // Offload enumeration so the NUI main loop is never blocked by the ~4 s platform query.
            var list = await Task.Run(async () =>
            {
                ct.ThrowIfCancellationRequested();
                var installed = await ApplicationManager.GetInstalledApplicationsAsync().ConfigureAwait(false);
                var result = new List<RawAppInfo>();
                if (installed != null)
                {
                    foreach (var info in installed)
                    {
                        if (info == null) continue;
                        // ApplicationInfo wraps a native handle: free it now, not at finalization.
                        using (info)
                        {
                            // VERIFY: Confirm ApplicationInfo.IsNoDisplay property exists on Tizen.NET.API8 (8.0.0.15631).
                            result.Add(new RawAppInfo(
                                info.ApplicationId ?? string.Empty,
                                info.Label ?? string.Empty,
                                info.IconPath ?? string.Empty,
                                info.IsNoDisplay));
                        }
                    }
                }
                return result;
            }, ct).ConfigureAwait(false);

            _perf?.Mark("getAppsInfoDone", "count=" + list.Count);
            return list;
        }

        public string GetSystemIconPath(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return string.Empty;
            return _iconCache.GetOrAdd(appId, id =>
            {
                try
                {
                    using (var info = ApplicationManager.GetInstalledApplication(id))
                    {
                        return info != null ? (info.IconPath ?? string.Empty) : string.Empty;
                    }
                }
                catch
                {
                    return string.Empty;
                }
            });
        }

        public LaunchResult LaunchApp(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return LaunchResult.Fail("id vuoto");

            var targetId = appId;
            if (string.Equals(appId, AppConstants.SettingsApp, StringComparison.Ordinal))
            {
                targetId = AppConstants.SettingsLaunchTarget;
            }
            else if (string.Equals(appId, AppConstants.LiveTvApp, StringComparison.Ordinal))
            {
                targetId = AppConstants.LiveTvLaunchTarget;
            }

            try
            {
                var control = new AppControl { ApplicationId = targetId, Operation = AppControlOperations.Default };
                AppControl.SendLaunchRequest(control);
                return LaunchResult.Ok();
            }
            catch (Exception ex)
            {
                _perf?.Error("LaunchApp failed for " + targetId, ex);
                return LaunchResult.Fail(string.IsNullOrEmpty(ex.Message) ? "rifiutato" : ex.Message);
            }
        }

        public LaunchResult LaunchStore()
        {
            for (var i = 0; i < AppConstants.StoreCandidateIds.Count; i++)
            {
                var res = LaunchApp(AppConstants.StoreCandidateIds[i]);
                if (res.IsSuccess) return res;
            }
            return LaunchResult.Fail("App Store non trovato");
        }

        public LaunchResult LaunchTuner(int major, int minor)
        {
            try
            {
                var control = new AppControl
                {
                    ApplicationId = AppConstants.TunerAppId,
                    Operation = AppControlOperations.Default
                };
                control.ExtraData.Add("major", major.ToString(CultureInfo.InvariantCulture));
                control.ExtraData.Add("minor", minor.ToString(CultureInfo.InvariantCulture));
                AppControl.SendLaunchRequest(control);
                return LaunchResult.Ok();
            }
            catch (Exception ex)
            {
                _perf?.Error("LaunchTuner failed for " + AppConstants.TunerAppId, ex);
                return LaunchResult.Fail(string.IsNullOrEmpty(ex.Message) ? "rifiutato" : ex.Message);
            }
        }

        private void SubscribePackageEvents()
        {
            try
            {
                // VERIFY: Confirm PackageManager.*ProgressChanged event names and PackageEventState.Completed in Tizen.NET.API8.
                PackageManager.InstallProgressChanged += OnPackageProgressChanged;
                PackageManager.UpdateProgressChanged += OnPackageProgressChanged;
                PackageManager.UninstallProgressChanged += OnPackageProgressChanged;
                _eventsSubscribed = true;
            }
            catch (Exception ex)
            {
                _perf?.Error("PackageManager event subscription unavailable", ex);
            }
        }

        private void OnPackageProgressChanged(object sender, PackageManagerEventArgs e)
        {
            if (e != null && e.State == PackageEventState.Completed)
            {
                _iconCache.Clear();
                PackageChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_eventsSubscribed)
            {
                try
                {
                    PackageManager.InstallProgressChanged -= OnPackageProgressChanged;
                    PackageManager.UpdateProgressChanged -= OnPackageProgressChanged;
                    PackageManager.UninstallProgressChanged -= OnPackageProgressChanged;
                }
                catch
                {
                    // Ignore teardown errors.
                }
                _eventsSubscribed = false;
            }
        }
    }
}
