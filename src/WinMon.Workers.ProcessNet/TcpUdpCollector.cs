using System.Net;
using System.Runtime.InteropServices;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.ProcessNet;

internal static class TcpUdpCollector
{
    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const int UDP_TABLE_OWNER_PID = 1;
    private const uint MIB_TCP_STATE_DELETE_TCB = 12;

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint dwState;
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwRemoteAddr;
        public uint dwRemotePort;
        public uint dwOwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_UDPROW_OWNER_PID
    {
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwOwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW
    {
        public uint dwState;
        public uint dwLocalAddr;
        public uint dwLocalPort;
        public uint dwRemoteAddr;
        public uint dwRemotePort;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved = 0);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedUdpTable(
        IntPtr pUdpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved = 0);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint SetTcpEntry(ref MIB_TCPROW pTcpRow);

    public static List<NetworkConnectionDto> Sample(IReadOnlyDictionary<int, string> pidNames)
    {
        var result = new List<NetworkConnectionDto>(256);
        CollectTcp(pidNames, result);
        CollectUdp(pidNames, result);
        return result;
    }

    public static bool CloseTcpConnection(string localIp, int localPort, string remoteIp, int remotePort, out string error)
    {
        error = string.Empty;
        if (!IPAddress.TryParse(localIp, out var lAddr) || !IPAddress.TryParse(remoteIp, out var rAddr))
        {
            error = "无效的 IP 地址";
            return false;
        }

        var row = new MIB_TCPROW
        {
            dwState = MIB_TCP_STATE_DELETE_TCB,
            dwLocalAddr = BitConverter.ToUInt32(lAddr.GetAddressBytes(), 0),
            dwLocalPort = (uint)IPAddress.HostToNetworkOrder((short)localPort) & 0xFFFF,
            dwRemoteAddr = BitConverter.ToUInt32(rAddr.GetAddressBytes(), 0),
            dwRemotePort = (uint)IPAddress.HostToNetworkOrder((short)remotePort) & 0xFFFF
        };

        var rc = SetTcpEntry(ref row);
        if (rc != 0)
        {
            error = $"SetTcpEntry 返回错误码 {rc}";
            return false;
        }
        return true;
    }

    private static void CollectTcp(IReadOnlyDictionary<int, string> pidNames, List<NetworkConnectionDto> list)
    {
        var size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_ALL);
        if (size <= 0) return;

        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_ALL) != 0)
                return;

            var count = Marshal.ReadInt32(buf);
            var rowPtr = buf + 4;
            var rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr + i * rowSize);
                var pid = (int)row.dwOwningPid;
                pidNames.TryGetValue(pid, out var pName);
                list.Add(new NetworkConnectionDto(
                    "TCP",
                    new IPAddress(row.dwLocalAddr).ToString(),
                    ToHostPort(row.dwLocalPort),
                    new IPAddress(row.dwRemoteAddr).ToString(),
                    ToHostPort(row.dwRemotePort),
                    MapTcpState(row.dwState),
                    pid,
                    pName ?? $"PID {pid}"));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static void CollectUdp(IReadOnlyDictionary<int, string> pidNames, List<NetworkConnectionDto> list)
    {
        var size = 0;
        _ = GetExtendedUdpTable(IntPtr.Zero, ref size, true, AF_INET, UDP_TABLE_OWNER_PID);
        if (size <= 0) return;

        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedUdpTable(buf, ref size, true, AF_INET, UDP_TABLE_OWNER_PID) != 0)
                return;

            var count = Marshal.ReadInt32(buf);
            var rowPtr = buf + 4;
            var rowSize = Marshal.SizeOf<MIB_UDPROW_OWNER_PID>();

            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MIB_UDPROW_OWNER_PID>(rowPtr + i * rowSize);
                var pid = (int)row.dwOwningPid;
                pidNames.TryGetValue(pid, out var pName);
                list.Add(new NetworkConnectionDto(
                    "UDP",
                    new IPAddress(row.dwLocalAddr).ToString(),
                    ToHostPort(row.dwLocalPort),
                    "*",
                    0,
                    "OPEN",
                    pid,
                    pName ?? $"PID {pid}"));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static int ToHostPort(uint raw)
        => (ushort)IPAddress.NetworkToHostOrder((short)(raw & 0xFFFF));

    private static string MapTcpState(uint state) => state switch
    {
        1 => "CLOSED",
        2 => "LISTEN",
        3 => "SYN_SENT",
        4 => "SYN_RCVD",
        5 => "ESTABLISHED",
        6 => "FIN_WAIT1",
        7 => "FIN_WAIT2",
        8 => "CLOSE_WAIT",
        9 => "CLOSING",
        10 => "LAST_ACK",
        11 => "TIME_WAIT",
        12 => "DELETE_TCB",
        _ => state.ToString()
    };
}
