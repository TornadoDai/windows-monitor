using LibreHardwareMonitor.Hardware;
using WinMon.Contracts.Audit;

namespace WinMon.FanReset;

internal sealed class ControlResetVisitor : IVisitor
{
    public int ResetCount { get; private set; }

    public void VisitComputer(IComputer computer) => computer.Traverse(this);

    public void VisitHardware(IHardware hardware)
    {
        var hasControls = hardware.Sensors.Any(s => s.SensorType == SensorType.Control);
        if (!hasControls)
        {
            hardware.Update();
        }
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.SensorType == SensorType.Control && sensor.Control is not null)
            {
                try
                {
                    sensor.Control.SetDefault();
                    ResetCount++;
                }
                catch
                {
                    // Continue resetting remaining channels
                }
            }
        }
        foreach (var sub in hardware.SubHardware)
        {
            sub.Accept(this);
        }
    }

    public void VisitSensor(ISensor sensor) { }
    public void VisitParameter(IParameter parameter) { }
}

public static class Program
{
    public static int Main(string[] args)
    {
        var computer = new Computer
        {
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsGpuEnabled = true
        };

        var resetCount = 0;
        try
        {
            computer.Open();
            var visitor = new ControlResetVisitor();
            computer.Accept(visitor);
            resetCount = visitor.ResetCount;
            AuditTrail.Record(
                "watchdog",
                "fan_reset",
                "AllFans",
                $"Restored BIOS default control on {resetCount} channels",
                "success");
        }
        catch (Exception ex)
        {
            AuditTrail.Record(
                "watchdog",
                "fan_reset",
                "AllFans",
                ex.Message,
                "failed");
            return 1;
        }
        finally
        {
            try { computer.Close(); } catch { }
        }

        return 0;
    }
}
