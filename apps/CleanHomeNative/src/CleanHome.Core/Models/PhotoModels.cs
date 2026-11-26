using System.Collections.Generic;

namespace CleanHome.Core.Models
{
    public sealed class PhotoTheme
    {
        public string Id { get; }
        public IReadOnlyList<string> Queries { get; }
        public IReadOnlyList<string> FallbackResources { get; }

        public PhotoTheme(string id, IReadOnlyList<string> queries, IReadOnlyList<string> fallbackResources)
        {
            Id = id;
            Queries = queries;
            FallbackResources = fallbackResources;
        }
    }

    public sealed class UnsplashRawPhoto
    {
        public string Id { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Likes { get; set; }
        public string AssetType { get; set; }
        public bool HasSponsorship { get; set; }
        public string RawUrl { get; set; }
    }

    public sealed class SlidePhoto
    {
        public string Id { get; }
        public string Source { get; }
        public bool IsBundled { get; }

        public SlidePhoto(string id, string source, bool isBundled)
        {
            Id = id ?? string.Empty;
            Source = source ?? string.Empty;
            IsBundled = isBundled;
        }
    }

    public sealed class WallpaperEntry
    {
        public string Id { get; }
        public string Name { get; }
        public string FilePath { get; }
        public string ThumbPath { get; }
        public bool IsSlideshow { get; }
        public bool IsFamily { get; }
        public bool IsOff { get; }

        public WallpaperEntry(
            string id,
            string name,
            string filePath,
            string thumbPath,
            bool isSlideshow = false,
            bool isFamily = false,
            bool isOff = false)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            FilePath = filePath ?? string.Empty;
            ThumbPath = thumbPath ?? string.Empty;
            IsSlideshow = isSlideshow;
            IsFamily = isFamily;
            IsOff = isOff;
        }
    }
}
