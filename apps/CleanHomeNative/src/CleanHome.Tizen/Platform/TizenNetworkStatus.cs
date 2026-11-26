using System;
using System.Threading;
using System.Threading.Tasks;
using CleanHome.Core.Abstractions;
using CleanHome.Core.Models;
using Tizen.Network.Connection;
using Tizen.Network.WiFi;

namespace CleanHome.Tizen.Platform
{
    public sealed class TizenNetworkStatus : INetworkStatus
    {
        public Task<NetworkSnapshot> ReadStatusAsync(CancellationToken ct = default)
        {
            return Task.Run(() => ReadStatusSync(ct), ct);
        }

        private static NetworkSnapshot ReadStatusSync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var current = ConnectionManager.CurrentConnection;
                if (current == null || current.State != ConnectionState.Connected)
                {
                    return new NetworkSnapshot(NetworkKind.Disconnected, string.Empty);
                }

                if (current.Type == ConnectionType.WiFi)
                {
                    var ssid = TryReadWifiSsid();
                    return new NetworkSnapshot(NetworkKind.WiFi, ssid);
                }

                if (current.Type == ConnectionType.Ethernet)
                {
                    return new NetworkSnapshot(NetworkKind.Ethernet, string.Empty);
                }

                if (current.Type == ConnectionType.Disconnected)
                {
                    return new NetworkSnapshot(NetworkKind.Disconnected, string.Empty);
                }

                return new NetworkSnapshot(NetworkKind.Unknown, string.Empty);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return new NetworkSnapshot(NetworkKind.Unknown, string.Empty);
            }
        }

        private static string TryReadWifiSsid()
        {
            try
            {
                // VERIFY: Tizen.NET.API8 WiFiManager.ConnectionState and GetConnectedAP().NetworkInformation.Essid
                if (!WiFiManager.IsActive || WiFiManager.ConnectionState != WiFiConnectionState.Connected)
                {
                    return string.Empty;
                }

                using (var ap = WiFiManager.GetConnectedAP())
                {
                    var essid = ap?.NetworkInformation?.Essid;
                    return string.IsNullOrWhiteSpace(essid) ? string.Empty : essid.Trim();
                }
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
