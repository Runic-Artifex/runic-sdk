using System.Collections.Immutable;

namespace RunicArtifex.Platform.Administration.Windows.Services;

/// <summary>Native service lifecycle state.</summary>
public enum ServiceState
{
    /// <summary>Stopped.</summary>
    Stopped = 1,
    /// <summary>Starting.</summary>
    StartPending = 2,
    /// <summary>Stopping.</summary>
    StopPending = 3,
    /// <summary>Running.</summary>
    Running = 4,
    /// <summary>Continuing.</summary>
    ContinuePending = 5,
    /// <summary>Pausing.</summary>
    PausePending = 6,
    /// <summary>Paused.</summary>
    Paused = 7
}

/// <summary>Start configuration of a Windows service.</summary>
public enum ServiceStartMode
{
    /// <summary>Boot-start driver.</summary>
    Boot = 0,
    /// <summary>System-start driver.</summary>
    System = 1,
    /// <summary>Automatic service.</summary>
    Automatic = 2,
    /// <summary>Demand-start service.</summary>
    Manual = 3,
    /// <summary>Disabled service.</summary>
    Disabled = 4
}

/// <summary>Recovery action after service failure.</summary>
public enum ServiceFailureActionKind
{
    /// <summary>No action.</summary>
    None = 0,
    /// <summary>Restart the service.</summary>
    Restart = 1,
    /// <summary>Reboot the computer (requires shutdown privilege).</summary>
    Reboot = 2,
    /// <summary>Run the configured recovery command.</summary>
    RunCommand = 3
}

/// <summary>A failure action and its delay.</summary>
public sealed record ServiceFailureAction(ServiceFailureActionKind Kind, TimeSpan Delay);

/// <summary>Failure recovery configuration. Null reset period means never reset.</summary>
public sealed record ServiceFailurePolicy(TimeSpan? ResetPeriod, ImmutableArray<ServiceFailureAction> Actions,
    string RebootMessage = "", string Command = "", bool OnNonCrashFailures = false);

/// <summary>Controls a running service accepts (the native SERVICE_ACCEPT_* flags).</summary>
/// <remarks>This set is open: Windows may define more flags and a minor release may name them. Bits without a name
/// here are passed through unchanged.</remarks>
[Flags]
public enum ServiceAcceptedControls
{
    /// <summary>No controls.</summary>
    None = 0,
    /// <summary>The service can be stopped.</summary>
    Stop = 0x1,
    /// <summary>The service can be paused and continued.</summary>
    PauseContinue = 0x2,
    /// <summary>The service is notified when the system shuts down.</summary>
    Shutdown = 0x4,
    /// <summary>The service can reread its startup parameters.</summary>
    ParameterChange = 0x8,
    /// <summary>The service is notified of network binding changes.</summary>
    NetBindChange = 0x10,
    /// <summary>The service is notified of hardware profile changes.</summary>
    HardwareProfileChange = 0x20,
    /// <summary>The service is notified of power events.</summary>
    PowerEvent = 0x40,
    /// <summary>The service is notified of session changes.</summary>
    SessionChange = 0x80,
    /// <summary>The service performs pre-shutdown tasks.</summary>
    Preshutdown = 0x100,
    /// <summary>The service is notified when the system time changes.</summary>
    TimeChange = 0x200,
    /// <summary>The service is notified of registered trigger events.</summary>
    TriggerEvent = 0x400,
    /// <summary>The service is notified when a user logs off.</summary>
    UserLogoff = 0x800,
    /// <summary>The service is notified of low resources.</summary>
    LowResources = 0x2000,
    /// <summary>The service is notified of low system resources.</summary>
    SystemLowResources = 0x4000
}

/// <summary>Service state observed at a moment in time.</summary>
/// <param name="State">The current state.</param>
/// <param name="ProcessId">The hosting process ID, or 0 when the service is not running.</param>
/// <param name="AcceptedControls">The controls the service accepts; unnamed native bits are passed through.</param>
/// <param name="Win32ExitCode">The native Win32 exit code.</param>
/// <param name="ServiceSpecificExitCode">The service-specific exit code.</param>
/// <param name="CheckPoint">The native progress check point.</param>
/// <param name="WaitHint">The service's estimate for its pending operation.</param>
public sealed record ServiceStatus(ServiceState State, int ProcessId, ServiceAcceptedControls AcceptedControls,
    uint Win32ExitCode, uint ServiceSpecificExitCode, uint CheckPoint, TimeSpan WaitHint);

