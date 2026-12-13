using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using WinMon.Contracts.Ipc;

namespace WinMon.Contracts.Runtime;

public static class MemoryTrimHelper
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        nint dwMinimumWorkingSetSize,
        nint dwMaximumWorkingSetSize);

    public static void TrimCurrentProcessWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            using var proc = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(proc.Handle, -1, -1);
        }
        catch
        {
            // Best effort working-set trim
        }
    }
}

public static class ElevationHelper
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }
}

public sealed class ProcessCpuTracker
{
    private readonly Dictionary<int, (TimeSpan Cpu, long TickMs)> _prev = new();

    public double SampleCpuPercent(Process proc, long nowMs)
    {
        try
        {
            var cpu = proc.TotalProcessorTime;
            var pid = proc.Id;
            if (_prev.TryGetValue(pid, out var last) && nowMs > last.TickMs)
            {
                var elapsedMs = nowMs - last.TickMs;
                var deltaCpuMs = (cpu - last.Cpu).TotalMilliseconds;
                _prev[pid] = (cpu, nowMs);
                var pct = (deltaCpuMs / (elapsedMs * Environment.ProcessorCount)) * 100.0;
                return Math.Clamp(pct, 0.0, 100.0);
            }
            _prev[pid] = (cpu, nowMs);
        }
        catch
        {
            // Process may have exited
        }
        return 0.0;
    }

    public void Remove(int pid) => _prev.Remove(pid);
}

public sealed class WorkerCommandArgs
{
    public string PipeName { get; init; } = string.Empty;
    public int SupervisorPid { get; init; }
    public int SampleIntervalMs { get; init; } = 1000;

    public static WorkerCommandArgs Parse(string[] args, string defaultPipeName, int defaultSampleMs)
    {
        var pipe = defaultPipeName;
        var supPid = 0;
        var sampleMs = defaultSampleMs;

        for (var i = 0; i < args.Length - 1; i++)
        {
            switch (args[i])
            {
                case "--pipe":
                    pipe = args[i + 1];
                    i++;
                    break;
                case "--supervisor-pid":
                    if (int.TryParse(args[i + 1], out var parsedPid))
                        supPid = parsedPid;
                    i++;
                    break;
                case "--sample-ms":
                    if (int.TryParse(args[i + 1], out var parsedMs) && parsedMs >= 250)
                        sampleMs = parsedMs;
                    i++;
                    break;
            }
        }

        return new WorkerCommandArgs
        {
            PipeName = pipe,
            SupervisorPid = supPid,
            SampleIntervalMs = sampleMs
        };
    }
}

public static class SupervisorWatchdog
{
    public static void Start(int supervisorPid, CancellationTokenSource shutdownCts)
    {
        if (supervisorPid <= 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                using var proc = Process.GetProcessById(supervisorPid);
                await proc.WaitForExitAsync(shutdownCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Parent already exited or inaccessible
            }

            if (!shutdownCts.IsCancellationRequested)
            {
                shutdownCts.Cancel();
            }
        }, CancellationToken.None);
    }
}

public static class PipeServerRunner
{
    public static PipeSecurity CreateRestrictedPipeSecurity()
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        using var identity = WindowsIdentity.GetCurrent();
        var currentUserSid = identity.User;
        if (currentUserSid is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                currentUserSid,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }
        else
        {
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));

        return security;
    }

    public static async Task RunAsync(
        string pipeName,
        Func<IpcRequest, CancellationToken, Task<IpcResponse>> handler,
        CancellationToken ct)
    {
        var pipeSecurity = CreateRestrictedPipeSecurity();

        while (!ct.IsCancellationRequested)
        {
            var server = NamedPipeServerStreamAcl.Create(
                pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                inBufferSize: 0,
                outBufferSize: 0,
                pipeSecurity: pipeSecurity,
                inheritability: HandleInheritability.None,
                additionalAccessRights: 0);

            try
            {
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = HandleClientAsync(server, handler, ct);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task HandleClientAsync(
        NamedPipeServerStream server,
        Func<IpcRequest, CancellationToken, Task<IpcResponse>> handler,
        CancellationToken ct)
    {
        await using (server)
        {
            try
            {
                var req = await PipeFraming.ReadMessageAsync(server, WinMonJsonContext.Default.IpcRequest, ct).ConfigureAwait(false);
                if (req is null)
                {
                    return;
                }

                var resp = await handler(req, ct).ConfigureAwait(false);
                await PipeFraming.WriteMessageAsync(server, resp, WinMonJsonContext.Default.IpcResponse, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                try
                {
                    await PipeFraming.WriteMessageAsync(server, IpcResponse.Fail(ex.Message), WinMonJsonContext.Default.IpcResponse, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore broken pipe
                }
            }
        }
    }
}
