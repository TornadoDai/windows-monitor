using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using WinMon.Contracts.Audit;
using WinMon.Contracts.Config;
using WinMon.Contracts.Hardware;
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
    private readonly object _computerLock = new();
    private readonly object _fanLock = new();
    private readonly Dictionary<string, IControl> _touchedControls = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FanCurveChannelState> _channelStates = new(StringComparer.OrdinalIgnoreCase);
    private FanControlConfig _fanConfig;
    private DateTime _lastFanEvalUtc = DateTime.UtcNow;
    private bool _lastOverheatLogged;
    private int _disposed;

    public bool IsElevated => _isElevated;
    public bool IsDegraded { get; }
    public string StatusNote { get; }

    public HardwareCollector()
    {
        _isElevated = ElevationHelper.IsAdministrator();
        IsDegraded = !_isElevated;
        StatusNote = _isElevated ? "运行中" : "部分主板传感器需管理员权限";
        _fanConfig = ConfigStore.LoadOrCreate().FanControl;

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

    public void UpdateFanConfig(FanControlConfig config)
    {
        lock (_fanLock)
        {
            var wasEnabled = _fanConfig.Enabled;
            _fanConfig = config;
            if (wasEnabled && !config.Enabled)
            {
                RestoreDefaultsLocked("user", "Fan control disabled");
            }
        }
    }

    public void SetFanProfile(string profileName)
    {
        lock (_fanLock)
        {
            if (_fanConfig.Profiles.ContainsKey(profileName))
            {
                _fanConfig.ActiveProfile = profileName;
                _fanConfig.Enabled = true;
                AuditTrail.Record("user", "fan_profile", profileName, "Activated fan profile", "success");
            }
        }
    }

    public void RestoreFanDefaults(string actor = "user", string reason = "Manual restore to BIOS default")
    {
        lock (_fanLock)
        {
            _fanConfig.Enabled = false;
            RestoreDefaultsLocked(actor, reason);
        }
    }

    public bool SimulateOverheatTest(float tempC, int durationMs)
    {
        lock (_fanLock)
        {
            var rule = new FanCurveRule
            {
                ControlId = "*",
                TempSource = "Test",
                Enabled = true,
                HysteresisC = 3f,
                MaxStepPerSec = 50f,
                Points = [new(40, 30), new(80, 75)]
            };
            var simState = new FanCurveChannelState();
            var steps = Math.Max(4, durationMs / 500);
            var dt = (durationMs / 1000.0) / steps;
            float lastPct = 0;
            for (var i = 0; i < steps; i++)
            {
                lastPct = FanCurveEvaluator.EvaluateNextPercent(
                    simState,
                    rule,
                    tempC,
                    _fanConfig.OverheatOverrideC,
                    _fanConfig.OverheatReleaseC,
                    dt);
            }

            if (simState.OverheatOverrideActive)
            {
                AuditTrail.Record(
                    "safety_test",
                    "overheat_override",
                    "AllFans",
                    $"Temp={tempC:F1}C triggered 100% emergency fan override (pct={lastPct:F0}%)",
                    "success");
            }
            return simState.OverheatOverrideActive;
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
        var controls = new List<(ISensor Sensor, IControl Control)>();

        if (Volatile.Read(ref _disposed) != 0)
        {
            return new HardwareDetailsDto(
                nowMs,
                _isElevated,
                IsDegraded,
                StatusNote,
                sensors,
                drives,
                fans);
        }

        lock (_computerLock)
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                try
                {
                    _computer.Accept(_visitor);

                    foreach (var hw in _computer.Hardware)
                    {
                        CollectHardwareRecursive(hw, sensors, fans, controls, ref snapshot);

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
            }
        }

        var fanActive = false;
        var overheatActive = false;
        var activeProfile = "均衡";

        lock (_fanLock)
        {
            activeProfile = _fanConfig.ActiveProfile;
            if (Volatile.Read(ref _disposed) == 0 && _fanConfig.Enabled && _isElevated && controls.Count > 0)
            {
                fanActive = true;
                var nowUtc = DateTime.UtcNow;
                var dt = Math.Clamp((nowUtc - _lastFanEvalUtc).TotalSeconds, 0.2, 5.0);
                _lastFanEvalUtc = nowUtc;

                _fanConfig.Profiles.TryGetValue(_fanConfig.ActiveProfile, out var rules);
                rules ??= [];

                foreach (var (sensor, control) in controls)
                {
                    var id = sensor.Identifier.ToString();
                    var rule = rules.FirstOrDefault(r => string.Equals(r.ControlId, id, StringComparison.OrdinalIgnoreCase))
                               ?? rules.FirstOrDefault(r => r.ControlId == "*");
                    if (rule is null || !rule.Enabled)
                        continue;

                    var observedTemp = SelectTempSource(rule.TempSource, snapshot);
                    if (observedTemp <= 0) continue;

                    if (!_channelStates.TryGetValue(id, out var chState))
                    {
                        chState = new FanCurveChannelState();
                        _channelStates[id] = chState;
                    }

                    var targetPct = FanCurveEvaluator.EvaluateNextPercent(
                        chState,
                        rule,
                        observedTemp,
                        _fanConfig.OverheatOverrideC,
                        _fanConfig.OverheatReleaseC,
                        dt);

                    if (chState.OverheatOverrideActive)
                        overheatActive = true;

                    try
                    {
                        control.SetSoftware(targetPct);
                        _touchedControls[id] = control;
                    }
                    catch
                    {
                        // Some motherboard EC channels report control but block software override
                    }
                }

                if (overheatActive && !_lastOverheatLogged)
                {
                    _lastOverheatLogged = true;
                    AuditTrail.Record("watchdog", "overheat_override", "AllFans", $"Observed temp exceeded {_fanConfig.OverheatOverrideC:F0}C for 3s", "success");
                }
                else if (!overheatActive)
                {
                    _lastOverheatLogged = false;
                }
            }
        }

        snapshot.SensorCount = sensors.Count;
        snapshot.FanControlActive = fanActive ? 1 : 0;
        snapshot.OverheatOverrideActive = overheatActive ? 1 : 0;

        return new HardwareDetailsDto(
            nowMs,
            _isElevated,
            IsDegraded,
            StatusNote,
            sensors,
            drives,
            fans,
            fanActive,
            overheatActive,
            activeProfile);
    }

    private static float SelectTempSource(string source, HardwareSnapshot snap) => source switch
    {
        "CPU" => snap.CpuPackageTempC,
        "GPU" => snap.GpuCoreTempC,
        _ => Math.Max(snap.CpuPackageTempC, snap.GpuCoreTempC)
    };

    private void RestoreDefaultsLocked(string actor, string reason)
    {
        var count = 0;
        foreach (var ctrl in _touchedControls.Values)
        {
            try
            {
                ctrl.SetDefault();
                count++;
            }
            catch
            {
                // Best effort restore
            }
        }
        _touchedControls.Clear();
        _channelStates.Clear();
        if (count > 0 || actor != "dispose")
        {
            AuditTrail.Record(actor, "fan_reset", "AllFans", $"{reason} ({count} channels)", "success");
        }
    }

    private static void CollectHardwareRecursive(
        IHardware hw,
        List<HardwareSensorDto> sensors,
        List<FanChannelDto> fans,
        List<(ISensor Sensor, IControl Control)> controls,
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
                    if (s.Control is not null)
                    {
                        controls.Add((s, s.Control));
                    }
                    break;
            }
        }

        foreach (var sub in hw.SubHardware)
        {
            CollectHardwareRecursive(sub, sensors, fans, controls, ref snap);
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

    internal static void TryStopKernelDriverService(int timeoutMs = 900)
    {
        try
        {
            var boundedTimeout = Math.Clamp(timeoutMs, 200, 1200);
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "stop R0WinMon_Workers_Hardware",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc is null)
            {
                return;
            }

            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, _) => { };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            if (!proc.WaitForExit(boundedTimeout))
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Best effort kill on timeout
                }
            }
        }
        catch
        {
            // Best effort: ignore when non-elevated or driver service is absent/already stopped
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_fanLock)
        {
            RestoreDefaultsLocked("dispose", "Hardware worker shutdown");
        }

        lock (_computerLock)
        {
            try
            {
                _computer.Close();
            }
            catch
            {
                // Best effort cleanup
            }
        }

        TryStopKernelDriverService(timeoutMs: 900);
    }
}
