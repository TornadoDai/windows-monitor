using System.Net.NetworkInformation;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.CorePerf;

internal sealed class NetworkCollector
{
    private readonly Dictionary<string, (long Rx, long Tx)> _prev = new();
    private long _prevTimestampMs;

    public List<NetworkAdapterDto> Sample(ref CorePerfSnapshot snapshot, long nowMs)
    {
        var list = new List<NetworkAdapterDto>();
        ulong totalRxSec = 0;
        ulong totalTxSec = 0;
        ulong cumRx = 0;
        ulong cumTx = 0;

        var elapsedSec = _prevTimestampMs > 0 ? Math.Max(0.1, (nowMs - _prevTimestampMs) / 1000.0) : 0.0;

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            // Skip virtual pseudo-adapters with zero traffic if desired, keep physical/active
            var stats = nic.GetIPStatistics();
            var rx = Math.Max(0L, stats.BytesReceived);
            var tx = Math.Max(0L, stats.BytesSent);

            ulong rxRate = 0;
            ulong txRate = 0;
            if (_prev.TryGetValue(nic.Id, out var prev) && elapsedSec > 0)
            {
                if (rx >= prev.Rx)
                    rxRate = (ulong)((rx - prev.Rx) / elapsedSec);
                if (tx >= prev.Tx)
                    txRate = (ulong)((tx - prev.Tx) / elapsedSec);
            }

            _prev[nic.Id] = (rx, tx);

            totalRxSec += rxRate;
            totalTxSec += txRate;
            cumRx += (ulong)rx;
            cumTx += (ulong)tx;

            list.Add(new NetworkAdapterDto(
                nic.Name,
                nic.Description,
                nic.OperationalStatus.ToString(),
                nic.Speed > 0 ? (ulong)nic.Speed : 0UL,
                rxRate,
                txRate,
                (ulong)rx,
                (ulong)tx));
        }

        _prevTimestampMs = nowMs;
        snapshot.NetRxBytesPerSec = totalRxSec;
        snapshot.NetTxBytesPerSec = totalTxSec;
        snapshot.NetTotalRxBytes = cumRx;
        snapshot.NetTotalTxBytes = cumTx;

        return list;
    }
}
