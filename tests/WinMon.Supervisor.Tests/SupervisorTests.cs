using System.Diagnostics;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Supervisor;
using Xunit;

namespace WinMon.Supervisor.Tests;

public sealed class SupervisorTests
{
    [Fact]
    public async Task ModuleManager_StartsAndStopsCorePerfWithinSla()
    {
        var testRoot = AppContext.BaseDirectory;
        var corePerfExe = Path.GetFullPath(Path.Combine(
            testRoot, "..", "..", "..", "..", "..", "src", "WinMon.Workers.CorePerf", "bin",
            GetBuildConfigName(), "net8.0-windows", "WinMon.Workers.CorePerf.exe"));

        // Ensure worker binary is built and staged in a temp worker dir for isolated test
        Assert.True(File.Exists(corePerfExe), $"Expected CorePerf worker at {corePerfExe}");

        var workerDir = Path.GetDirectoryName(corePerfExe)!;
        var tempCfgPath = Path.Combine(Path.GetTempPath(), $"WinMonSupTest_{Guid.NewGuid():N}", "config.json");

        try
        {
            var cfg = new AppConfig();
            cfg.Modules[ModuleId.CorePerf].Enabled = true;
            ConfigStore.Save(cfg, tempCfgPath);

            using var bus = new SharedSnapshotBus(create: true);
            await using var manager = new ModuleManager(tempCfgPath, workerDir);

            await manager.StartEnabledModulesAsync();
            var stateRunning = manager.GetSystemState();
            var coreStatus = stateRunning.Modules.First(m => m.ModuleId == ModuleId.CorePerf);
            Assert.Equal(ModuleState.Running, coreStatus.State);
            Assert.True(coreStatus.Pid > 0);

            var workerPid = coreStatus.Pid;

            // Allow CorePerf to write at least one snapshot
            CorePerfSnapshot snap = default;
            var gotSnapshot = false;
            for (var i = 0; i < 25; i++)
            {
                if (bus.TryReadCorePerf(out snap) && snap.MemTotalBytes > 0 && snap.CoreCount >= 1)
                {
                    gotSnapshot = true;
                    break;
                }
                await Task.Delay(150);
            }
            Assert.True(gotSnapshot, "Expected valid CorePerf snapshot in shared memory");
            Assert.True(snap.MemTotalBytes > 0);
            Assert.True(snap.CoreCount >= 1);

            // PERF-02: Stopping module must terminate process in <= 3.0s
            var sw = Stopwatch.StartNew();
            var stopped = await manager.SetModuleEnabledAsync(ModuleId.CorePerf, false);
            sw.Stop();

            Assert.Equal(ModuleState.Disabled, stopped.State);
            Assert.Equal(0, stopped.Pid);
            Assert.Equal(0, stopped.WorkingSetBytes);
            Assert.True(sw.Elapsed.TotalSeconds <= 3.0, $"Worker stop took {sw.Elapsed.TotalSeconds:F2}s");
            Assert.Throws<ArgumentException>(() => Process.GetProcessById(workerPid));
        }
        finally
        {
            var dir = Path.GetDirectoryName(tempCfgPath);
            if (dir is not null && Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private static string GetBuildConfigName()
    {
#if DEBUG
        return "Debug";
#else
        return "Release";
#endif
    }
}
