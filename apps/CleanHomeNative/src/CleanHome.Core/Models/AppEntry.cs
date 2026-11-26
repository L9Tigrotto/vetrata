namespace CleanHome.Core.Models
{
    public sealed class RawAppInfo
    {
        public string Id { get; }
        public string Name { get; }
        public string IconPath { get; }
        public bool IsNoDisplay { get; }

        public RawAppInfo(string id, string name, string iconPath, bool isNoDisplay = false)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            IconPath = iconPath ?? string.Empty;
            IsNoDisplay = isNoDisplay;
        }
    }

    public sealed class BrandInfo
    {
        public string Match { get; }
        public string IconResource { get; }
        public string Letter { get; }
        public string ColorHex { get; }
        public bool IsCard { get; }
        public bool IsDark { get; }

        public BrandInfo(string match, string iconResource, string letter, string colorHex, bool isCard = false, bool isDark = false)
        {
            Match = match;
            IconResource = iconResource;
            Letter = letter;
            ColorHex = colorHex;
            IsCard = isCard;
            IsDark = isDark;
        }
    }

    public sealed class AppEntry
    {
        public string Id { get; }
        public string Name { get; }
        public string IconPath { get; }

        public AppEntry(string id, string name, string iconPath = "")
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            IconPath = iconPath ?? string.Empty;
        }
    }
}
