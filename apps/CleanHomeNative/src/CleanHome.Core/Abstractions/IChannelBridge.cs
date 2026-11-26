using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Models;

namespace CleanHome.Core.Abstractions
{
    public interface IChannelBridge
    {
        Task<ChannelBridgeResult<IReadOnlyList<ChannelEntry>>> GetChannelsAsync(CancellationToken ct = default);
        Task<ChannelBridgeResult<bool>> TuneAsync(int major, int minor, CancellationToken ct = default);
    }
}
