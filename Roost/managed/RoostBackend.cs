using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Roost.Interop;

[Flags]
public enum SampleFlags : uint
{
    IdentityValid = 1,
    MemoryValid = 2,
    PrivateWorkingSetValid = 4,
    ImagePathValid = 8,
    WindowPresent = 16,
    WindowResponsive = 32,
    CpuValid = 64,
    WindowTimeout = 128
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Identity
{
    public uint Pid;
    public uint Reserved;
    public ulong CreatedFileTime;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 8)]
public struct Configuration
{
    public uint StructSize, AbiVersion, MaxInstances, LaunchIntervalMs, SnapshotMaxAgeMs;
    public uint PhysicalEnterPercent, PhysicalRecoverPercent, CommitEnterPercent, CommitRecoverPercent, WindowTimeoutMs;
    public ulong PrivateCommitWarningBytes, GrowthBytesPerSample, ResidentDropBytes, StableCommitToleranceBytes;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
    public string ImageName;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct SystemSample
{
    public uint StructSize, PhysicalUsedPercent;
    public ulong SampledFileTime, PhysicalTotalBytes, PhysicalAvailableBytes, CommitTotalBytes, CommitLimitBytes;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 8)]
internal struct NativeProcess
{
    public uint StructSize;
    public SampleFlags Flags;
    public Identity Identity;
    public ulong SampledFileTime, WorkingSetBytes, PrivateWorkingSetBytes, SharedWorkingSetBytes, PrivateCommitBytes;
    public ulong UserCpu100ns, KernelCpu100ns, WindowHandle;
    public double CpuPercentOneCore;
    public uint Win32Error, WindowError;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)]
    public string ImagePath;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
    public string WindowTitle;
}

public sealed record ProcessSample(
    Identity Identity,
    DateTime SampledUtc,
    SampleFlags Flags,
    ulong? WorkingSetBytes,
    ulong? PrivateWorkingSetBytes,
    ulong? SharedWorkingSetBytes,
    ulong? PrivateCommitBytes,
    double? CpuPercentOneCore,
    ulong WindowHandle,
    string ImagePath,
    string WindowTitle,
    uint Win32Error,
    uint WindowError);

public enum EventKind : uint
{
    Discovered = 1,
    Started,
    Exited,
    MetricsUnavailable,
    MetricsRecovered,
    PrivateCommitHigh,
    PrivateCommitGrowth,
    ResidentDropStableCommit,
    PressureEnter,
    PressureRecovered,
    WindowHung,
    WindowRecovered
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct BackendEvent
{
    public uint StructSize;
    public EventKind Kind;
    public Identity Identity;
    public ulong SampledFileTime, BeforeBytes, AfterBytes;
    public uint Win32Error, Reserved;
}

[Flags]
public enum LaunchBlock : uint
{
    None = 0,
    NoSnapshot = 1,
    StaleSnapshot = 2,
    InstanceLimit = 4,
    MemoryPressure = 8,
    LaunchInterval = 16
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct LaunchDecision
{
    public uint StructSize;
    public LaunchBlock BlockedReasons;
    public uint ObservedInstances, PendingInstances;
    public ulong RetryAfterMs;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
internal struct AbiInfo
{
    public uint Version, WcharBytes, ConfigBytes, SystemBytes, ProcessBytes, EventBytes, IdentityBytes, DecisionBytes;
}

internal sealed class ContextHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public ContextHandle() : base(true) { }

    protected override bool ReleaseHandle()
    {
        Api.Destroy(handle);
        return true;
    }
}

internal static class Api
{
    private const string Library = "roost.dll";

