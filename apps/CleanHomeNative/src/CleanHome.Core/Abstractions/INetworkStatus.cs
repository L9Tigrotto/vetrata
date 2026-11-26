using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Models;

namespace CleanHome.Core.Abstractions
{
    public interface INetworkStatus
    {
        Task<NetworkSnapshot> ReadStatusAsync(CancellationToken ct = default);
    }
}
