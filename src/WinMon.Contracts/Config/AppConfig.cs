using System.Text.Json;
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

public sealed class AppConfig
{
    public int Version { get; set; } = 1;
    public SkinId Skin { get; set; } = SkinId.PrecisionDark;
    public string Language { get; set; } = "zh-CN";
    public bool AdaptiveBackgroundThrottle { get; set; } = true;
    public SurfaceConfig Surfaces { get; set; } = new();
    public Dictionary<ModuleId, ModuleUserConfig> Modules { get; set; } = CreateDefaultModules();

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
