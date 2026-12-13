using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using WinMon.Contracts.Config;
using WinMon.Contracts.Hardware;
using WinMon.Contracts.Ipc;
using WinMon.Contracts.Modules;
using WinMon.Contracts.Runtime;
using Xunit;

namespace WinMon.Contracts.Tests;

public sealed class HardeningTests
{
    [Fact]
    public async Task ConfigStore_ConcurrentReadersAndWriters_NeverResetUserCustomizations()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonCfgStress_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cfgPath = Path.Combine(tempDir, "config.json");

        const string customToken = "custom-token-0123456789abcdef";
        const int customPort = 9345;

        try
        {
            var initial = new AppConfig
            {
                Skin = SkinId.CyberCockpit,
                Language = "en-US",
                AdaptiveBackgroundThrottle = false
            };
            initial.Surfaces.ShowFloatingWidget = true;
            initial.Surfaces.TaskbarOffsetX = 42;
            initial.WebMirror.Port = customPort;
            initial.WebMirror.AccessToken = customToken;
            initial.Modules[ModuleId.Hardware].Enabled = true;

            ConfigStore.Save(initial, cfgPath);

            var writerTasks = Enumerable.Range(0, 6).Select(workerIdx => Task.Run(() =>
            {
                for (var iter = 0; iter < 20; iter++)
                {
                    var next = new AppConfig
                    {
                        Skin = SkinId.CyberCockpit,
                        Language = "en-US",
                        AdaptiveBackgroundThrottle = false
                    };
                    next.Surfaces.ShowFloatingWidget = true;
                    next.Surfaces.TaskbarOffsetX = (workerIdx * 100) + iter + 1;
                    next.WebMirror.Port = customPort;
                    next.WebMirror.AccessToken = customToken;
                    next.Modules[ModuleId.Hardware].Enabled = true;

                    ConfigStore.Save(next, cfgPath);
                }
            })).ToArray();

            var readerTasks = Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            {
                for (var iter = 0; iter < 30; iter++)
                {
                    var loaded = ConfigStore.LoadOrCreate(cfgPath);
                    Assert.Equal(SkinId.CyberCockpit, loaded.Skin);
                    Assert.Equal("en-US", loaded.Language);
                    Assert.False(loaded.AdaptiveBackgroundThrottle);
                    Assert.True(loaded.Surfaces.ShowFloatingWidget);
                    Assert.True(loaded.Surfaces.TaskbarOffsetX > 0);
                    Assert.Equal(customPort, loaded.WebMirror.Port);
                    Assert.Equal(customToken, loaded.WebMirror.AccessToken);
                    Assert.Equal("127.0.0.1", loaded.WebMirror.BindAddress);
                    Assert.True(loaded.Modules[ModuleId.Hardware].Enabled);
                }
            })).ToArray();

            await Task.WhenAll(writerTasks.Concat(readerTasks));

            Assert.Empty(Directory.GetFiles(tempDir, "*.corrupt.*.bak"));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));

            var finalCfg = ConfigStore.LoadOrCreate(cfgPath);
            Assert.Equal(SkinId.CyberCockpit, finalCfg.Skin);
            Assert.Equal(customToken, finalCfg.WebMirror.AccessToken);
            Assert.Equal(customPort, finalCfg.WebMirror.Port);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigStore_CorruptJson_BacksUpCorruptFileAndRestoresDefaults()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonCfgCorrupt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cfgPath = Path.Combine(tempDir, "config.json");
        const string corruptJson = "{ \"skin\": \"INVALID_TRUNCATED_JSON";

        try
        {
            File.WriteAllText(cfgPath, corruptJson);

            var recovered = ConfigStore.LoadOrCreate(cfgPath);

            var backups = Directory.GetFiles(tempDir, "config.json.corrupt.*.bak");
            var backupPath = Assert.Single(backups);
            Assert.Equal(corruptJson, File.ReadAllText(backupPath));

            Assert.Equal(SkinId.PrecisionDark, recovered.Skin);
            Assert.Equal("127.0.0.1", recovered.WebMirror.BindAddress);
            Assert.False(recovered.Automation.AllowRunScript);
            Assert.Empty(recovered.Automation.AllowedScriptDirectories);
            Assert.Equal(ModuleCatalog.All.Count, recovered.Modules.Count);

            var reloaded = ConfigStore.LoadOrCreate(cfgPath);
            Assert.Equal(recovered.WebMirror.AccessToken, reloaded.WebMirror.AccessToken);
            Assert.Single(Directory.GetFiles(tempDir, "config.json.corrupt.*.bak"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SecurityDefaults_AndNewIpcDtos_RoundTripCleanly()
    {
        var defaults = new AppConfig();
        Assert.Equal("127.0.0.1", defaults.WebMirror.BindAddress);
        Assert.False(defaults.Automation.AllowRunScript);
        Assert.NotNull(defaults.Automation.AllowedScriptDirectories);
        Assert.Empty(defaults.Automation.AllowedScriptDirectories);
        Assert.False(string.IsNullOrWhiteSpace(defaults.WebMirror.AccessToken));

        // Blank bind address in persisted config must normalize back to loopback
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinMonCfgDefaults_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cfgPath = Path.Combine(tempDir, "config.json");
        try
        {
            defaults.WebMirror.BindAddress = "   ";
            ConfigStore.Save(defaults, cfgPath);
            var loaded = ConfigStore.LoadOrCreate(cfgPath);
            Assert.Equal("127.0.0.1", loaded.WebMirror.BindAddress);
            Assert.False(loaded.Automation.AllowRunScript);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        // CoreDetailsDto with GpuModel round-trip
        var coreDetails = new CoreDetailsDto(
            TimestampUtcMs: 1_700_000_000_000L,
            CpuModel: "AMD Ryzen 7 7800X3D",
            CoreLoads: [12.5f, 34.0f, 55.5f, 18.0f],
            Disks: [new LogicalDiskDto("C:", "System", "NTFS", 1_000_000_000_000UL, 420_000_000_000UL)],
            Adapters: [new NetworkAdapterDto("Ethernet", "Intel I225-V", "Up", 2_500_000_000UL, 1024, 2048, 10_000, 20_000)],
            GpuModel: "NVIDIA GeForce RTX 4080");

        var coreJson = JsonSerializer.Serialize(coreDetails, WinMonJsonContext.Default.CoreDetailsDto);
        var coreRoundTrip = JsonSerializer.Deserialize(coreJson, WinMonJsonContext.Default.CoreDetailsDto);
        Assert.NotNull(coreRoundTrip);
        Assert.Equal("AMD Ryzen 7 7800X3D", coreRoundTrip!.CpuModel);
        Assert.Equal("NVIDIA GeForce RTX 4080", coreRoundTrip.GpuModel);
        Assert.Equal(4, coreRoundTrip.CoreLoads.Length);

        // Legacy CoreDetailsDto payload without gpuModel remains backwards-compatible
        const string legacyCoreJson = "{\"timestampUtcMs\":1234,\"cpuModel\":\"Test CPU\",\"coreLoads\":[10.0],\"disks\":[],\"adapters\":[]}";
        var legacyRoundTrip = JsonSerializer.Deserialize(legacyCoreJson, WinMonJsonContext.Default.CoreDetailsDto);
        Assert.NotNull(legacyRoundTrip);
        Assert.Equal(string.Empty, legacyRoundTrip!.GpuModel);

        // ShowNotificationRequest round-trip
        Assert.Equal("ShowNotification", IpcCommands.ShowNotification);
        var notif = new ShowNotificationRequest("CPU 高温告警", "CPU 封装温度达到 92°C", "critical");
        var notifJson = JsonSerializer.Serialize(notif, WinMonJsonContext.Default.ShowNotificationRequest);
        var notifRoundTrip = JsonSerializer.Deserialize(notifJson, WinMonJsonContext.Default.ShowNotificationRequest);
        Assert.NotNull(notifRoundTrip);
        Assert.Equal(notif, notifRoundTrip);
    }

    [Fact]
    public void SharedSnapshotBus_WriterRestart_ContinuesSequenceMonotonicallyWithoutReset()
    {
        var mapName = $@"Local\WinMon.Test.{Guid.NewGuid():N}";

        var writer1 = new SharedSnapshotBus(mapName, create: true, readOnly: false);
        using var reader = new SharedSnapshotBus(mapName, create: false, readOnly: true);

        try
        {
            writer1.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 101, CpuTotalPercent = 15f });
            writer1.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 102, CpuTotalPercent = 25f });
            writer1.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 103, CpuTotalPercent = 35f });

            writer1.WriteHardware(new HardwareSnapshot { TimestampUtcMs = 201, CpuPackageTempC = 55f, SensorCount = 12 });
            writer1.WriteHardware(new HardwareSnapshot { TimestampUtcMs = 202, CpuPackageTempC = 60f, SensorCount = 14 });
        }
        finally
        {
            writer1.Dispose();
        }

        Assert.True(reader.TryReadCorePerf(out var beforeCore));
        Assert.Equal(6, beforeCore.Sequence);
        Assert.Equal(103, beforeCore.TimestampUtcMs);

        Assert.True(reader.TryReadHardware(out var beforeHw));
        Assert.Equal(4, beforeHw.Sequence);
        Assert.Equal(14, beforeHw.SensorCount);

        // Reopen a fresh writer on the existing MMF while reader holds the kernel section open
        using (var writer2 = new SharedSnapshotBus(mapName, create: true, readOnly: false))
        {
            writer2.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 104, CpuTotalPercent = 45f });
            writer2.WriteHardware(new HardwareSnapshot { TimestampUtcMs = 203, CpuPackageTempC = 65f, SensorCount = 16 });
        }

        Assert.True(reader.TryReadCorePerf(out var afterCore));
        Assert.True(afterCore.Sequence > beforeCore.Sequence);
        Assert.Equal(8, afterCore.Sequence);
        Assert.Equal(104, afterCore.TimestampUtcMs);
        Assert.Equal(45f, afterCore.CpuTotalPercent, 1);

        Assert.True(reader.TryReadHardware(out var afterHw));
        Assert.True(afterHw.Sequence > beforeHw.Sequence);
        Assert.Equal(6, afterHw.Sequence);
        Assert.Equal(203, afterHw.TimestampUtcMs);
        Assert.Equal(16, afterHw.SensorCount);

        // Opening with create: false also resumes monotonically
        using (var writer3 = new SharedSnapshotBus(mapName, create: false, readOnly: false))
        {
            writer3.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 105, CpuTotalPercent = 55f });
        }

        Assert.True(reader.TryReadCorePerf(out var finalCore));
        Assert.Equal(10, finalCore.Sequence);
        Assert.Equal(105, finalCore.TimestampUtcMs);
    }

    [Fact]
    public void SharedSnapshotBus_ReadOnlyBus_ReadsLatestSnapshotAndThrowsOnWrite()
    {
        var mapName = $@"Local\WinMon.Test.{Guid.NewGuid():N}";

        // Even when created by a read-only consumer first (create: true, readOnly: true),
        // a writer can still map ReadWrite and publish snapshots.
        using var creatorReadOnly = new SharedSnapshotBus(mapName, create: true, readOnly: true);
        using var writer = new SharedSnapshotBus(mapName, create: false, readOnly: false);
        using var openReadOnly = new SharedSnapshotBus(mapName, create: false, readOnly: true);

        Assert.True(creatorReadOnly.IsReadOnly);
        Assert.False(writer.IsReadOnly);
        Assert.True(openReadOnly.IsReadOnly);

        writer.WriteCorePerf(new CorePerfSnapshot
        {
            TimestampUtcMs = 9001,
            CpuTotalPercent = 63.5f,
            Gpu3DPercent = 48.0f
        });
        writer.WriteHardware(new HardwareSnapshot
        {
            TimestampUtcMs = 9002,
            CpuPackageTempC = 71.5f,
            GpuCoreTempC = 64.0f,
            SensorCount = 28
        });

        Assert.True(creatorReadOnly.TryReadCorePerf(out var roCore1));
        Assert.Equal(9001, roCore1.TimestampUtcMs);
        Assert.Equal(63.5f, roCore1.CpuTotalPercent, 1);
        Assert.Equal(48.0f, roCore1.Gpu3DPercent, 1);

        Assert.True(openReadOnly.TryReadHardware(out var roHw1));
        Assert.Equal(9002, roHw1.TimestampUtcMs);
        Assert.Equal(71.5f, roHw1.CpuPackageTempC, 1);
        Assert.Equal(28, roHw1.SensorCount);

        Assert.Throws<InvalidOperationException>(() =>
            creatorReadOnly.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 1 }));
        Assert.Throws<InvalidOperationException>(() =>
            creatorReadOnly.WriteHardware(new HardwareSnapshot { TimestampUtcMs = 1 }));
        Assert.Throws<InvalidOperationException>(() =>
            openReadOnly.WriteCorePerf(new CorePerfSnapshot { TimestampUtcMs = 2 }));
        Assert.Throws<InvalidOperationException>(() =>
            openReadOnly.WriteHardware(new HardwareSnapshot { TimestampUtcMs = 2 }));

        // Verify snapshots remained intact after rejected writes
        Assert.True(openReadOnly.TryReadCorePerf(out var roCoreAfter));
        Assert.Equal(9001, roCoreAfter.TimestampUtcMs);
        Assert.True(creatorReadOnly.TryReadHardware(out var roHwAfter));
        Assert.Equal(9002, roHwAfter.TimestampUtcMs);
    }

    [Fact]
    public void PipeServerRunner_CreateRestrictedPipeSecurity_AllowsOnlyOwnerAdminSystem()
    {
        var security = PipeServerRunner.CreateRestrictedPipeSecurity();

        Assert.True(security.AreAccessRulesProtected);

        var rules = security
            .GetAccessRules(includeExplicit: true, includeInherited: false, targetType: typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>()
            .ToList();

        using var identity = WindowsIdentity.GetCurrent();
        var ownerSid = identity.User ?? new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var localSystemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

        var allowedSids = new HashSet<SecurityIdentifier>
        {
            ownerSid,
            adminsSid,
            localSystemSid
        };

        var forbiddenSids = new[]
        {
            new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            new SecurityIdentifier(WellKnownSidType.AnonymousSid, null)
        };

        Assert.Equal(allowedSids.Count, rules.Count);

        var grantedSids = new HashSet<SecurityIdentifier>();
        foreach (var rule in rules)
        {
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(PipeAccessRights.FullControl, rule.PipeAccessRights);

            var sid = Assert.IsType<SecurityIdentifier>(rule.IdentityReference);
            Assert.Contains(sid, allowedSids);
            grantedSids.Add(sid);
        }

        Assert.True(allowedSids.SetEquals(grantedSids));

        foreach (var forbidden in forbiddenSids)
        {
            Assert.DoesNotContain(forbidden, grantedSids);
        }
    }

    [Fact]
    public void FanCurveEvaluator_CustomEditedPoints_InterpolatesAndClampsProperly()
    {
        // Unsorted custom user-edited points including out-of-range percentages
        var customPoints = new List<FanCurvePoint>
        {
            new(75f, 85f),
            new(30f, -5f),
            new(55f, 45f),
            new(90f, 120f)
        };

        // Below lowest point -> clamped to [0, 100]
        Assert.Equal(0f, FanCurveEvaluator.InterpolateCurve(customPoints, 20f), 1);
        Assert.Equal(0f, FanCurveEvaluator.InterpolateCurve(customPoints, 30f), 1);

        // Midpoint between (30, -5) and (55, 45): raw midpoint is 20 -> clamped to 20
        Assert.Equal(20f, FanCurveEvaluator.InterpolateCurve(customPoints, 42.5f), 1);

        // Midpoint between (55, 45) and (75, 85) -> 65
        Assert.Equal(65f, FanCurveEvaluator.InterpolateCurve(customPoints, 65f), 1);

        // Above highest point -> clamped to 100
        Assert.Equal(100f, FanCurveEvaluator.InterpolateCurve(customPoints, 90f), 1);
        Assert.Equal(100f, FanCurveEvaluator.InterpolateCurve(customPoints, 105f), 1);

        // Duplicate temperature point should not produce NaN
        var dupPoints = new List<FanCurvePoint> { new(50f, 30f), new(50f, 70f), new(80f, 100f) };
        var dupVal = FanCurveEvaluator.InterpolateCurve(dupPoints, 50f);
        Assert.False(float.IsNaN(dupVal));
        Assert.InRange(dupVal, 0f, 100f);

        // Empty curve falls back safely to 50%
        Assert.Equal(50f, FanCurveEvaluator.InterpolateCurve([], 60f), 1);
    }

    [Fact]
    public void FanCurveEvaluator_CustomCurve_EnforcesRateLimitHysteresisAndOverheatLifecycle()
    {
        var rule = new FanCurveRule
        {
            ControlId = "fan-cpu-1",
            TempSource = "CPU",
            Enabled = true,
            HysteresisC = 4f,
            MaxStepPerSec = 10f,
            Points =
            [
                new(35f, 20f),
                new(55f, 40f),
                new(75f, 80f),
                new(85f, 95f)
            ]
        };

        var state = new FanCurveChannelState();

        // Initial sample sets effective temp and jumps immediately to curve point (55C -> 40%)
        var p0 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 55f, 92f, 80f, 1.0);
        Assert.Equal(40f, p0, 1);

        // Rising to 75C (target 80%) is slew-limited by MaxStepPerSec (10%/s * 1s = +10%)
        var p1 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 75f, 92f, 80f, 1.0);
        Assert.Equal(50f, p1, 1);

        var p2 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 75f, 92f, 80f, 2.0);
        Assert.Equal(70f, p2, 1);

        var p3 = FanCurveEvaluator.EvaluateNextPercent(state, rule, 75f, 92f, 80f, 2.0);
        Assert.Equal(80f, p3, 1);

        // Temperature drop of 3C (< 4C hysteresis) holds effective temp at 75C -> stays at 80%
        var pHold = FanCurveEvaluator.EvaluateNextPercent(state, rule, 72f, 92f, 80f, 1.0);
        Assert.Equal(80f, pHold, 1);

        // Drop of 5C (>= 4C hysteresis -> 70C -> target 70%) drops by MaxStepPerSec (10%)
        var pDrop = FanCurveEvaluator.EvaluateNextPercent(state, rule, 70f, 92f, 80f, 1.0);
        Assert.Equal(70f, pDrop, 1);

        // Transient overheat spike (< 3s) does NOT latch override and resets accumulator on dip
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 94f, 92f, 80f, 1.0);
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 94f, 92f, 80f, 1.0);
        Assert.False(state.OverheatOverrideActive);
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 82f, 92f, 80f, 1.0);
        Assert.Equal(0.0, state.OverheatAccumulatedSec, 3);
        Assert.False(state.OverheatOverrideActive);

        // Sustained overheat >= 3.0s immediately forces 100% bypassing MaxStepPerSec
        FanCurveEvaluator.EvaluateNextPercent(state, rule, 93f, 92f, 80f, 1.5);
        Assert.False(state.OverheatOverrideActive);
        var pOverheat = FanCurveEvaluator.EvaluateNextPercent(state, rule, 93f, 92f, 80f, 1.5);
        Assert.True(state.OverheatOverrideActive);
        Assert.Equal(100f, pOverheat, 1);

        // Still locked at 100% at exact release threshold (requires strictly < overheatReleaseC)
        var pAtRelease = FanCurveEvaluator.EvaluateNextPercent(state, rule, 80f, 92f, 80f, 1.0);
        Assert.True(state.OverheatOverrideActive);
        Assert.Equal(100f, pAtRelease, 1);

        // Drops strictly below 80C -> releases override and ramps down at MaxStepPerSec (100% -> 90%)
        var pReleased = FanCurveEvaluator.EvaluateNextPercent(state, rule, 75f, 92f, 80f, 1.0);
        Assert.False(state.OverheatOverrideActive);
        Assert.Equal(90f, pReleased, 1);
    }
}
