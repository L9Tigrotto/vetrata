using System.Collections.Generic;

namespace CleanHome.Core.Models
{
    public sealed class StoreState
    {
        public List<string> Dock { get; set; } = new List<string>();
        public bool Seeded { get; set; }
        public string Theme { get; set; } = "obsidian";
        public string WallpaperId { get; set; } = "seasonal";
        public bool FamilyCarousel { get; set; }
        // Null until seeded from the channel bridge on first run.
        public List<ChannelEntry> Channels { get; set; }
    }
}