/// <summary>Service enumeration row; detailed configuration is retrieved separately.</summary>
public sealed record ServiceSummary(string Name, string DisplayName, ServiceStatus Status);

/// <summary>Configuration and status read from Windows. BinaryCommandLine includes arguments.</summary>
public sealed record ServiceSnapshot(string Name, string DisplayName, string BinaryCommandLine,
    string AccountName, ImmutableArray<string> Dependencies, ServiceStartMode StartMode,
    uint NativeServiceType, uint NativeErrorControl, string LoadOrderGroup, string Description,
    bool DelayedAutomaticStart, ServiceFailurePolicy FailurePolicy, ServiceStatus Status)
{
    /// <summary>The executable of <see cref="BinaryCommandLine"/>, without quotes and arguments, as the Service Control
    /// Manager parses it.</summary>
    /// <remarks>A quoted path is taken as written. For an unquoted path with spaces, such as
    /// <c>C:\Program Files\App\svc.exe -k</c>, the SCM starts the first prefix that exists as a file, trying
    /// <c>C:\Program.exe</c> first; on the local computer this property is found the same way. On a remote computer,
    /// or when no prefix exists, it is the shortest prefix ending in <c>.exe</c>, otherwise the first word. Environment
    /// references such as <c>%SystemRoot%</c> are kept; empty when the command line is empty.</remarks>
    public string ExecutablePath { get; init; } = "";
}

/// <summary>Creates a Win32 own-process service. Credentials are passed separately and are never part of this model.</summary>
/// <remarks>BinaryCommandLine must quote the executable path when the command line contains whitespace. AccountName is
/// an explicit identity such as <c>NT SERVICE\Name</c>, <c>NT AUTHORITY\LocalService</c>, a domain account or <c>LocalSystem</c>.</remarks>
public sealed record ServiceSpecification(string Name, string BinaryCommandLine, string AccountName)
{
    /// <summary>Display name; null uses Name.</summary>
    public string? DisplayName { get; init; }
    /// <summary>Start mode; driver modes are not supported for new own-process services.</summary>
    public ServiceStartMode StartMode { get; init; } = ServiceStartMode.Manual;
    /// <summary>Dependency names, including '+' prefixed load-order groups where needed.</summary>
    public ImmutableArray<string> Dependencies { get; init; } = [];
    /// <summary>Service description.</summary>
    public string Description { get; init; } = "";
    /// <summary>Delayed automatic start, valid only for Automatic.</summary>
    public bool DelayedAutomaticStart { get; init; }
    /// <summary>Optional recovery configuration.</summary>
    public ServiceFailurePolicy? FailurePolicy { get; init; }
}

/// <summary>Selected service edits. Null leaves a field unchanged. Multi-field native changes are not transactional.</summary>
public sealed record ServiceUpdate
{
    /// <summary>Replacement executable command line; the executable path must be quoted if the command line contains whitespace.</summary>
    public string? BinaryCommandLine { get; init; }
    /// <summary>Replacement display name.</summary>
    public string? DisplayName { get; init; }
    /// <summary>Replacement service identity.</summary>
    public string? AccountName { get; init; }
    /// <summary>Replacement start mode.</summary>
    public ServiceStartMode? StartMode { get; init; }
    /// <summary>Replacement dependencies; an empty array clears them.</summary>
    public ImmutableArray<string>? Dependencies { get; init; }
    /// <summary>Replacement description; empty clears it.</summary>
    public string? Description { get; init; }
    /// <summary>Replacement delayed-start flag.</summary>
    public bool? DelayedAutomaticStart { get; init; }
    /// <summary>Replacement failure configuration.</summary>
    public ServiceFailurePolicy? FailurePolicy { get; init; }
}
