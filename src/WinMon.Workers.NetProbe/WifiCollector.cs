using System.Runtime.InteropServices;
using WinMon.Contracts.Ipc;

namespace WinMon.Workers.NetProbe;

internal static class WifiCollector
{
    private const int WLAN_INTF_OPCODE_CURRENT_CONNECTION = 7;

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_INTERFACE_INFO_LIST
    {
        public uint dwNumberOfItems;
        public uint dwIndex;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DOT11_SSID
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_ASSOCIATION_ATTRIBUTES
    {
        public DOT11_SSID dot11Ssid;
        public int dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public int dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint ulRxRate;
        public uint ulTxRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_SECURITY_ATTRIBUTES
    {
        public bool bSecurityEnabled;
        public bool bOneXEnabled;
        public int dot11AuthAlgorithm;
        public int dot11CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_ATTRIBUTES
    {
        public int isState;
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WLAN_ASSOCIATION_ATTRIBUTES wlanAssociationAttributes;
        public WLAN_SECURITY_ATTRIBUTES wlanSecurityAttributes;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(
        IntPtr hClientHandle, ref Guid pInterfaceGuid, int OpCode, IntPtr pReserved,
        out uint pdwDataSize, out IntPtr ppData, IntPtr pWlanOpcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    public static WifiStatusDto Sample()
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var client) != 0)
                return Disconnected();

            try
            {
                if (WlanEnumInterfaces(client, IntPtr.Zero, out var listPtr) != 0 || listPtr == IntPtr.Zero)
                    return Disconnected();

                try
                {
                    var header = Marshal.PtrToStructure<WLAN_INTERFACE_INFO_LIST>(listPtr);
                    var itemOffset = 8; // two uints
                    var itemSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();

                    for (var i = 0; i < header.dwNumberOfItems; i++)
                    {
                        var iface = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(listPtr + itemOffset + i * itemSize);
                        if (iface.isState != 1) // 1 = connected
                            continue;

                        var guid = iface.InterfaceGuid;
                        if (WlanQueryInterface(client, ref guid, WLAN_INTF_OPCODE_CURRENT_CONNECTION, IntPtr.Zero, out _, out var dataPtr, IntPtr.Zero) == 0 && dataPtr != IntPtr.Zero)
                        {
                            try
                            {
                                var conn = Marshal.PtrToStructure<WLAN_CONNECTION_ATTRIBUTES>(dataPtr);
                                var assoc = conn.wlanAssociationAttributes;
                                var ssidLen = (int)Math.Min(32, assoc.dot11Ssid.uSSIDLength);
                                var ssid = System.Text.Encoding.UTF8.GetString(assoc.dot11Ssid.ucSSID, 0, ssidLen);
                                var signal = (int)Math.Clamp(assoc.wlanSignalQuality, 0, 100);
                                var rssi = (signal / 2) - 100;
                                var phy = assoc.dot11PhyType switch
                                {
                                    7 => "802.11n (Wi-Fi 4)",
                                    8 => "802.11ac (Wi-Fi 5)",
                                    9 => "802.11ad",
                                    10 => "802.11ax (Wi-Fi 6)",
                                    _ => "802.11"
                                };
                                return new WifiStatusDto(
                                    true,
                                    ssid,
                                    signal,
                                    rssi,
                                    phy,
                                    (int)(assoc.ulRxRate / 1000),
                                    (int)(assoc.ulTxRate / 1000));
                            }
                            finally
                            {
                                WlanFreeMemory(dataPtr);
                            }
                        }
                    }
                }
                finally
                {
                    WlanFreeMemory(listPtr);
                }
            }
            finally
            {
                WlanCloseHandle(client, IntPtr.Zero);
            }
        }
        catch
        {
            // wlanapi unavailable (e.g. desktop without WLAN AutoConfig service)
        }

        return Disconnected();
    }

    private static WifiStatusDto Disconnected() => new(false, "未连接", 0, 0, "--", 0, 0);
}
