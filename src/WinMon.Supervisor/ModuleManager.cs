using System.Diagnostics;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;

namespace WinMon.Supervisor;

public sealed class ModuleManager : IAsyncDisposable
{
    private sealed class ModuleEntry
    {
        public required ModuleDescriptor Descriptor { get; init; }
        public Process? Process { get; set; }
        public ModuleState State { get; set; } = ModuleState.Disabled;
        public bool Enabled { get; set; }
        public int Pid { get; set; }
        public long WorkingSetBytes { get; set; }
        public long PrivateMemoryBytes { get; set; }
        public double CpuPercent { get; set; }
        public int SampleIntervalMs { get; set; }
        public string StatusMessage { get; set; } = "已停止";
        public long LastHeartbeatUtcMs { get; set; }
        public long LastFanResetTickMs;
        public Queue<DateTime> RecentRestarts { get; } = new();
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    private readonly string? _configPath;
    private readonly string _workerDirectory;
    private readonly Dictionary<ModuleId, ModuleEntry> _entries = new();
    private readonly ProcessCpuTracker _cpuTracker = new();
    private readonly object _configLock = new();
    private AppConfig _config;
    private bool _dashboardOpen;
    private ProcessResourceDto _supervisorStats = new("WinMon.Supervisor", Environment.ProcessId, 0, 0, 0);

    public ModuleManager(string? configPath = null, string? workerDirectory = null)
    {
        _configPath = configPath;
        _workerDirectory = workerDirectory ?? AppContext.BaseDirectory;
        _config = ConfigStore.LoadOrCreate(_configPath);

        foreach (var desc in ModuleCatalog.All)
        {
            var userCfg = _config.Modules[desc.Id];
            _entries[desc.Id] = new ModuleEntry
            {
                Descriptor = desc,
                Enabled = userCfg.Enabled,
                SampleIntervalMs = userCfg.SampleIntervalMs > 0 ? userCfg.SampleIntervalMs : desc.DefaultSampleMs,
                StatusMessage = userCfg.Enabled ? "等待启动" : "已停止"
            };
        }
    }

    public AppConfig GetConfigSnapshot()
    {
        lock (_configLock)
        {
            return _config.Clone();
        }
    }

