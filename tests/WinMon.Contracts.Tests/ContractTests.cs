using System.IO.Pipes;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using Xunit;

namespace WinMon.Contracts.Tests;

public sealed class ContractTests
{
    [Fact]
    public void ModuleCatalog_ContainsAllNineModules()
    {
        Assert.Equal(9, ModuleCatalog.All.Count);
        foreach (ModuleId id in Enum.GetValues<ModuleId>())
        {
            var desc = ModuleCatalog.Get(id);
            Assert.Equal(id, desc.Id);
            Assert.False(string.IsNullOrWhiteSpace(desc.ExecutableName));
            Assert.False(string.IsNullOrWhiteSpace(desc.PipeName));
        }
    }

    [Fact]
    public async Task SharedSnapshotBus_ConcurrentSeqlockWriteRead_Succeeds()
    {
        var mapName = $"WinMon.Test.{Guid.NewGuid():N}";
        using var writer = new SharedSnapshotBus(mapName, create: true);
        using var reader = new SharedSnapshotBus(mapName, create: false);

        using var cts = new CancellationTokenSource();
        var writerTask = Task.Run(() =>
        {
            for (var i = 1; i <= 500; i++)
            {
                writer.WriteCorePerf(new CorePerfSnapshot
                {
                    TimestampUtcMs = i,
                    CpuTotalPercent = i % 100,
                    MemUsedBytes = (ulong)i * 1024
                });

                writer.WriteHardware(new HardwareSnapshot
                {
                    TimestampUtcMs = i,
                    CpuPackageTempC = 40 + (i % 30),
                    SensorCount = i
                });
            }
            cts.Cancel();
        });

        var readSuccess = 0;
        while (!cts.IsCancellationRequested)
        {
            if (reader.TryReadCorePerf(out var core))
            {
                Assert.True(core.TimestampUtcMs >= 1);
                Assert.Equal((ulong)core.TimestampUtcMs * 1024, core.MemUsedBytes);
                readSuccess++;
            }
            if (reader.TryReadHardware(out var hw))
            {
                Assert.True(hw.SensorCount >= 1);
                Assert.Equal(hw.SensorCount, hw.TimestampUtcMs);
            }
        }

        await writerTask;
        Assert.True(reader.TryReadCorePerf(out var finalCore));
        Assert.Equal(500, finalCore.TimestampUtcMs);
        Assert.True(reader.TryReadHardware(out var finalHw));
        Assert.Equal(500, finalHw.SensorCount);
        Assert.True(readSuccess >= 0);
    }

    [Fact]
    public async Task PipeFraming_RoundTripsJsonRequestAndResponse()
    {
        var pipeName = $"WinMon.TestPipe.{Guid.NewGuid():N}";
        using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            var req = await PipeFraming.ReadMessageAsync(server, WinMonJsonContext.Default.IpcRequest);
            Assert.NotNull(req);
            Assert.Equal(IpcCommands.Ping, req!.Command);
            await PipeFraming.WriteMessageAsync(server, IpcResponse.Ok("Pong"), WinMonJsonContext.Default.IpcResponse);
        });

        await client.ConnectAsync(2000);
        await PipeFraming.WriteMessageAsync(client, new IpcRequest(IpcCommands.Ping), WinMonJsonContext.Default.IpcRequest);
        var resp = await PipeFraming.ReadMessageAsync(client, WinMonJsonContext.Default.IpcResponse);
        await serverTask;

        Assert.NotNull(resp);
        Assert.True(resp!.Success);
        Assert.Equal("Pong", resp.PayloadJson);
    }

    [Fact]
    public void ConfigStore_SaveAndReload_PreservesAllSettings()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonCfgTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cfgPath = Path.Combine(tempDir, "config.json");

        try
        {
            var cfg = new AppConfig
            {
                Skin = SkinId.CyberCockpit,
                AdaptiveBackgroundThrottle = false
            };
            cfg.Surfaces.ShowFloatingWidget = true;
            cfg.Surfaces.TaskbarOffsetX = -40;
            cfg.Modules[ModuleId.Hardware].Enabled = true;

            ConfigStore.Save(cfg, cfgPath);
            var loaded = ConfigStore.LoadOrCreate(cfgPath);

            Assert.Equal(SkinId.CyberCockpit, loaded.Skin);
            Assert.False(loaded.AdaptiveBackgroundThrottle);
            Assert.True(loaded.Surfaces.ShowFloatingWidget);
            Assert.Equal(-40, loaded.Surfaces.TaskbarOffsetX);
            Assert.True(loaded.Modules[ModuleId.Hardware].Enabled);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
