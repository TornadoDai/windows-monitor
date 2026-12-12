using LibreHardwareMonitor.Hardware;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Runtime;

namespace WinMon.Workers.Hardware;

internal sealed class UpdateVisitor : IVisitor
{
    public void VisitComputer(IComputer computer) => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware)
        {
            sub.Accept(this);
        }
    }

    public void VisitSensor(ISensor sensor) { }
    public void VisitParameter(IParameter parameter) { }
}

internal sealed class HardwareCollector : IDisposable
{
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly bool _isElevated;
    private bool _closed;

    public bool IsElevated => _isElevated;
    public bool IsDegraded { get; }
    public string StatusNote { get; }

    public HardwareCollector()
    {
        _isElevated = ElevationHelper.IsAdministrator();
        IsDegraded = !_isElevated;
        StatusNote = _isElevated ? "运行中" : "部分主板传感器需管理员权限";

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsStorageEnabled = true,
            IsMemoryEnabled = false,
            IsNetworkEnabled = false,
            IsBatteryEnabled = false
        };

        try
        {
            _computer.Open();
        }
        catch (Exception ex)
        {
            IsDegraded = true;
            StatusNote = $"硬件初始化降级: {ex.Message}";
        }
    }

    public HardwareDetailsDto Sample(out HardwareSnapshot snapshot)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        snapshot = new HardwareSnapshot
        {
            TimestampUtcMs = nowMs,
            IsDegraded = IsDegraded ? 1 : 0
        };

        var sensors = new List<HardwareSensorDto>();
        var drives = new List<SmartDriveDto>();
        var fans = new List<FanChannelDto>();

        try
        {
            _computer.Accept(_visitor);

            foreach (var hw in _computer.Hardware)
            {
                CollectHardwareRecursive(hw, sensors, fans, ref snapshot);

                if (hw.HardwareType == HardwareType.Storage)
                {
                    drives.Add(BuildSmartDrive(hw));
                }
            }
        }
        catch
        {
            // Keep partial snapshot on transient hardware read error
        }

        snapshot.SensorCount = sensors.Count;
        return new HardwareDetailsDto(nowMs, _isElevated, IsDegraded, StatusNote, sensors, drives, fans);
    }

    private static void CollectHardwareRecursive(
        IHardware hw,
        List<HardwareSensorDto> sensors,
        List<FanChannelDto> fans,
        ref HardwareSnapshot snap)
    {
        var hwType = hw.HardwareType.ToString();
        var isCpu = hw.HardwareType == HardwareType.Cpu;
        var isGpu = hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;
        var isMb = hw.HardwareType == HardwareType.Motherboard || hw.HardwareType == HardwareType.SuperIO;
        var isStorage = hw.HardwareType == HardwareType.Storage;

        foreach (var s in hw.Sensors)
        {
            if (s.Value is null) continue;
            var val = s.Value.Value;
            if (float.IsNaN(val) || float.IsInfinity(val)) continue;

            sensors.Add(new HardwareSensorDto(
                s.Identifier.ToString(),
                hw.Name,
                hwType,
                s.Name,
                s.SensorType.ToString(),
                val,
                s.Min,
                s.Max));

            switch (s.SensorType)
            {
                case SensorType.Temperature:
                    if (isCpu)
                    {
                        if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                            snap.CpuPackageTempC == 0)
                        {
                            snap.CpuPackageTempC = val;
                        }
                    }
                    else if (isGpu)
                    {
                        if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                        {
                            snap.GpuHotspotTempC = val;
                        }
                        else if (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || snap.GpuCoreTempC == 0)
                        {
                            snap.GpuCoreTempC = val;
                        }
                    }
                    else if (isMb)
                    {
                        if (val > snap.MotherboardTempC && val < 125)
                            snap.MotherboardTempC = val;
                    }
                    else if (isStorage)
                    {
                        if (val > snap.StorageMaxTempC)
                            snap.StorageMaxTempC = val;
                    }
                    break;

                case SensorType.Power:
                    if (isCpu && (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || snap.CpuPackagePowerW == 0))
                    {
                        snap.CpuPackagePowerW = val;
                    }
                    else if (isGpu && (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || snap.GpuPowerW == 0))
                    {
                        snap.GpuPowerW = val;
                    }
                    break;

                case SensorType.Voltage:
                    if (isCpu && (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || snap.CpuVoltageV == 0))
                    {
                        snap.CpuVoltageV = val;
                    }
                    break;

                case SensorType.Fan:
                    if (isGpu)
                    {
                        if (snap.GpuFanRpm == 0 || val > snap.GpuFanRpm)
                            snap.GpuFanRpm = val;
                    }
                    else if (val > 0 && snap.PrimaryFanRpm == 0)
                    {
                        snap.PrimaryFanRpm = val;
                    }
                    break;

                case SensorType.Control:
                    fans.Add(new FanChannelDto(
                        s.Identifier.ToString(),
                        $"{hw.Name} {s.Name}",
                        null,
                        val,
                        s.Control is not null));
                    break;
            }
        }

        foreach (var sub in hw.SubHardware)
        {
            CollectHardwareRecursive(sub, sensors, fans, ref snap);
        }
    }

    private static SmartDriveDto BuildSmartDrive(IHardware storage)
    {
        float? temp = null;
        float? health = null;
        int? powerOnHours = null;
        var warning = false;

        foreach (var s in storage.Sensors)
        {
            if (s.Value is null) continue;
            if (s.SensorType == SensorType.Temperature && temp is null)
            {
                temp = s.Value;
                if (temp >= 65f) warning = true;
            }
            else if (s.SensorType == SensorType.Level)
            {
                if (s.Name.Contains("Remaining", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Health", StringComparison.OrdinalIgnoreCase))
                {
                    health = s.Value;
                    if (health <= 20f) warning = true;
                }
                else if (s.Name.Contains("Used", StringComparison.OrdinalIgnoreCase) && health is null)
                {
                    health = Math.Clamp(100f - s.Value.Value, 0f, 100f);
                    if (health <= 20f) warning = true;
                }
            }
            else if (s.Name.Contains("Power On", StringComparison.OrdinalIgnoreCase))
            {
                powerOnHours = (int)s.Value.Value;
            }
        }

        return new SmartDriveDto(storage.Name, storage.Name, temp, health, powerOnHours, warning);
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        try
        {
            _computer.Close();
        }
        catch
        {
            // Best effort cleanup
        }
    }
}
