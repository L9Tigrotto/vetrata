using System;
using System.Collections.Generic;
using CleanHome.Core.Models;

namespace CleanHome.Core.Logic
{
    public static class ChannelListPager
    {
        public static int SavedIndex(IReadOnlyList<ChannelEntry> saved, ChannelEntry target)
        {
            if (saved == null || target == null) return -1;
            for (var i = 0; i < saved.Count; i++)
            {
                if (saved[i] != null && saved[i].SameAs(target)) return i;
            }
            return -1;
        }

        public static List<ChannelEntry> SeedFromList(IReadOnlyList<ChannelEntry> allChannels)
        {
            var result = new List<ChannelEntry>();
            if (allChannels == null || allChannels.Count == 0) return result;
            var count = Math.Min(AppConstants.ChannelSeedCount, allChannels.Count);
            for (var i = 0; i < count; i++)
            {
                if (allChannels[i] != null) result.Add(allChannels[i]);
            }
            return result;
        }

        public static ToggleChannelOutcome ToggleChannel(List<ChannelEntry> saved, ChannelEntry channel)
        {
            if (saved == null || channel == null) return ToggleChannelOutcome.Invalid;
            var index = SavedIndex(saved, channel);
            if (index >= 0)
            {
                saved.RemoveAt(index);
                return ToggleChannelOutcome.Removed;
            }
            if (saved.Count >= AppConstants.MaxChannels)
            {
                return ToggleChannelOutcome.AtCapacity;
            }
            saved.Add(channel);
            return ToggleChannelOutcome.Added;
        }

        public static int Move(int currentIndex, int totalCount, ChannelMoveDirection direction)
        {
            if (totalCount <= 0) return 0;
            var idx = Math.Max(0, Math.Min(currentIndex, totalCount - 1));
            switch (direction)
            {
                case ChannelMoveDirection.Left:
                    idx = idx - 1;
                    break;
                case ChannelMoveDirection.Right:
                    idx = idx + 1;
                    break;
                case ChannelMoveDirection.Up:
                    if (idx >= AppConstants.ChannelCols) idx = idx - AppConstants.ChannelCols;
                    break;
                case ChannelMoveDirection.Down:
                    idx = Math.Min(totalCount - 1, idx + AppConstants.ChannelCols);
                    break;
                case ChannelMoveDirection.PageNext:
                    idx = idx + AppConstants.ChannelPageSize;
                    break;
                case ChannelMoveDirection.PagePrev:
                    idx = idx - AppConstants.ChannelPageSize;
                    break;
            }
            return Math.Max(0, Math.Min(totalCount - 1, idx));
        }

        public static ChannelPageSlice GetPageSlice(IReadOnlyList<ChannelEntry> allChannels, int selectedIndex)
        {
            var total = allChannels != null ? allChannels.Count : 0;
            if (total == 0)
            {
                return new ChannelPageSlice(0, 1, 1, 0, new List<ChannelEntry>());
            }

            var pageSize = AppConstants.ChannelPageSize;
            var clamped = Math.Max(0, Math.Min(selectedIndex, total - 1));
            var start = (clamped / pageSize) * pageSize;
            var pageNumber = (start / pageSize) + 1;
            var totalPages = (total + pageSize - 1) / pageSize;
            var take = Math.Min(pageSize, total - start);

            var items = new List<ChannelEntry>(take);
            for (var i = 0; i < take; i++)
            {
                items.Add(allChannels[start + i]);
            }
            return new ChannelPageSlice(start, pageNumber, totalPages, clamped - start, items);
        }
    }
}
