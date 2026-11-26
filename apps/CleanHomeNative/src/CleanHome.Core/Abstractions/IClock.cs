using System;

namespace CleanHome.Core.Abstractions
{
    public interface IClock
    {
        DateTime Now { get; }
        long UtcNowMs { get; }
    }
}
