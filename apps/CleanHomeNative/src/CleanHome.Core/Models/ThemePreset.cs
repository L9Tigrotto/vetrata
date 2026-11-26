using System;
using System.Collections.Generic;

namespace CleanHome.Core.Models
{
    public sealed class ThemePreset
    {
        public string Id { get; }
        public string Name { get; }
        public bool IsAurora { get; }
        public int Columns { get; }

        public ThemePreset(string id, string name, bool isAurora, int columns)
        {
            Id = id;
            Name = name;
            IsAurora = isAurora;
            Columns = columns;
        }
    }

    public static class ThemePresets
    {
        public static readonly ThemePreset Obsidian = new ThemePreset("obsidian", "Obsidian", false, 5);
        public static readonly ThemePreset Aurora = new ThemePreset("aurora", "Aurora", true, 5);
        public static readonly ThemePreset SixColumns = new ThemePreset("six", "Sei colonne", false, 6);

        public static readonly IReadOnlyList<ThemePreset> All = new[]
        {
            Obsidian,
            Aurora,
            SixColumns
        };

        public static ThemePreset ForId(string id)
        {
            if (string.IsNullOrEmpty(id)) return Obsidian;
            for (var i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.Ordinal)) return All[i];
            }
            return Obsidian;
        }

        public static ThemePreset Next(string currentId)
        {
            var index = 0;
            for (var i = 0; i < All.Count; i++)
            {
                if (string.Equals(All[i].Id, currentId, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }
            return All[(index + 1) % All.Count];
        }
    }
}
