namespace WinMon.UI.Services;

public static class FormatHelper
{
    public static string FormatBytes(ulong bytes)
    {
        if (bytes >= 1024UL * 1024 * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024 * 1024):F2} TB";
        if (bytes >= 1024UL * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):F1} GB";
        if (bytes >= 1024UL * 1024)
            return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024UL)
            return $"{bytes / 1024.0:F0} KB";
        return $"{bytes} B";
    }

    public static string FormatSpeed(ulong bytesPerSec)
    {
        if (bytesPerSec >= 1024UL * 1024 * 1024)
            return $"{bytesPerSec / (1024.0 * 1024 * 1024):F2} GB/s";
        if (bytesPerSec >= 1024UL * 1024)
            return $"{bytesPerSec / (1024.0 * 1024):F1} MB/s";
        if (bytesPerSec >= 1024UL)
            return $"{bytesPerSec / 1024.0:F0} KB/s";
        return $"{bytesPerSec} B/s";
    }

    public static string FormatMegabytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }
}
