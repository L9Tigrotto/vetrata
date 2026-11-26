using System.Collections.Generic;

namespace CleanHome.Core.Logic
{
    public static class AppConstants
    {
        public const string SelfAppId = "tvunlock02.CleanHomeNui";
        public const string LegacyWebAppId = "tvunlock02.Launcher";
        public const string TunerAppId = "chtuner001.Tuner";
        public const string SettingsApp = "com.samsung.tv.coba.setting";
        public const string SettingsLaunchTarget = "org.tizen.menu";
        public const string SamsungHome = "com.samsung.tv.csfs";
        public const string NetworkSettings = "org.tizen.NetworkSetting-Tizen";
        public const string LiveTvApp = "com.samsung.tv.coba.livetv";
        public const string LiveTvLaunchTarget = "org.tizen.tv-viewer";
        public const string AmbientApp = "org.tizen.ambientapp";

        public static readonly IReadOnlyList<string> StoreCandidateIds = new[]
        {
            "com.samsung.tv.store",
            "com.samsung.tv.coba.apps",
            "org.volt.apps"
        };

        public const int MaxDock = 9;
        public const int MaxChannels = 8;
        public const int ChannelSeedCount = 7;
        public const int ChannelCols = 5;
        public const int ChannelRows = 6;
        public const int ChannelPageSize = ChannelCols * ChannelRows;
        public const int GridRows = 4;
        public const int GridRowsAbove = 2;
        public const int WallCols = 6;

        public const int HoldMs = 600;
        public const int DockIdleMs = 10000;
        public const long AppsCacheMaxAgeMs = 7L * 24 * 60 * 60 * 1000;
        public const int AppsRescanDebounceMs = 3000;
        public const int AppsRescanIdleMs = 20000;

        public const int SlideIntervalMs = 10 * 60 * 1000;
        public const int SlidePages = 3;
        public const int SlidePerPage = 30;
        public const int SlideMinLikes = 10;
        public const int SlideMinBatch = 8;
        public const int SlideRetryBackoffMs = 15 * 60 * 1000;
        public const int SlideRequestTimeoutMs = 10000;
        public const int SlideMaxConsecutiveFails = 3;
        public const long SeenWindowMs = 7L * 24 * 60 * 60 * 1000;
        public const int ResumeMinSlideDelayMs = 4000;
        public const int FamilyCarouselIntervalMs = 45000;
        public const int BridgeTimeoutMs = 1500;

        public const string StoreFileName = "store.v2.json";
        public const string AppsCacheFileName = "apps.v1.json";
        public const string SeenHistoryFileName = "seen.v1.json";
        public const string PerfLogFileName = "perf.log";
    }
}
