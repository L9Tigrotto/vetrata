namespace CleanHome.Core.Models
{
    public sealed class UtilButtonItem
    {
        public string Key { get; }
        public string Label { get; }

        public UtilButtonItem(string key, string label)
        {
            Key = key;
            Label = label;
        }
    }

    public sealed class ControlMenuItem
    {
        public string Key { get; }
        public string Label { get; }
        public string DefaultSub { get; }
        public string IconResource { get; }

        public ControlMenuItem(string key, string label, string defaultSub, string iconResource)
        {
            Key = key;
            Label = label;
            DefaultSub = defaultSub ?? string.Empty;
            IconResource = iconResource ?? string.Empty;
        }
    }

    public enum NetworkKind
    {
        Unknown,
        Disconnected,
        WiFi,
        Ethernet
    }

    public sealed class NetworkSnapshot
    {
        public NetworkKind Kind { get; }
        public string WifiSsid { get; }
        public bool IsWifiConnected => Kind == NetworkKind.WiFi;

        public NetworkSnapshot(NetworkKind kind, string wifiSsid = "")
        {
            Kind = kind;
            WifiSsid = wifiSsid ?? string.Empty;
        }
    }

    public sealed class LaunchResult
    {
        public bool IsSuccess { get; }
        public string ErrorMessage { get; }

        private LaunchResult(bool isSuccess, string errorMessage)
        {
            IsSuccess = isSuccess;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static LaunchResult Ok() => new LaunchResult(true, string.Empty);
        public static LaunchResult Fail(string errorMessage) => new LaunchResult(false, errorMessage);
    }
}