    public async Task StartEnabledModulesAsync(CancellationToken ct = default)
    {
        foreach (var desc in ModuleCatalog.All)
        {
            if (_entries[desc.Id].Enabled)
            {
                await StartModuleInternalAsync(desc.Id, ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<ModuleStatusDto> SetModuleEnabledAsync(ModuleId id, bool enabled, CancellationToken ct = default)
    {
        var entry = _entries[id];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            entry.Enabled = enabled;
            lock (_configLock)
            {
                _config.Modules[id].Enabled = enabled;
                ConfigStore.Save(_config, _configPath);
            }

            if (enabled)
            {
                await StartModuleLockedAsync(entry, ct).ConfigureAwait(false);
            }
            else
            {
                await StopModuleLockedAsync(entry).ConfigureAwait(false);
            }

            return ToDto(entry);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public async Task SetUiPresenceAsync(bool dashboardOpen, CancellationToken ct = default)
    {
        _dashboardOpen = dashboardOpen;
        var cfg = GetConfigSnapshot();
        if (!cfg.AdaptiveBackgroundThrottle)
        {
            return;
        }

        await ApplyAdaptiveSampleRateAsync(ModuleId.CorePerf, dashboardOpen ? cfg.Modules[ModuleId.CorePerf].SampleIntervalMs : Math.Max(cfg.Modules[ModuleId.CorePerf].SampleIntervalMs, 2000), ct).ConfigureAwait(false);
        await ApplyAdaptiveSampleRateAsync(ModuleId.Hardware, dashboardOpen ? cfg.Modules[ModuleId.Hardware].SampleIntervalMs : Math.Max(cfg.Modules[ModuleId.Hardware].SampleIntervalMs, 5000), ct).ConfigureAwait(false);
    }

    public async Task UpdateConfigAsync(AppConfig newConfig, CancellationToken ct = default)
    {
        AppConfig cloned;
        lock (_configLock)
        {
            _config = newConfig.Clone();
            ConfigStore.Save(_config, _configPath);
            cloned = _config.Clone();
        }

        foreach (var desc in ModuleCatalog.All)
        {
            var entry = _entries[desc.Id];
            if (cloned.Modules.TryGetValue(desc.Id, out var modCfg))
            {
                entry.SampleIntervalMs = modCfg.SampleIntervalMs > 0 ? modCfg.SampleIntervalMs : desc.DefaultSampleMs;
                if (modCfg.Enabled != entry.Enabled)
                {
                    await SetModuleEnabledAsync(desc.Id, modCfg.Enabled, ct).ConfigureAwait(false);
                }
                else if (entry.State == ModuleState.Running || entry.State == ModuleState.Degraded)
                {
                    await ApplyAdaptiveSampleRateAsync(desc.Id, entry.SampleIntervalMs, ct).ConfigureAwait(false);
                }
            }
        }

        if (_entries[ModuleId.Hardware].State is ModuleState.Running or ModuleState.Degraded)
        {
            var fanJson = JsonSerializer.Serialize(cloned.FanControl, WinMonJsonContext.Default.FanControlConfig);
            await ProxyToWorkerAsync(ModuleId.Hardware, new IpcRequest(IpcCommands.ApplyFanConfig, fanJson), ct).ConfigureAwait(false);
        }
    }

    public async Task<string> RegenerateWebMirrorTokenAsync(CancellationToken ct = default)
    {
        var newToken = WebMirrorConfig.GenerateToken();
        lock (_configLock)
        {
            _config.WebMirror.AccessToken = newToken;
            ConfigStore.Save(_config, _configPath);
        }

        if (_entries[ModuleId.WebMirror].Enabled)
        {
            await SetModuleEnabledAsync(ModuleId.WebMirror, false, ct).ConfigureAwait(false);
            await SetModuleEnabledAsync(ModuleId.WebMirror, true, ct).ConfigureAwait(false);
        }

        return newToken;
    }

    public SystemStateDto GetSystemState()
    {
        var list = new List<ModuleStatusDto>(_entries.Count);
        foreach (var desc in ModuleCatalog.All)
        {
            list.Add(ToDto(_entries[desc.Id]));
        }

        return new SystemStateDto(
            _supervisorStats,
            list,
            GetConfigSnapshot(),
            ElevationHelper.IsAdministrator());
    }

    public async Task<IpcResponse> ProxyToWorkerAsync(ModuleId id, IpcRequest req, CancellationToken ct)
    {
        var entry = _entries[id];
        if (!entry.Enabled || (entry.State != ModuleState.Running && entry.State != ModuleState.Degraded))
        {
            return IpcResponse.Fail($"模块 {id} 未运行");
        }

        try
        {
            return await PipeFraming.SendRequestAsync(entry.Descriptor.PipeName, req, 1500, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return IpcResponse.Fail($"模块 {id} 通信失败: {ex.Message}");
        }
    }

    public async Task MonitorTickAsync(CancellationToken ct)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (var self = Process.GetCurrentProcess())
        {
            self.Refresh();
            _supervisorStats = new ProcessResourceDto(
                "WinMon.Supervisor",
                self.Id,
                self.WorkingSet64,
                self.PrivateMemorySize64,
                _cpuTracker.SampleCpuPercent(self, nowMs));
        }

        foreach (var desc in ModuleCatalog.All)
        {
            var entry = _entries[desc.Id];
            if (!entry.Enabled)
            {
                continue;
            }

            if (!await entry.Gate.WaitAsync(0, ct).ConfigureAwait(false))
            {
                continue;
            }

            try
            {
                var proc = entry.Process;
                if (proc is null || proc.HasExited)
                {
                    await HandleUnexpectedExitLockedAsync(entry, ct).ConfigureAwait(false);
                    continue;
                }

                proc.Refresh();
                entry.WorkingSetBytes = proc.WorkingSet64;
                entry.PrivateMemoryBytes = proc.PrivateMemorySize64;
                entry.CpuPercent = _cpuTracker.SampleCpuPercent(proc, nowMs);
                entry.LastHeartbeatUtcMs = nowMs;
            }
            catch
            {
                // Ignore transient process inspection race
            }
            finally
            {
                entry.Gate.Release();
            }
        }
    }

    public async Task StopAllAsync()
    {
        foreach (var desc in ModuleCatalog.All)
        {
            var entry = _entries[desc.Id];
            await entry.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await StopModuleLockedAsync(entry).ConfigureAwait(false);
            }
            finally
            {
                entry.Gate.Release();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAllAsync().ConfigureAwait(false);
        foreach (var entry in _entries.Values)
        {
            entry.Gate.Dispose();
        }
    }

    private async Task StartModuleInternalAsync(ModuleId id, CancellationToken ct)
    {
        var entry = _entries[id];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await StartModuleLockedAsync(entry, ct).ConfigureAwait(false);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private async Task StartModuleLockedAsync(ModuleEntry entry, CancellationToken ct)
    {
        if (entry.Process is { HasExited: false })
        {
            return;
        }

        var exePath = Path.Combine(_workerDirectory, entry.Descriptor.ExecutableName);
        if (!File.Exists(exePath))
        {
            entry.State = ModuleState.Degraded;
            entry.Pid = 0;
            entry.WorkingSetBytes = 0;
            entry.PrivateMemoryBytes = 0;
            entry.CpuPercent = 0;
            entry.StatusMessage = $"待里程碑 {entry.Descriptor.ImplementedMilestone} 部署";
            return;
        }

        entry.State = ModuleState.Starting;
        entry.StatusMessage = "正在启动";

        var sampleMs = entry.SampleIntervalMs;
        var cfg = GetConfigSnapshot();
        if (cfg.AdaptiveBackgroundThrottle && !_dashboardOpen)
        {
            if (entry.Descriptor.Id == ModuleId.CorePerf)
                sampleMs = Math.Max(sampleMs, 2000);
            else if (entry.Descriptor.Id == ModuleId.Hardware)
                sampleMs = Math.Max(sampleMs, 5000);
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"--pipe {entry.Descriptor.PipeName} --supervisor-pid {Environment.ProcessId} --sample-ms {sampleMs}",
            WorkingDirectory = _workerDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var proc = Process.Start(psi);
        if (proc is null)
        {
            entry.State = ModuleState.Faulted;
            entry.StatusMessage = "进程创建失败";
            return;
        }

        entry.Process = proc;
        entry.Pid = proc.Id;
        if (entry.Descriptor.Id == ModuleId.Hardware)
        {
            try
            {
                proc.EnableRaisingEvents = true;
                proc.Exited += (_, _) =>
                {
                    if (entry.Enabled && entry.State != ModuleState.Stopping)
                    {
                        _ = Task.Run(() => InvokeEmergencyFanResetAsync(entry, CancellationToken.None));
                    }
                };
            }
            catch { }
        }

        var ready = false;
        var degraded = false;
        var note = "运行中";
        for (var i = 0; i < 15 && !ct.IsCancellationRequested; i++)
        {
            if (proc.HasExited)
            {
                break;
            }

            try
            {
                var ping = await PipeFraming.SendRequestAsync(entry.Descriptor.PipeName, new IpcRequest(IpcCommands.Ping), 200, ct).ConfigureAwait(false);
                if (ping.Success)
                {
                    ready = true;
                    if (!string.IsNullOrEmpty(ping.PayloadJson) && ping.PayloadJson.Contains("DEGRADED:", StringComparison.Ordinal))
                    {
                        degraded = true;
                        note = ping.PayloadJson.Replace("DEGRADED:", string.Empty, StringComparison.Ordinal);
                    }
                    break;
                }
            }
            catch
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }

        if (proc.HasExited)
        {
            entry.State = ModuleState.Faulted;
            entry.Pid = 0;
            entry.Process.Dispose();
            entry.Process = null;
            entry.StatusMessage = $"启动退出 ({proc.ExitCode})";
            return;
        }

        proc.Refresh();
        entry.WorkingSetBytes = proc.WorkingSet64;
        entry.PrivateMemoryBytes = proc.PrivateMemorySize64;
        entry.LastHeartbeatUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        entry.State = ready ? (degraded ? ModuleState.Degraded : ModuleState.Running) : ModuleState.Running;
        entry.StatusMessage = note;
    }

    private async Task StopModuleLockedAsync(ModuleEntry entry)
    {
        var proc = entry.Process;
        if (proc is null)
        {
            entry.State = ModuleState.Disabled;
            entry.Pid = 0;
            entry.WorkingSetBytes = 0;
            entry.PrivateMemoryBytes = 0;
            entry.CpuPercent = 0;
            entry.StatusMessage = "已停止";
            return;
        }

        entry.State = ModuleState.Stopping;
        entry.StatusMessage = "正在停止";
        var oldPid = entry.Pid;

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    using var cts = new CancellationTokenSource(500);
                    await PipeFraming.SendRequestAsync(entry.Descriptor.PipeName, new IpcRequest(IpcCommands.Shutdown), 350, cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Proceed to exit wait / force kill
                }

                using var waitCts = new CancellationTokenSource(2000);
                try
                {
                    await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                        using var killWaitCts = new CancellationTokenSource(800);
                        try
                        {
                            await proc.WaitForExitAsync(killWaitCts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Best effort
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore process access race on exit
        }
        finally
        {
            _cpuTracker.Remove(oldPid);
            proc.Dispose();
            entry.Process = null;
            entry.Pid = 0;
            entry.WorkingSetBytes = 0;
            entry.PrivateMemoryBytes = 0;
            entry.CpuPercent = 0;
            entry.State = ModuleState.Disabled;
            entry.StatusMessage = "已停止";
        }

        if (entry.Descriptor.Id == ModuleId.Hardware)
        {
            await TryStopHardwareDriverServiceAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleUnexpectedExitLockedAsync(ModuleEntry entry, CancellationToken ct)
    {
        if (entry.Process is not null)
        {
            _cpuTracker.Remove(entry.Pid);
            entry.Process.Dispose();
            entry.Process = null;
        }

        if (entry.Descriptor.Id == ModuleId.Hardware)
        {
            await InvokeEmergencyFanResetAsync(entry, ct).ConfigureAwait(false);
        }

        var exePath = Path.Combine(_workerDirectory, entry.Descriptor.ExecutableName);
        if (!File.Exists(exePath))
        {
            return;
        }

        var now = DateTime.UtcNow;
        while (entry.RecentRestarts.Count > 0 && (now - entry.RecentRestarts.Peek()).TotalSeconds > 60)
        {
            entry.RecentRestarts.Dequeue();
        }

        if (entry.RecentRestarts.Count >= 3)
        {
            entry.State = ModuleState.Faulted;
            entry.Pid = 0;
            entry.WorkingSetBytes = 0;
            entry.PrivateMemoryBytes = 0;
            entry.CpuPercent = 0;
            entry.StatusMessage = "异常重启超限";
            if (entry.Descriptor.Id == ModuleId.Hardware)
            {
                await TryStopHardwareDriverServiceAsync().ConfigureAwait(false);
            }
            return;
        }

        entry.RecentRestarts.Enqueue(now);
        await StartModuleLockedAsync(entry, ct).ConfigureAwait(false);
    }

    private async Task InvokeEmergencyFanResetAsync(ModuleEntry entry, CancellationToken ct)
    {
        var nowTick = Environment.TickCount64;
        var prev = Interlocked.Read(ref entry.LastFanResetTickMs);
        if (nowTick - prev < 4000)
        {
            return;
        }
        if (Interlocked.CompareExchange(ref entry.LastFanResetTickMs, nowTick, prev) != prev)
        {
            return;
        }

        var resetExe = Path.Combine(_workerDirectory, "WinMon.FanReset.exe");
        if (!File.Exists(resetExe))
        {
            return;
        }

        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = resetExe,
                WorkingDirectory = _workerDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc is not null)
            {
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(2000);
                await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Best effort emergency restore
        }
    }

    private static async Task TryStopHardwareDriverServiceAsync()
    {
        try
        {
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

            using var timeoutCts = new CancellationTokenSource(1000);
            try
            {
                await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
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
            // Best effort: ignore if non-elevated or driver service is absent/already stopped
        }
    }

    private async Task ApplyAdaptiveSampleRateAsync(ModuleId id, int sampleMs, CancellationToken ct)
    {
        var entry = _entries[id];
        if (!entry.Enabled || (entry.State != ModuleState.Running && entry.State != ModuleState.Degraded))
        {
            return;
        }

        try
        {
            var payload = JsonSerializer.Serialize(new SetSampleRateRequest(sampleMs), WinMonJsonContext.Default.SetSampleRateRequest);
            await PipeFraming.SendRequestAsync(entry.Descriptor.PipeName, new IpcRequest(IpcCommands.SetSampleRate, payload), 400, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore transient update failure
        }
    }

    private static ModuleStatusDto ToDto(ModuleEntry e) => new(
        e.Descriptor.Id,
        e.State,
        e.Enabled,
        e.Pid,
        e.WorkingSetBytes,
        e.PrivateMemoryBytes,
        e.CpuPercent,
        e.SampleIntervalMs,
        e.StatusMessage,
        e.LastHeartbeatUtcMs);
}
