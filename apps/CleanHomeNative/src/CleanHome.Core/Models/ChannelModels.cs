using System;
using System.Collections.Generic;

namespace CleanHome.Core.Models
{
    public sealed class ChannelEntry
    {
        public int Major { get; }
        public int Minor { get; }
        public string Name { get; }

        public ChannelEntry(int major, int minor, string name)
        {
            Major = major;
            Minor = minor;
            Name = name ?? string.Empty;
        }

        public bool SameAs(ChannelEntry other)
        {
            if (other == null) return false;
            return Major == other.Major &&
                   Minor == other.Minor &&
                   string.Equals(Name, other.Name, StringComparison.Ordinal);
        }
    }

    public enum ChannelMoveDirection
    {
        Left,
        Right,
        Up,
        Down,
        PageNext,
        PagePrev
    }

    public enum ToggleChannelOutcome
    {
        Invalid,
        Added,
        Removed,
        AtCapacity
    }

    public sealed class ChannelPageSlice
    {
        public int StartIndex { get; }
        public int PageNumber { get; }
        public int TotalPages { get; }
        public int FocusedOffset { get; }
        public IReadOnlyList<ChannelEntry> Items { get; }

        public ChannelPageSlice(int startIndex, int pageNumber, int totalPages, int focusedOffset, IReadOnlyList<ChannelEntry> items)
        {
            StartIndex = startIndex;
            PageNumber = pageNumber;
            TotalPages = totalPages;
            FocusedOffset = focusedOffset;
            Items = items;
        }
    }

    public sealed class ChannelBridgeResult<T>
    {
        public bool IsSuccess { get; }
        public bool IsUnreachable { get; }
        public T Value { get; }
        public string ErrorMessage { get; }

        private ChannelBridgeResult(bool isSuccess, bool isUnreachable, T value, string errorMessage)
        {
            IsSuccess = isSuccess;
            IsUnreachable = isUnreachable;
            Value = value;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static ChannelBridgeResult<T> Ok(T value) => new ChannelBridgeResult<T>(true, false, value, string.Empty);
        public static ChannelBridgeResult<T> Unreachable(string error) => new ChannelBridgeResult<T>(false, true, default(T), error);
        public static ChannelBridgeResult<T> Fail(string error) => new ChannelBridgeResult<T>(false, false, default(T), error);
    }
}
