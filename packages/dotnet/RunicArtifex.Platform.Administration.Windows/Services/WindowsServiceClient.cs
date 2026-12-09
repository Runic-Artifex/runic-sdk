using Windows.Win32;
using Windows.Win32.System.Services;
using ServiceHandle = Windows.Win32.CloseServiceHandleSafeHandle;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RunicArtifex.Platform.Administration.Windows.Internal;

namespace RunicArtifex.Platform.Administration.Windows.Services;

/// <summary>Explicit local or remote Service Control Manager access using the current Windows identity.</summary>
/// <remarks>Each call owns its native handles. Configuration and status reads are not an atomic snapshot. Native SCM
/// calls run off the caller's thread; cancellation before a call starts prevents it, and once a call starts its actual
/// result is returned.</remarks>
public sealed partial class WindowsServiceClient
{
    private readonly string? _machineName;

    /// <summary>Creates a client; null targets the local computer. Remote access uses Windows SCM RPC.</summary>
    public WindowsServiceClient(string? machineName = null)
    {
        NativeError.Windows();
        if (machineName is not null) NativeError.Text(machineName, nameof(machineName));
        _machineName = machineName;
    }

    private ServiceHandle Manager(uint access)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        var pointer = PInvoke.OpenSCManager(_machineName, null, access);
        if (pointer.IsInvalid) { var error = Marshal.GetLastPInvokeError(); pointer.Dispose(); throw NativeError.Win32("Open Service Control Manager", error); }
        return pointer;
    }

    private ServiceHandle? Open(string name, uint access, bool allowMissing = false)
    {
        NativeError.Text(name, nameof(name));
        using var manager = Manager(1);
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        var pointer = PInvoke.OpenService(manager, name, access);
        if (!pointer.IsInvalid) return pointer;
        var error = Marshal.GetLastPInvokeError();
        pointer.Dispose();
        if (allowMissing && error == 1060) return null;
        throw NativeError.Win32("Open service", error);
    }

    /// <summary>Enumerates Win32 services, including inactive services, without reading privileged configuration.</summary>
    public Task<ImmutableArray<ServiceSummary>> EnumerateAsync(CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(Enumerate, cancellationToken);

    /// <summary>Reads status only; null means the service does not exist.</summary>
    public Task<ServiceStatus?> FindStatusAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => FindStatus(name), cancellationToken);

    /// <summary>Reads service configuration and status; null means the service does not exist. Denied configuration access remains an error.</summary>
    public Task<ServiceSnapshot?> FindAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Find(name), cancellationToken);

    /// <summary>Starts a service. Already running is reported as a native conflict.</summary>
    public Task StartAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Start(name), cancellationToken);

    /// <summary>Requests a stop; use WaitForStateAsync to observe completion.</summary>
    public Task StopAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Control(name, 1, 0x20), cancellationToken);

    /// <summary>Stops the active services that depend on a service, in dependency order, waiting for each to stop, and
    /// then requests the service's own stop, as <c>ServiceController.Stop()</c> does. Returns the dependents it stopped,
    /// in the order they were stopped.</summary>
    /// <remarks>Without this, <see cref="StopAsync"/> fails with native 1051 (<c>ERROR_DEPENDENT_SERVICES_RUNNING</c>,
    /// <see cref="AdministrationErrorCategory.Conflict"/>) while a dependent runs. <paramref name="timeout"/> bounds the
    /// wait for all dependents together and throws <see cref="TimeoutException"/>; use WaitForStateAsync to observe the
    /// service's own stop. Restart the returned dependents in reverse order to restore them. A dependent that starts
    /// again meanwhile makes the final stop fail with 1051. Not transactional: dependents stopped before a failure stay
    /// stopped.</remarks>
    public Task<ImmutableArray<string>> StopWithDependentsAsync(string name, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        NativeError.Text(name, nameof(name));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(timeout));
        return StopWithDependents(name, timeout, cancellationToken);
    }

    private async Task<ImmutableArray<string>> StopWithDependents(string name, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var dependents = await NativeWork.RunAsync(() => ActiveDependents(name), cancellationToken).ConfigureAwait(false);
        foreach (var dependent in dependents)
        {
            await NativeWork.RunAsync(() => RequestStop(dependent), cancellationToken).ConfigureAwait(false);
            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException($"The dependent service {dependent} did not stop before the timeout.");
            await WaitForStateAsync(dependent, ServiceState.Stopped, remaining, cancellationToken).ConfigureAwait(false);
        }
        await StopAsync(name, cancellationToken).ConfigureAwait(false);
        return dependents;
    }

    /// <summary>Requests a pause; use WaitForStateAsync to observe completion.</summary>
    public Task PauseAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Control(name, 2, 0x40), cancellationToken);

    /// <summary>Requests continuation of a paused service; use WaitForStateAsync to observe completion.</summary>
    public Task ContinueAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Control(name, 3, 0x40), cancellationToken);

    /// <summary>Marks an existing service for deletion. Returns false only if it was absent; deletion may be deferred by Windows.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        NativeWork.RunAsync(() => Delete(name), cancellationToken);

    private unsafe ImmutableArray<ServiceSummary> Enumerate()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var manager = Manager(4);
        var rows = ImmutableArray.CreateBuilder<ServiceSummary>();
        var buffer = new byte[256 * 1024];
        uint resume = 0;
        fixed (byte* data = buffer)
        {
            int success;
            do
            {
                success = PInvoke.EnumServicesStatusEx(manager, 0, (ENUM_SERVICE_TYPE)0x30, (ENUM_SERVICE_STATE)3, data, (uint)buffer.Length, out _, out var count, ref resume, null).Value;
                var error = Marshal.GetLastPInvokeError();
                if (success == 0 && error != 234) throw NativeError.Win32("Enumerate services", error);
                var nativeRows = (ENUM_SERVICE_STATUS_PROCESSW*)data;
                for (var i = 0u; i < count; i++)
                    rows.Add(new(ServiceNative.Text(nativeRows[i].lpServiceName), ServiceNative.Text(nativeRows[i].lpDisplayName), nativeRows[i].ServiceStatusProcess.Snapshot()));
                if (success == 0 && count == 0) throw NativeError.Win32("Enumerate services", 13);
            } while (success == 0);
        }
        return rows.ToImmutable();
    }

    private ServiceStatus? FindStatus(string name)
    {
        using var service = Open(name, 4, true);
        return service is null ? null : ReadStatus(service);
    }

    private unsafe ServiceSnapshot? Find(string name)
    {
        using var service = Open(name, 1 | 4, true);
        if (service is null) return null;
        var configBuffer = ReadConfig(service, 0);
        string display, binary, account, group;
        uint type, error, start;
        ImmutableArray<string> dependencies;
        fixed (byte* data = configBuffer)
        {
            var config = (QUERY_SERVICE_CONFIGW*)data;
            display = ServiceNative.Text(config->lpDisplayName);
            binary = ServiceNative.Text(config->lpBinaryPathName);
            account = ServiceNative.Text(config->lpServiceStartName);
            group = ServiceNative.Text(config->lpLoadOrderGroup);
            type = (uint)config->dwServiceType; error = (uint)config->dwErrorControl; start = (uint)config->dwStartType;
            dependencies = ReadMultiString(config->lpDependencies.Value);
        }
        var descriptionBuffer = ReadConfig(service, 1);
        string description;
        fixed (byte* data = descriptionBuffer) description = ((SERVICE_DESCRIPTIONW*)data)->lpDescription.ToString();
        var delayedBuffer = ReadConfig(service, 3);
        bool delayed;
        fixed (byte* data = delayedBuffer) delayed = ((SERVICE_DELAYED_AUTO_START_INFO*)data)->fDelayedAutostart;
        var flagsBuffer = ReadConfig(service, 4);
        bool nonCrash;
        fixed (byte* data = flagsBuffer) nonCrash = ((SERVICE_FAILURE_ACTIONS_FLAG*)data)->fFailureActionsOnNonCrashFailures;
        var failureBuffer = ReadConfig(service, 2);
        ServiceFailurePolicy policy;
        fixed (byte* data = failureBuffer)
        {
            var failure = (SERVICE_FAILURE_ACTIONSW*)data;
            var actions = ImmutableArray.CreateBuilder<ServiceFailureAction>();
            for (var i = 0u; i < failure->cActions; i++)
                actions.Add(new((ServiceFailureActionKind)failure->lpsaActions[i].Type, TimeSpan.FromMilliseconds(failure->lpsaActions[i].Delay)));
            policy = new(failure->dwResetPeriod == uint.MaxValue ? null : TimeSpan.FromSeconds(failure->dwResetPeriod),
                actions.ToImmutable(), ServiceNative.Text(failure->lpRebootMsg), ServiceNative.Text(failure->lpCommand), nonCrash);
        }
        return new(name, display, binary, account, dependencies, (ServiceStartMode)start, type, error, group, description, delayed, policy, ReadStatus(service))
        {
            ExecutablePath = ServiceCommandLine.ExecutablePath(binary, _machineName is null ? File.Exists : null)
        };
    }

    private static unsafe ImmutableArray<string> ReadMultiString(char* pointer)
    {
        var values = ImmutableArray.CreateBuilder<string>();
        if (pointer != null)
            while (*pointer != '\0')
            {
                var value = new string(pointer);
                values.Add(value);
                pointer += value.Length + 1;
            }
        return values.ToImmutable();
    }

    private static unsafe byte[] ReadConfig(ServiceHandle service, uint level)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        uint size = 0;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            // Pinned arrays are required: native buffers contain pointers into themselves.
            var buffer = GC.AllocateArray<byte>(checked((int)size), pinned: true);
            fixed (byte* data = buffer)
            {
                uint needed;
                var success = level == 0
                    ? PInvoke.QueryServiceConfig(service, (QUERY_SERVICE_CONFIGW*)data, (uint)buffer.Length, out needed).Value
                    : PInvoke.QueryServiceConfig2W(service, (SERVICE_CONFIG)level, data, (uint)buffer.Length, out needed).Value;
                if (success != 0) return buffer;
                var error = Marshal.GetLastPInvokeError();
                if (error != 122) throw NativeError.Win32("Read service configuration", error);
                if (needed == 0 || needed > 1024 * 1024) throw NativeError.Win32("Read service configuration", 13);
                size = needed;
            }
        }
        throw NativeError.Win32("Read changing service configuration", 183);
    }

    private static unsafe ServiceStatus ReadStatus(ServiceHandle service)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        SERVICE_STATUS_PROCESS status;
        NativeError.CheckWin32(PInvoke.QueryServiceStatusEx(service, 0, new Span<byte>(&status, sizeof(SERVICE_STATUS_PROCESS)), out _).Value, "Read service status");
        return status.Snapshot();
    }

    private void Start(string name)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var service = Open(name, 0x10)!;
        NativeError.CheckWin32(PInvoke.StartService(service, default).Value, "Start service");
    }

    private unsafe void Control(string name, uint control, uint access)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var service = Open(name, access)!;
        NativeError.CheckWin32(PInvoke.ControlService(service, control, out _).Value, "Control service");
    }

    // EnumDependentServices lists direct and indirect dependents in reverse start order, the order to stop them in.
    private unsafe ImmutableArray<string> ActiveDependents(string name)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var service = Open(name, 0x8)!; // SERVICE_ENUMERATE_DEPENDENTS
        var buffer = Array.Empty<byte>();
        for (var attempt = 0; attempt < 4; attempt++)
        {
            fixed (byte* data = buffer)
            {
                if (PInvoke.EnumDependentServices(service, ENUM_SERVICE_STATE.SERVICE_ACTIVE, (ENUM_SERVICE_STATUSW*)data, (uint)buffer.Length, out var needed, out var count))
                {
                    var rows = (ENUM_SERVICE_STATUSW*)data;
                    var names = ImmutableArray.CreateBuilder<string>((int)count);
                    for (var i = 0u; i < count; i++) names.Add(ServiceNative.Text(rows[i].lpServiceName));
                    return names.MoveToImmutable();
                }
                var error = Marshal.GetLastPInvokeError();
                if (error != 234) throw NativeError.Win32("Enumerate dependent services", error);
                if (needed == 0 || needed > 1024 * 1024) throw NativeError.Win32("Enumerate dependent services", 13);
                // The rows point into the buffer, so it stays pinned while they are read.
                buffer = GC.AllocateArray<byte>((int)needed, pinned: true);
            }
        }
        throw NativeError.Win32("Enumerate changing dependent services", 183);
    }

    // A dependent that stopped meanwhile (ERROR_SERVICE_NOT_ACTIVE) or is already stopping needs no stop control.
    private unsafe void RequestStop(string name)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var service = Open(name, 0x20 | 4)!;
        if (ReadStatus(service).State is ServiceState.Stopped or ServiceState.StopPending) return;
        if (PInvoke.ControlService(service, 1, out _)) return;
        var error = Marshal.GetLastPInvokeError();
        if (error == 1062) return;
        throw NativeError.Win32("Stop dependent service", error);
    }

    private bool Delete(string name)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) throw new PlatformNotSupportedException();
        using var service = Open(name, 0x10000, true);
        if (service is null) return false;
        NativeError.CheckWin32(PInvoke.DeleteService(service).Value, "Delete service");
        return true;
    }

    /// <summary>Waits for an observed state; timeout throws TimeoutException. Cancellation does not stop or undo service operations.</summary>
    public async Task<ServiceStatus> WaitForStateAsync(string name, ServiceState state, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        NativeError.Text(name, nameof(name));
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromDays(1)) throw new ArgumentOutOfRangeException(nameof(timeout));
        var clock = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = await FindStatusAsync(name, cancellationToken).ConfigureAwait(false)
                ?? throw NativeError.Win32("Wait for service state", 1060);
            if (current.State == state) return current;
            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) throw new TimeoutException("The service did not reach the requested state before the timeout.");
            await Task.Delay(remaining < TimeSpan.FromMilliseconds(200) ? remaining : TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }
    }
}
