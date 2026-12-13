using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace WinMon.Contracts.Ipc;

public sealed class SharedSnapshotBus : IDisposable
{
    private sealed class SectionObjectSecurity : ObjectSecurity<MemoryMappedFileRights>
    {
        public SectionObjectSecurity()
            : base(isContainer: false, ResourceType.KernelObject)
        {
        }

        public void ApplyTo(SafeHandle handle)
        {
            WriteLock();
            try
            {
                Persist(handle, AccessControlSections.Access);
            }
            finally
            {
                WriteUnlock();
            }
        }
    }

    private readonly MemoryMappedFile _mmf;
    private readonly MemoryMappedViewAccessor _accessor;
    private readonly bool _readOnly;
    private long _corePerfSeq;
    private long _hardwareSeq;

    public bool IsReadOnly => _readOnly;

    public SharedSnapshotBus()
        : this(null, create: true, readOnly: false)
    {
    }

    public SharedSnapshotBus(bool create, bool readOnly = false)
        : this(null, create, readOnly)
    {
    }

    public SharedSnapshotBus(string? mapName, bool create = true, bool readOnly = false)
    {
        _readOnly = readOnly;
        var name = string.IsNullOrWhiteSpace(mapName) ? IpcConstants.SnapshotMmfName : mapName;

        if (create)
        {
            if (readOnly)
            {
                // Ensure the underlying kernel section is created with ReadWrite max protection
                // and owner-scoped DACL so writer workers can map ReadWrite views, while this
                // read-only instance retains only a Read handle and Read view.
                using var creator = MemoryMappedFile.CreateOrOpen(
                    name,
                    IpcConstants.SnapshotMmfCapacity,
                    MemoryMappedFileAccess.ReadWrite);
                TryApplyOwnerScopedSecurity(creator.SafeMemoryMappedFileHandle);
                _mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
                _accessor = CreateViewOrDispose(_mmf, MemoryMappedFileAccess.Read);
            }
            else
            {
                _mmf = MemoryMappedFile.CreateOrOpen(
                    name,
                    IpcConstants.SnapshotMmfCapacity,
                    MemoryMappedFileAccess.ReadWrite);
                TryApplyOwnerScopedSecurity(_mmf.SafeMemoryMappedFileHandle);
                _accessor = CreateViewOrDispose(_mmf, MemoryMappedFileAccess.ReadWrite);
            }
        }
        else
        {
            var rights = readOnly ? MemoryMappedFileRights.Read : MemoryMappedFileRights.ReadWrite;
            var viewAccess = readOnly ? MemoryMappedFileAccess.Read : MemoryMappedFileAccess.ReadWrite;
            _mmf = MemoryMappedFile.OpenExisting(name, rights);
            _accessor = CreateViewOrDispose(_mmf, viewAccess);
        }

        if (!_readOnly)
        {
            InitializeSequenceCounters();
        }
    }

    private static MemoryMappedViewAccessor CreateViewOrDispose(MemoryMappedFile mmf, MemoryMappedFileAccess access)
    {
        try
        {
            return mmf.CreateViewAccessor(0, IpcConstants.SnapshotMmfCapacity, access);
        }
        catch
        {
            mmf.Dispose();
            throw;
        }
    }

    private static void TryApplyOwnerScopedSecurity(SafeHandle sectionHandle)
    {
        try
        {
            var security = new SectionObjectSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            using var identity = WindowsIdentity.GetCurrent();
            var currentUserSid = identity.User;
            if (currentUserSid is not null)
            {
                security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(
                    currentUserSid,
                    MemoryMappedFileRights.FullControl,
                    AccessControlType.Allow));
            }
            else
            {
                security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(
                    new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null),
                    MemoryMappedFileRights.FullControl,
                    AccessControlType.Allow));
            }

            security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                MemoryMappedFileRights.FullControl,
                AccessControlType.Allow));

            security.AddAccessRule(new AccessRule<MemoryMappedFileRights>(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                MemoryMappedFileRights.FullControl,
                AccessControlType.Allow));

            security.ApplyTo(sectionHandle);
        }
        catch (UnauthorizedAccessException)
        {
            // Existing section owned by a higher-privilege principal or token lacks WRITE_DAC
            // (also covers PrivilegeNotHeldException, which derives from UnauthorizedAccessException).
        }
    }

    private unsafe void InitializeSequenceCounters()
    {
        byte* ptr = null;
        _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
        try
        {
            var coreSrc = (CorePerfSnapshot*)(ptr + IpcConstants.CorePerfOffset);
            var existingCore = Volatile.Read(ref coreSrc->Sequence);
            _corePerfSeq = NormalizeResumeSequence(existingCore);

            var hwSrc = (HardwareSnapshot*)(ptr + IpcConstants.HardwareOffset);
            var existingHw = Volatile.Read(ref hwSrc->Sequence);
            _hardwareSeq = NormalizeResumeSequence(existingHw);
        }
        finally
        {
            _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    private static long NormalizeResumeSequence(long existing)
    {
        if (existing <= 0)
        {
            return 0;
        }

        return (existing & 1) == 0 ? existing : existing + 1;
    }

    public unsafe void WriteCorePerf(CorePerfSnapshot snapshot)
    {
        if (_readOnly)
        {
            throw new InvalidOperationException("Cannot write CorePerf snapshot on a read-only SharedSnapshotBus.");
        }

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
        if (_readOnly)
        {
            throw new InvalidOperationException("Cannot write Hardware snapshot on a read-only SharedSnapshotBus.");
        }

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
