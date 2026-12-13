using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using WinMon.UI.Services;
using WinMon.UI.Views;

namespace WinMon.UI;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private CancellationTokenSource? _uiPipeCts;
    private SupervisorClient? _client;
    private MainWindow? _mainWindow;
    private FloatingWidgetWindow? _floatingWidget;
    private TaskbarStripWindow? _taskbarStrip;
    private GameHudWindow? _gameHud;
    private MonitorWallWindow? _monitorWall;
    private DispatcherTimer? _fastTimer;
    private DispatcherTimer? _slowTimer;
    private AppConfig _config = new();
    private SystemStateDto? _lastState;
    private CorePerfSnapshot _lastCore;
    private HardwareSnapshot _lastHw;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\WinMon.UI.Instance", out var isNew);
        if (!isNew)
        {
            try
            {
                await PipeFraming.SendRequestAsync(IpcConstants.UiPipeName, new IpcRequest(IpcCommands.ShowDashboard), 500)
                    .ConfigureAwait(true);
            }
            catch { }
            Shutdown();
            return;
        }

        _client = new SupervisorClient();
        _client.EnsureSupervisorRunning();

        _lastState = await _client.GetSystemStateAsync().ConfigureAwait(true);
        _config = _lastState?.Config ?? ConfigStore.LoadOrCreate();

        ThemeManager.ApplySkin(_config.Skin);
        ThemeManager.ApplyLanguage(_config.Language);

        _uiPipeCts = new CancellationTokenSource();
        _ = Task.Run(() => PipeServerRunner.RunAsync(IpcConstants.UiPipeName, HandleUiPipeRequestAsync, _uiPipeCts.Token));

        ApplySurfaces(_config.Surfaces);

        _fastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fastTimer.Tick += FastTimer_Tick;
        _fastTimer.Start();

        _slowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _slowTimer.Tick += SlowTimer_Tick;
        _slowTimer.Start();

        var overlaysOnly = e.Args.Any(a => a == "--overlays-only");
        var captureIdx = Array.IndexOf(e.Args, "--capture-audit");
        var captureDir = captureIdx >= 0 && captureIdx + 1 < e.Args.Length ? e.Args[captureIdx + 1] : null;

        if (!overlaysOnly)
        {
            OpenMainWindow();
        }
        else
        {
            await _client.SetUiPresenceAsync(false).ConfigureAwait(true);
            if (!HasAnyVisibleSurface())
            {
                ExitUiOnly();
                return;
            }
        }

        RefreshFastOnce();
        await RefreshSlowOnceAsync().ConfigureAwait(true);

        if (!string.IsNullOrEmpty(captureDir))
        {
            await RunVisualAuditCaptureAsync(captureDir).ConfigureAwait(true);
            ExitUiOnly();
        }
    }

    private async Task RunVisualAuditCaptureAsync(string outDir)
    {
        if (_mainWindow is null) return;
        Directory.CreateDirectory(outDir);

        var origSkin = _config.Skin;
        // Collect sufficient live CorePerf samples so smooth Bezier charts fill cleanly across the canvas
        for (var i = 0; i < 16; i++)
        {
            await Task.Delay(260).ConfigureAwait(true);
            RefreshFastOnce();
        }
        await RefreshSlowOnceAsync().ConfigureAwait(true);

        async Task CaptureAsync(Views.MainWindow.TabKind tab, SkinId skin, string fileName)
        {
            ThemeManager.ApplySkin(skin);
            _mainWindow!.SelectTabForCapture(tab);
            await RefreshSlowOnceAsync().ConfigureAwait(true);
            RefreshFastOnce();
            await Dispatcher.Yield(DispatcherPriority.Render);
            await Task.Delay(180).ConfigureAwait(true);
            _mainWindow.UpdateLayout();

            var width = (int)Math.Ceiling(_mainWindow.ActualWidth);
            var height = (int)Math.Ceiling(_mainWindow.ActualHeight);
            if (width <= 0 || height <= 0) return;

            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(_mainWindow);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            await using var fs = File.Create(Path.Combine(outDir, fileName));
            enc.Save(fs);
        }

        await CaptureAsync(Views.MainWindow.TabKind.Overview, SkinId.CyberCockpit, "01_overview_cyber_cockpit.png").ConfigureAwait(true);
        await CaptureAsync(Views.MainWindow.TabKind.Overview, SkinId.PrecisionDark, "02_overview_precision_dark.png").ConfigureAwait(true);
        await CaptureAsync(Views.MainWindow.TabKind.Modules, SkinId.CyberCockpit, "03_modules_presets_cyber.png").ConfigureAwait(true);

        // Capture full-screen NEXUS-OS style Secondary-Screen Telemetry Wall
        var auditWall = new MonitorWallWindow(ChangeSkin, ToggleModuleAsync, autoPosition: false)
        {
            Width = 1280,
            Height = 720,
            Left = -10000,
            Top = -10000,
            ShowActivated = false
        };
        auditWall.Show();
        var details = await _client!.GetCoreDetailsAsync().ConfigureAwait(true);
        if (details is not null)
        {
            auditWall.UpdateCoreDetails(details);
        }

        var rng = new Random(2026);
        double curCpu = 42.0, curGpu = 58.0, curDiskR = 18.0, curDiskW = 6.0, curNetR = 420.0, curNetT = 110.0;
        for (var i = 0; i < 24; i++)
        {
            curCpu = Math.Clamp(curCpu + (rng.NextDouble() - 0.46) * 22.0, 18, 89);
            curGpu = Math.Clamp(curGpu + (rng.NextDouble() - 0.45) * 18.0, 28, 94);
            curDiskR = Math.Clamp(curDiskR + (rng.NextDouble() - 0.48) * 18.0, 1.5, 48.0);
            curDiskW = Math.Clamp(curDiskW + (rng.NextDouble() - 0.48) * 9.0, 0.5, 22.0);
            curNetR = Math.Clamp(curNetR + (rng.NextDouble() - 0.48) * 420.0, 80, 1650);
            curNetT = Math.Clamp(curNetT + (rng.NextDouble() - 0.48) * 120.0, 25, 450);

            var snap = new WinMon.Contracts.Ipc.CorePerfSnapshot
            {
                CpuTotalPercent = (float)curCpu,
                CpuFrequencyMhz = _lastCore.CpuFrequencyMhz > 0 ? _lastCore.CpuFrequencyMhz : 4950,
                MemTotalBytes = _lastCore.MemTotalBytes > 0 ? _lastCore.MemTotalBytes : 33_718_000_000UL,
                MemUsedBytes = _lastCore.MemUsedBytes > 0 ? _lastCore.MemUsedBytes : 16_800_000_000UL,
                Gpu3DPercent = (float)curGpu,
                GpuVramTotalBytes = _lastCore.GpuVramTotalBytes > 0 ? _lastCore.GpuVramTotalBytes : 8_589_934_592UL,
                GpuVramUsedBytes = _lastCore.GpuVramUsedBytes > 0 ? _lastCore.GpuVramUsedBytes : 4_620_000_000UL,
                DiskReadBytesPerSec = (ulong)(curDiskR * 1024 * 1024),
                DiskWriteBytesPerSec = (ulong)(curDiskW * 1024 * 1024),
                NetRxBytesPerSec = (ulong)(curNetR * 1024),
                NetTxBytesPerSec = (ulong)(curNetT * 1024)
            };
            var hwSnap = new WinMon.Contracts.Ipc.HardwareSnapshot
            {
                CpuPackageTempC = (float)(56.0 + curCpu * 0.14),
                CpuPackagePowerW = (float)(65.0 + curCpu * 0.85),
                GpuCoreTempC = (float)(58.0 + curGpu * 0.13),
                GpuPowerW = (float)(120.0 + curGpu * 1.9),
                PrimaryFanRpm = (float)(1320 + curCpu * 6.5),
                GpuFanRpm = (float)(1480 + curGpu * 7.2)
            };
            auditWall.UpdateFastTelemetry(snap, hwSnap);
        }

        async Task CaptureWallAsync(SkinId skin, string fileName)
        {
            ThemeManager.ApplySkin(skin);
            await Dispatcher.Yield(DispatcherPriority.Render);
            await Task.Delay(150).ConfigureAwait(true);
            auditWall.UpdateLayout();
            var rtb = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(auditWall);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            await using var fs = File.Create(Path.Combine(outDir, fileName));
            enc.Save(fs);
        }

        await CaptureWallAsync(SkinId.CyberCockpit, "04_monitor_wall_cyber_cockpit.png").ConfigureAwait(true);
        await CaptureWallAsync(SkinId.PrecisionDark, "05_monitor_wall_precision_dark.png").ConfigureAwait(true);
        auditWall.Close();

        // Verify transparent TaskbarStripWindow with new CPU/RAM vector icons
        var strip = new Views.TaskbarStripWindow(0, autoDock: false)
        {
            ShowActivated = false,
            Left = -10000,
            Top = -10000
        };
        strip.Show();
        strip.UpdateTelemetry(new WinMon.Contracts.Ipc.CorePerfSnapshot
        {
            CpuTotalPercent = 18.4f,
            MemTotalBytes = 33_718_000_000UL,
            MemUsedBytes = 15_510_000_000UL,
            NetRxBytesPerSec = 12_800_000,
            NetTxBytesPerSec = 390_000
        });
        strip.Measure(new Size(strip.Width, strip.Height));
        strip.Arrange(new Rect(0, 0, strip.Width, strip.Height));
        strip.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Render);

        var stripRtb = new RenderTargetBitmap((int)strip.Width, (int)strip.Height, 96, 96, PixelFormats.Pbgra32);
        stripRtb.Render(strip.Content as Visual ?? strip);
        var px = new byte[4];
        stripRtb.CopyPixels(new Int32Rect(0, 0, 1, 1), px, 4, 0);
        if (px[3] != 0)
        {
            throw new InvalidOperationException($"TaskbarStrip background is not transparent (corner alpha={px[3]})");
        }
        var stripEnc = new PngBitmapEncoder();
        stripEnc.Frames.Add(BitmapFrame.Create(stripRtb));
        await using (var sfs = File.Create(Path.Combine(outDir, "06_taskbar_strip_transparent.png")))
        {
            stripEnc.Save(sfs);
        }
        strip.Close();

        ThemeManager.ApplySkin(origSkin);
    }

    private Task<IpcResponse> HandleUiPipeRequestAsync(IpcRequest req, CancellationToken ct)
    {
        switch (req.Command)
        {
            case IpcCommands.Ping:
                return Task.FromResult(IpcResponse.Ok("UI"));

            case IpcCommands.ShowDashboard:
                Dispatcher.Invoke(OpenMainWindow);
                return Task.FromResult(IpcResponse.Ok());

            case IpcCommands.ReloadConfig:
                _ = Dispatcher.InvokeAsync(async () => await ReloadConfigFromSupervisorAsync().ConfigureAwait(true));
                return Task.FromResult(IpcResponse.Ok());

            case IpcCommands.Shutdown:
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(60).ConfigureAwait(true);
                    ExitUiOnly();
                });
                return Task.FromResult(IpcResponse.Ok());

            default:
                return Task.FromResult(IpcResponse.Fail($"Unsupported UI command: {req.Command}"));
        }
    }

    private async Task ReloadConfigFromSupervisorAsync()
    {
        if (_client is null || _exiting) return;
        var state = await _client.GetSystemStateAsync().ConfigureAwait(true);
        if (state is null) return;

        _lastState = state;
        _config = state.Config;
        if (ThemeManager.CurrentSkin != _config.Skin)
        {
            ThemeManager.ApplySkin(_config.Skin);
        }
        ApplySurfaces(_config.Surfaces);
        _mainWindow?.UpdateSystemState(state);
        RefreshFastOnce();
        CheckExitIfIdle();
    }

    private void OpenMainWindow()
    {
        if (_exiting) return;
        if (_mainWindow is not null)
        {
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
            return;
        }

        _mainWindow = new MainWindow(
            _client!,
            ToggleModuleAsync,
            UpdateSurfaces,
            ChangeSkin,
            UpdateConfigAsync,
            RestoreBiosAsync,
            () => _ = RunSetupWizardAsync(),
            OnMainTabChanged,
            ApplyPresetAsync,
            () => OpenMonitorWall());

        _mainWindow.Closed += async (_, _) =>
        {
            _mainWindow = null;
            if (_exiting) return;

            if (_client is not null)
            {
                await _client.SetProcessNetActiveViewAsync(false).ConfigureAwait(true);
                await _client.SetUiPresenceAsync(false).ConfigureAwait(true);
            }

            if (!HasAnyVisibleSurface())
            {
                ExitUiOnly();
                return;
            }

            UpdateFastTimerCadence();
            MemoryTrimHelper.TrimCurrentProcessWorkingSet();
        };

        _mainWindow.Show();
        _mainWindow.Activate();
        UpdateFastTimerCadence();
        _ = _client?.SetUiPresenceAsync(true);

        if (_lastState is not null)
            _mainWindow.UpdateSystemState(_lastState);
        _mainWindow.UpdateFastTelemetry(_lastCore, _lastHw);
        _ = RefreshSlowOnceAsync();
    }

    private async Task RunSetupWizardAsync()
    {
        var wiz = new SetupWizardWindow(_config) { Owner = _mainWindow };
        var applied = wiz.ShowDialog() == true;
        _config = wiz.ResultConfig;
        ThemeManager.ApplySkin(_config.Skin);
        await UpdateConfigAsync(_config).ConfigureAwait(true);

        if (applied && wiz.EnableAutoStart && _client is not null)
        {
            await _client.ConfigureAutoStartAsync(true).ConfigureAwait(true);
        }
        await RefreshSlowOnceAsync().ConfigureAwait(true);
    }

    private bool HasAnyVisibleSurface()
        => _mainWindow is not null
        || _floatingWidget is not null
        || _taskbarStrip is not null
        || _gameHud is not null
        || _monitorWall is not null;

    private void CheckExitIfIdle()
    {
        if (!_exiting && !HasAnyVisibleSurface())
        {
            ExitUiOnly();
        }
    }

    private void UpdateFastTimerCadence()
    {
        if (_fastTimer is null) return;
        var need1Sec = HasAnyVisibleSurface();
        _fastTimer.Interval = TimeSpan.FromSeconds(need1Sec ? 1 : 2);
    }

    private void FastTimer_Tick(object? sender, EventArgs e) => RefreshFastOnce();

    private async void SlowTimer_Tick(object? sender, EventArgs e) => await RefreshSlowOnceAsync().ConfigureAwait(true);

    private void RefreshFastOnce()
    {
        if (_client is null || _exiting) return;
        if (_client.TryReadSnapshots(out var core, out var hw))
        {
            _lastCore = core;
            _lastHw = hw;
        }

        _mainWindow?.UpdateFastTelemetry(_lastCore, _lastHw);
        _monitorWall?.UpdateFastTelemetry(_lastCore, _lastHw);

        var isFullscreen = Win32OverlayHelper.IsFullscreenAppActive();
        if (_floatingWidget is not null)
        {
            var hideWidget = isFullscreen && _config.Surfaces.HudMode is "AutoSwitch" or "AutoHideWidget";
            _floatingWidget.Visibility = hideWidget ? Visibility.Hidden : Visibility.Visible;
            if (!hideWidget)
                _floatingWidget.UpdateTelemetry(_lastCore, _lastHw);
        }

        if (_taskbarStrip is not null)
        {
            _taskbarStrip.SyncPosition();
            _taskbarStrip.UpdateTelemetry(_lastCore);
        }

        if (_gameHud is not null)
        {
            var showHud = _config.Surfaces.HudMode == "Manual" || (_config.Surfaces.HudMode == "AutoSwitch" && isFullscreen);
            _gameHud.Visibility = showHud ? Visibility.Visible : Visibility.Hidden;
            if (showHud)
                _gameHud.UpdateTelemetry(_lastCore, _lastHw);
        }
    }

    private async Task RefreshSlowOnceAsync()
    {
        if (_client is null || _exiting || (_mainWindow is null && _monitorWall is null)) return;

        var state = await _client.GetSystemStateAsync().ConfigureAwait(true);
        if (state is not null)
        {
            _lastState = state;
            _config = state.Config;
            _mainWindow?.UpdateSystemState(state);
        }

        if (_monitorWall is not null)
        {
            var wallCore = await _client.GetCoreDetailsAsync().ConfigureAwait(true);
            if (wallCore is not null) _monitorWall?.UpdateCoreDetails(wallCore);

            var procEnabled = state?.Modules.Any(m => m.ModuleId == ModuleId.ProcessNet && m.Enabled) == true;
            _monitorWall?.SetProcessModuleState(procEnabled);
            if (procEnabled)
            {
                var wallProc = await _client.GetProcessNetDetailsAsync().ConfigureAwait(true);
                _monitorWall?.UpdateProcessNetDetails(wallProc);
            }
        }

        if (_mainWindow is null) return;

        switch (_mainWindow.ActiveTab)
        {
            case Views.MainWindow.TabKind.Overview:
                var coreDetails = await _client.GetCoreDetailsAsync().ConfigureAwait(true);
                if (coreDetails is not null) _mainWindow?.UpdateCoreDetails(coreDetails);
                break;

            case Views.MainWindow.TabKind.Hardware:
                var hwDetails = await _client.GetHardwareDetailsAsync().ConfigureAwait(true);
                if (hwDetails is not null) _mainWindow?.UpdateHardwareDetails(hwDetails);
                break;

            case Views.MainWindow.TabKind.ProcessNet:
                var procDetails = await _client.GetProcessNetDetailsAsync().ConfigureAwait(true);
                if (procDetails is not null) _mainWindow?.UpdateProcessNetDetails(procDetails);
                break;

            case Views.MainWindow.TabKind.Activity:
                var actDetails = await _client.GetActivityDetailsAsync().ConfigureAwait(true);
                if (actDetails is not null) _mainWindow?.UpdateActivityDetails(actDetails);
                break;

            case Views.MainWindow.TabKind.SystemInfo:
                var sysDetails = await _client.GetSystemInfoDetailsAsync().ConfigureAwait(true);
                if (sysDetails is not null) _mainWindow?.UpdateSystemInfoDetails(sysDetails);
                break;

            case Views.MainWindow.TabKind.NetProbe:
                var netDetails = await _client.GetNetProbeDetailsAsync().ConfigureAwait(true);
                if (netDetails is not null) _mainWindow?.UpdateNetProbeDetails(netDetails);
                break;

            case Views.MainWindow.TabKind.History:
                if (_mainWindow is not null) await _mainWindow.RefreshHistoryAsync().ConfigureAwait(true);
                break;

            case Views.MainWindow.TabKind.Alerts:
                if (_mainWindow is not null) await _mainWindow.RefreshAlertsAsync().ConfigureAwait(true);
                break;
        }
    }

    private void OnMainTabChanged(Views.MainWindow.TabKind tab)
    {
        if (_client is null) return;
        var wallNeedsProc = _monitorWall is not null && _lastState?.Modules.Any(m => m.ModuleId == ModuleId.ProcessNet && m.Enabled) == true;
        _ = _client.SetProcessNetActiveViewAsync(tab == Views.MainWindow.TabKind.ProcessNet || wallNeedsProc);
        _ = RefreshSlowOnceAsync();
    }

    private async Task ToggleModuleAsync(ModuleId id, bool enabled)
    {
        if (_client is null) return;
        await _client.SetModuleEnabledAsync(id, enabled).ConfigureAwait(true);
        if (id == ModuleId.ProcessNet && _monitorWall is not null)
        {
            await _client.SetProcessNetActiveViewAsync(enabled).ConfigureAwait(true);
        }
        await RefreshSlowOnceAsync().ConfigureAwait(true);
    }

    public void OpenMonitorWall(int? preferredMonitorIndex = null)
    {
        if (_exiting) return;
        if (_monitorWall is not null)
        {
            if (_monitorWall.WindowState == WindowState.Minimized)
                _monitorWall.WindowState = WindowState.Normal;
            _monitorWall.Activate();
            return;
        }

        _monitorWall = new MonitorWallWindow(ChangeSkin, ToggleModuleAsync, preferredMonitorIndex);
        _monitorWall.Closed += async (_, _) =>
        {
            _monitorWall = null;
            if (_exiting) return;
            if (_client is not null && _mainWindow?.ActiveTab != Views.MainWindow.TabKind.ProcessNet)
            {
                await _client.SetProcessNetActiveViewAsync(false).ConfigureAwait(true);
            }
            UpdateFastTimerCadence();
            CheckExitIfIdle();
        };

        _monitorWall.Show();
        _monitorWall.Activate();
        _monitorWall.UpdateFastTelemetry(_lastCore, _lastHw);
        if (_client is not null)
        {
            var procOn = _lastState?.Modules.Any(m => m.ModuleId == ModuleId.ProcessNet && m.Enabled) == true;
            if (procOn) _ = _client.SetProcessNetActiveViewAsync(true);
        }
        UpdateFastTimerCadence();
        _ = RefreshSlowOnceAsync();
    }

    public async Task ApplyPresetAsync(MonitoringPreset preset)
    {
        if (_client is null || _exiting) return;

        HashSet<ModuleId> targetModules = preset switch
        {
            MonitoringPreset.DailyLite => [ModuleId.CorePerf],
            MonitoringPreset.GamingHud => [ModuleId.CorePerf, ModuleId.Hardware],
            MonitoringPreset.DualScreenWall => [ModuleId.CorePerf, ModuleId.Hardware, ModuleId.ProcessNet],
            MonitoringPreset.FullPro =>
            [
                ModuleId.CorePerf, ModuleId.Hardware, ModuleId.ProcessNet,
                ModuleId.Activity, ModuleId.Telemetry, ModuleId.Automation, ModuleId.WebMirror
            ],
            _ => [ModuleId.CorePerf]
        };

        _config.Surfaces.ShowTray = true;
        _config.Surfaces.ShowTaskbarStrip = true;
        _config.Surfaces.ShowFloatingWidget = false;
        _config.Surfaces.ShowGameHud = preset == MonitoringPreset.GamingHud;
        if (preset == MonitoringPreset.GamingHud)
        {
            _config.Surfaces.HudMode = "AutoSwitch";
        }
        _config.AdaptiveBackgroundThrottle = preset is MonitoringPreset.DailyLite or MonitoringPreset.GamingHud;

        await UpdateConfigAsync(_config).ConfigureAwait(true);

        var current = _lastState?.Modules ?? [];
        foreach (var desc in ModuleCatalog.All)
        {
            var want = targetModules.Contains(desc.Id);
            var existing = current.FirstOrDefault(m => m.ModuleId == desc.Id);
            if (existing is null || existing.Enabled != want)
            {
                await _client.SetModuleEnabledAsync(desc.Id, want).ConfigureAwait(true);
            }
        }

        if (preset == MonitoringPreset.DualScreenWall)
        {
            OpenMonitorWall();
        }
        else
        {
            await RefreshSlowOnceAsync().ConfigureAwait(true);
        }
    }

    private void UpdateSurfaces(SurfaceConfig surfaces)
    {
        _config.Surfaces = surfaces;
        ApplySurfaces(surfaces);
        _ = _client?.UpdateConfigAsync(_config);
        CheckExitIfIdle();
    }

    private async Task UpdateConfigAsync(AppConfig updated)
    {
        _config = updated;
        ApplySurfaces(_config.Surfaces);
        if (_client is not null)
        {
            await _client.UpdateConfigAsync(_config).ConfigureAwait(true);
        }
        CheckExitIfIdle();
    }

    private async Task RestoreBiosAsync()
    {
        if (_client is not null)
        {
            await _client.RestoreFanDefaultsAsync().ConfigureAwait(true);
        }
    }

    private void ChangeSkin(SkinId skin)
    {
        _config.Skin = skin;
        ThemeManager.ApplySkin(skin);
        _ = _client?.UpdateConfigAsync(_config);
        RefreshFastOnce();
    }

    private void ApplySurfaces(SurfaceConfig surfaces)
    {
        if (surfaces.ShowFloatingWidget)
        {
            if (_floatingWidget is null)
            {
                _floatingWidget = new FloatingWidgetWindow(surfaces, (x, y) =>
                {
                    _config.Surfaces.WidgetX = x;
                    _config.Surfaces.WidgetY = y;
                    _ = _client?.UpdateConfigAsync(_config);
                });
                _floatingWidget.Show();
            }
            else
            {
                _floatingWidget.ApplyConfig(surfaces);
            }
        }
        else if (_floatingWidget is not null)
        {
            _floatingWidget.Close();
            _floatingWidget = null;
        }

        if (surfaces.ShowTaskbarStrip)
        {
            if (_taskbarStrip is null)
            {
                _taskbarStrip = new TaskbarStripWindow(surfaces.TaskbarOffsetX);
                _taskbarStrip.Show();
            }
            else
            {
                _taskbarStrip.UpdateOffset(surfaces.TaskbarOffsetX);
            }
        }
        else if (_taskbarStrip is not null)
        {
            _taskbarStrip.Close();
            _taskbarStrip = null;
        }

        if (surfaces.ShowGameHud)
        {
            if (_gameHud is null)
            {
                _gameHud = new GameHudWindow(surfaces);
                _gameHud.Show();
            }
            else
            {
                _gameHud.ApplyConfig(surfaces);
            }
        }
        else if (_gameHud is not null)
        {
            _gameHud.Close();
            _gameHud = null;
        }

        UpdateFastTimerCadence();
    }

    private void ExitUiOnly()
    {
        if (_exiting) return;
        _exiting = true;
        _fastTimer?.Stop();
        _slowTimer?.Stop();
        _uiPipeCts?.Cancel();
        _floatingWidget?.Close();
        _taskbarStrip?.Close();
        _gameHud?.Close();
        _monitorWall?.Close();
        _mainWindow?.Close();
        _client?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
