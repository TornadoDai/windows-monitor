using System.Text.Json;
using WinMon.Contracts.Hardware;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;

namespace WinMon.Contracts.Config;

public enum SkinId
{
    PrecisionDark = 0,
    CyberCockpit = 1,
    PrecisionLight = 2
}

public sealed class ModuleUserConfig
{
    public bool Enabled { get; set; }
    public int SampleIntervalMs { get; set; }
}

public sealed class SurfaceConfig
{
    public bool ShowTray { get; set; } = true;
    public bool ShowFloatingWidget { get; set; } = false;
    public bool ShowTaskbarStrip { get; set; } = false;
    public bool ShowGameHud { get; set; } = false;
    public double WidgetX { get; set; } = -1;
    public double WidgetY { get; set; } = -1;
    public bool WidgetLocked { get; set; } = false;
    public bool WidgetClickThrough { get; set; } = false;
    public List<string> WidgetMetrics { get; set; } = ["Cpu", "Memory", "Gpu", "Network"];
    public int TaskbarOffsetX { get; set; } = 0;
}

public sealed class ActivityConfig
{
    public int IdleThresholdSeconds { get; set; } = 300;
}

public sealed class NetProbeTargetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Mode { get; set; } = "ICMP";
    public int Port { get; set; } = 443;
}

public sealed class AppConfig
{
    public int Version { get; set; } = 2;
    public SkinId Skin { get; set; } = SkinId.PrecisionDark;
    public string Language { get; set; } = "zh-CN";
    public bool AdaptiveBackgroundThrottle { get; set; } = true;
    public SurfaceConfig Surfaces { get; set; } = new();
    public Dictionary<ModuleId, ModuleUserConfig> Modules { get; set; } = CreateDefaultModules();
    public FanControlConfig FanControl { get; set; } = new();
    public ActivityConfig Activity { get; set; } = new();
    public List<NetProbeTargetConfig> NetProbeTargets { get; set; } = CreateDefaultProbeTargets();

    public static List<NetProbeTargetConfig> CreateDefaultProbeTargets() =>
    [
        new() { Id = "alidns", Name = "阿里 DNS", Host = "223.5.5.5", Mode = "ICMP", Port = 0 },
        new() { Id = "cfdns", Name = "Cloudflare DNS", Host = "1.1.1.1", Mode = "ICMP", Port = 0 }
    ];

    public static Dictionary<ModuleId, ModuleUserConfig> CreateDefaultModules()
    {
        var dict = new Dictionary<ModuleId, ModuleUserConfig>();
        foreach (var item in ModuleCatalog.All)
        {
            dict[item.Id] = new ModuleUserConfig
            {
                Enabled = item.DefaultEnabled,
                SampleIntervalMs = item.DefaultSampleMs
            };
        }
        return dict;
    }

    public AppConfig Clone()
    {
        var json = JsonSerializer.Serialize(this, WinMonJsonContext.Default.AppConfig);
        return JsonSerializer.Deserialize(json, WinMonJsonContext.Default.AppConfig) ?? new AppConfig();
    }
}

public static class ConfigStore
{
    public static string GetConfigDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var portableFlag = Path.Combine(baseDir, "portable.flag");
        if (File.Exists(portableFlag))
        {
            return Path.Combine(baseDir, "data");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "WindowsMonitor");
    }

    public static string GetConfigPath() => Path.Combine(GetConfigDirectory(), "config.json");

    public static AppConfig LoadOrCreate(string? overridePath = null)
    {
        var path = overridePath ?? GetConfigPath();
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var cfg = JsonSerializer.Deserialize(json, WinMonJsonContext.Default.AppConfig);
                if (cfg is not null)
                {
                    EnsureAllModulesPresent(cfg);
                    return cfg;
                }
            }
        }
        catch
        {
            // Fall through to fresh defaults if config is corrupted
        }

        var fresh = new AppConfig();
        Save(fresh, path);
        return fresh;
    }

    public static void Save(AppConfig config, string? overridePath = null)
    {
        EnsureAllModulesPresent(config);
        var path = overridePath ?? GetConfigPath();
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);

        var tempPath = path + ".tmp";
        var json = JsonSerializer.Serialize(config, WinMonJsonContext.Default.AppConfig);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static void EnsureAllModulesPresent(AppConfig config)
    {
        config.Modules ??= new Dictionary<ModuleId, ModuleUserConfig>();
        config.Surfaces ??= new SurfaceConfig();
        config.FanControl ??= new FanControlConfig();
        config.FanControl.Profiles ??= FanControlConfig.CreateDefaultProfiles();
        config.Activity ??= new ActivityConfig();
        config.NetProbeTargets ??= AppConfig.CreateDefaultProbeTargets();
        foreach (var item in ModuleCatalog.All)
        {
            if (!config.Modules.ContainsKey(item.Id))
            {
                config.Modules[item.Id] = new ModuleUserConfig
                {
                    Enabled = item.DefaultEnabled,
                    SampleIntervalMs = item.DefaultSampleMs
                };
            }
        }
    }
}