    [DllImport(Library, EntryPoint = "roost_get_abi", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint GetAbi(out AbiInfo info, uint size);

    [DllImport(Library, EntryPoint = "roost_default_config", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint Defaults(out Configuration config, uint size);

    [DllImport(Library, EntryPoint = "roost_create", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint Create(in Configuration config, out ContextHandle handle);

    [DllImport(Library, EntryPoint = "roost_destroy", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void Destroy(nint handle);

    [DllImport(Library, EntryPoint = "roost_poll", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint Poll(ContextHandle handle);

    [DllImport(Library, EntryPoint = "roost_poll_all", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint PollAll(ContextHandle handle);

    [DllImport(Library, EntryPoint = "roost_get_system", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint GetSystem(ContextHandle handle, out SystemSample sample, uint size);

    [DllImport(Library, EntryPoint = "roost_copy_processes", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint CopyProcesses(ContextHandle handle, nint data, uint capacity, out uint required);

    [DllImport(Library, EntryPoint = "roost_copy_events", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint CopyEvents(ContextHandle handle, nint data, uint capacity, out uint required);

    [DllImport(Library, EntryPoint = "roost_last_win32_error", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint LastError(ContextHandle handle);

    [DllImport(Library, EntryPoint = "roost_plan_launch", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint Plan(ContextHandle handle, out LaunchDecision decision, uint size);

    [DllImport(Library, EntryPoint = "roost_launch_instance", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal static extern uint Launch(ContextHandle handle, string executable, string instanceId, out Identity identity, uint size);

    [DllImport(Library, EntryPoint = "roost_request_close", CallingConvention = CallingConvention.Cdecl)]
    internal static extern uint RequestClose(ContextHandle handle, in Identity identity);
}

public sealed record Snapshot(SystemSample System, IReadOnlyList<ProcessSample> Processes, IReadOnlyList<BackendEvent> Events);

/// <summary>Serialized, caller-driven native polling. Schedule Poll off the WPF UI thread.</summary>
public sealed class RoostBackend : IDisposable
{
    private readonly object gate = new();
    private readonly ContextHandle handle;
    private bool disposed;

    public static Configuration DefaultConfiguration()
    {
        if (Api.GetAbi(out var abi, Size<AbiInfo>()) != 0 || abi.Version != 1 || abi.WcharBytes != 2 ||
            abi.ConfigBytes != Size<Configuration>() || abi.SystemBytes != Size<SystemSample>() ||
            abi.ProcessBytes != Size<NativeProcess>() || abi.EventBytes != Size<BackendEvent>() ||
            abi.IdentityBytes != Size<Identity>() || abi.DecisionBytes != Size<LaunchDecision>())
            throw new BadImageFormatException("The Roost native DLL does not match the managed ABI.");
        if (Api.Defaults(out var configuration, Size<Configuration>()) != 0)
            throw new InvalidOperationException("Could not initialize Roost configuration.");
        return configuration;
    }

    public RoostBackend(Configuration? configuration = null)
    {
        var defaults = DefaultConfiguration();
        var requested = configuration ?? defaults;
        var status = Api.Create(in requested, out handle);
        if (status != 0)
        {
            handle?.Dispose();
            throw new ArgumentException($"Roost rejected configuration: status {status}.", nameof(configuration));
        }
    }

    public Snapshot Poll(bool allProcesses = false)
    {
        lock (gate)
        {
            Check(allProcesses ? Api.PollAll(Handle()) : Api.Poll(Handle()));
            Check(Api.GetSystem(handle, out var system, Size<SystemSample>()));
            var raw = Copy<NativeProcess>(Api.CopyProcesses);
            var processes = raw.Select(p => new ProcessSample(
                p.Identity, DateTime.FromFileTimeUtc(checked((long)p.SampledFileTime)), p.Flags,
                p.Flags.HasFlag(SampleFlags.MemoryValid) ? p.WorkingSetBytes : null,
                p.Flags.HasFlag(SampleFlags.PrivateWorkingSetValid) ? p.PrivateWorkingSetBytes : null,
                p.Flags.HasFlag(SampleFlags.PrivateWorkingSetValid) ? p.SharedWorkingSetBytes : null,
                p.Flags.HasFlag(SampleFlags.MemoryValid) ? p.PrivateCommitBytes : null,
                p.Flags.HasFlag(SampleFlags.CpuValid) ? p.CpuPercentOneCore : null,
                p.WindowHandle, p.ImagePath, p.WindowTitle, p.Win32Error, p.WindowError)).ToArray();
            return new Snapshot(system, processes, Copy<BackendEvent>(Api.CopyEvents));
        }
    }

    public LaunchDecision PlanLaunch()
    {
        lock (gate)
        {
            Check(Api.Plan(Handle(), out var decision, Size<LaunchDecision>()));
            return decision;
        }
    }

    public Identity Launch(string absoluteExecutable, string instanceId)
    {
        lock (gate)
        {
            Check(Api.Launch(Handle(), absoluteExecutable, instanceId, out var identity, Size<Identity>()));
            return identity;
        }
    }

    public void RequestClose(Identity identity)
    {
        lock (gate)
            Check(Api.RequestClose(Handle(), in identity));
    }

    private delegate uint CopyFunction(ContextHandle context, nint data, uint capacity, out uint required);

    private T[] Copy<T>(CopyFunction function) where T : struct
    {
        var status = function(handle, 0, 0, out var count);
        if (status != 0 && status != 4)
            Check(status);
        if (count == 0)
            return Array.Empty<T>();
        int size = Marshal.SizeOf<T>();
        nint buffer = Marshal.AllocHGlobal(checked(size * (int)count));
        try
        {
            Check(function(handle, buffer, count, out var copied));
            var result = new T[copied];
            for (int index = 0; index < result.Length; index++)
                result[index] = Marshal.PtrToStructure<T>(buffer + index * size);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private ContextHandle Handle()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return handle;
    }

    private void Check(uint status)
    {
        if (status != 0)
            throw new InvalidOperationException($"Roost status {status}; Win32 error {Api.LastError(handle)}.");
    }

    private static uint Size<T>() where T : struct => checked((uint)Marshal.SizeOf<T>());

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            handle.Dispose();
        }
    }
}
