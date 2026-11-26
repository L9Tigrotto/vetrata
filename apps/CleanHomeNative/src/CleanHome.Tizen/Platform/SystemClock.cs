using System;
using CleanHome.Core.Abstractions;

namespace CleanHome.Tizen.Platform
{
    public sealed class SystemClock : IClock
    {
        public DateTime Now => DateTime.Now;
        public long UtcNowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
