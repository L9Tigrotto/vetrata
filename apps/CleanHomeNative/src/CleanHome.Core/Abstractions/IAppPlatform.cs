using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Models;

namespace CleanHome.Core.Abstractions
{
    public interface IAppPlatform
    {
        event EventHandler PackageChanged;

        Task<IReadOnlyList<RawAppInfo>> GetInstalledApplicationsAsync(CancellationToken ct = default);
        string GetSystemIconPath(string appId);
        LaunchResult LaunchApp(string appId);
        LaunchResult LaunchStore();
        LaunchResult LaunchTuner(int major, int minor);
    }
}
