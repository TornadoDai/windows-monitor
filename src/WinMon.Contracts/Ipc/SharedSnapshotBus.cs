using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;

namespace WinMon.Contracts.Ipc;

public sealed class SharedSnapshotBus : IDisposable
{
    private readonly MemoryMappedFile _mmf;
    private readonly MemoryMappedViewAccessor _accessor;
    private long _corePerfSeq;
    private long _hardwareSeq;

    public SharedSnapshotBus(string? mapName = null, bool create = true)
    {
        var name = mapName ?? IpcConstants.SnapshotMmfName;
        _mmf = create
            ? MemoryMappedFile.CreateOrOpen(name, IpcConstants.SnapshotMmfCapacity, MemoryMappedFileAccess.ReadWrite)
            : MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
        _accessor = _mmf.CreateViewAccessor(0, IpcConstants.SnapshotMmfCapacity, MemoryMappedFileAccess.ReadWrite);
    }

    public unsafe void WriteCorePerf(CorePerfSnapshot snapshot)
    {
        var seq = Interlocked.Add(ref _corePerfSeq, 2);
        var oddSeq = seq - 1;
        byte* ptr = null;
        _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var dest = (CorePerfSnapshot*)(ptr + IpcConstants.CorePerfOffset);
            Volatile.Write(ref dest->Sequence, oddSeq);
            Thread.MemoryBarrier();
            snapshot.Sequence = oddSeq;
            *dest = snapshot;
            Thread.MemoryBarrier();
            Volatile.Write(ref dest->Sequence, seq);
        }
        finally
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public unsafe bool TryReadCorePerf(out CorePerfSnapshot snapshot)
    {
        byte* ptr = null;
        _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var src = (CorePerfSnapshot*)(ptr + IpcConstants.CorePerfOffset);
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var seq1 = Volatile.Read(ref src->Sequence);
                if (seq1 <= 0 || (seq1 & 1) != 0)
                {
                    Thread.SpinWait(16);
                    continue;
                }
                Thread.MemoryBarrier();
                var copy = *src;
                Thread.MemoryBarrier();
                var seq2 = Volatile.Read(ref src->Sequence);
                if (seq1 == seq2)
                {
                    copy.Sequence = seq2;
                    snapshot = copy;
                    return true;
                }
            }
            snapshot = default;
            return false;
        }
        finally
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public unsafe void WriteHardware(HardwareSnapshot snapshot)
    {
        var seq = Interlocked.Add(ref _hardwareSeq, 2);
        var oddSeq = seq - 1;
        byte* ptr = null;
        _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var dest = (HardwareSnapshot*)(ptr + IpcConstants.HardwareOffset);
            Volatile.Write(ref dest->Sequence, oddSeq);
            Thread.MemoryBarrier();
            snapshot.Sequence = oddSeq;
            *dest = snapshot;
            Thread.MemoryBarrier();
            Volatile.Write(ref dest->Sequence, seq);
        }
        finally
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public unsafe bool TryReadHardware(out HardwareSnapshot snapshot)
    {
        byte* ptr = null;
        _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var src = (HardwareSnapshot*)(ptr + IpcConstants.HardwareOffset);
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var seq1 = Volatile.Read(ref src->Sequence);
                if (seq1 <= 0 || (seq1 & 1) != 0)
                {
                    Thread.SpinWait(16);
                    continue;
                }
                Thread.MemoryBarrier();
                var copy = *src;
                Thread.MemoryBarrier();
                var seq2 = Volatile.Read(ref src->Sequence);
                if (seq1 == seq2)
                {
                    copy.Sequence = seq2;
                    snapshot = copy;
                    return true;
                }
            }
            snapshot = default;
            return false;
        }
        finally
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    public void Dispose()
    {
        _accessor.Dispose();
        _mmf.Dispose();
    }
}
