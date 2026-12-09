using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.Desktop.Internal;

namespace RunicArtifex.Application.Tool;

internal enum DoctorStatus
{
    /// <summary>The check does not apply, for example a JavaScript check with a prebuilt frontend (#1421).</summary>
    /// <remarks>Below <see cref="Pass"/>, so no --fail-on threshold counts it.</remarks>
    Skipped = -1,
    Pass = 0,
    Warning = 1,
    Failure = 2,
}

internal sealed record DoctorCheck(
    DoctorStatus Status,
    string Name,
    string Message,
    string? Remediation = null);

internal sealed record DoctorReport(IReadOnlyList<DoctorCheck> Checks)
{
    internal int Passed => Checks.Count(static check => check.Status == DoctorStatus.Pass);
    internal int Warnings => Checks.Count(static check => check.Status == DoctorStatus.Warning);
    internal int Failed => Checks.Count(static check => check.Status == DoctorStatus.Failure);
    internal int Skipped => Checks.Count(static check => check.Status == DoctorStatus.Skipped);
    internal bool IsHealthy => Failed == 0;
}

internal interface IDoctorRuntime
{
    string? GetEnvironmentVariable(string name);
    string? FindExecutable(string name);
    DoctorHostPlatform Platform { get; }
    /// <summary>Finds a native library by file name in the loader search path without loading it.</summary>
    Task<bool> IsNativeLibraryAvailableAsync(string fileName, CancellationToken cancellationToken);
    /// <summary>The installed Microsoft Edge WebView2 Runtime version, or null.</summary>
    string? GetWebView2RuntimeVersion();
    Task<CommandResult> RunAsync(
        string executable,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken);
    /// <summary>The os-release files, in order, that name the Linux distribution for package remediation.</summary>
    /// <remarks>/usr/lib/os-release is the standard fallback when /etc/os-release is absent.</remarks>
    IReadOnlyList<string> OsReleasePaths => ["/etc/os-release", "/usr/lib/os-release"];
    /// <summary>Whether a file exists on this machine, such as a D-Bus service or socket.</summary>
    bool FileExists(string path) => File.Exists(path);
}

internal sealed class SystemDoctorRuntime : IDoctorRuntime
{
    internal static SystemDoctorRuntime Instance { get; } = new();
    private SystemDoctorRuntime() { }

    public string? GetEnvironmentVariable(string name) => Environment.GetEnvironmentVariable(name);

    // PATH with PATHEXT, skipping relative entries, as dev starts the program (ExecutableSearch).
    public string? FindExecutable(string name) => ExecutableSearch.System.Find(name);

    public Task<CommandResult> RunAsync(string executable, string workingDirectory,
        IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        CommandRunner.RunAsync(executable, workingDirectory, arguments, cancellationToken);

    public DoctorHostPlatform Platform { get; } = new(
        OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : "unknown",
        RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        IsMuslHost(),
        Environment.OSVersion.Version.ToString());

    // The tool's RID is portable linux-x64 on a musl host too, so ask which
    // dynamic loader this process uses. A glibc distribution can install musl
    // beside glibc, so /lib/ld-musl-* only decides when the process maps are
    // unreadable or name neither loader.
    private static bool IsMuslHost()
    {
        if (!OperatingSystem.IsLinux()) return false;
        if (RuntimeInformation.RuntimeIdentifier.StartsWith("linux-musl", StringComparison.Ordinal)) return true;
        try
        {
            string maps = File.ReadAllText("/proc/self/maps");
            if (maps.Contains("/ld-musl-", StringComparison.Ordinal)) return true;
            if (maps.Contains("/ld-linux", StringComparison.Ordinal)) return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        try { return Directory.Exists("/lib") && Directory.EnumerateFiles("/lib", "ld-musl-*").Any(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    // Mirrors RunicArtifex.Desktop's LinuxDesktopRuntime.IsLibraryAvailable: the loader
    // path, the standard library directories, then the ldconfig cache.
    public async Task<bool> IsNativeLibraryAvailableAsync(string fileName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux()) return false;
        string triplet = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "aarch64" : "x86_64";
        IEnumerable<string> directories = (Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty)
            .Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathFullyQualified)
            .Concat(["/lib", "/usr/lib", "/lib64", "/usr/lib64", $"/lib/{triplet}-linux-gnu", $"/usr/lib/{triplet}-linux-gnu"]);
        if (directories.Any(directory => File.Exists(Path.Combine(directory, fileName)))) return true;
        string? ldconfig = File.Exists("/sbin/ldconfig") ? "/sbin/ldconfig" : FindExecutable("ldconfig");
        if (ldconfig is null) return false;
        try
        {
            CommandResult cache = await CommandRunner.RunAsync(ldconfig, Path.GetTempPath(), ["-p"], cancellationToken)
                .ConfigureAwait(false);
            return cache.ExitCode == 0 && cache.StandardOutput.Split('\n').Any(line =>
                line.TrimStart().StartsWith(fileName + " ", StringComparison.Ordinal) &&
                line.Split("=>", StringSplitOptions.TrimEntries) is [_, var path] && File.Exists(path));
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or DevDevelopmentException)
        {
            return false;
        }
    }

    public string? GetWebView2RuntimeVersion()
    {
        if (!OperatingSystem.IsWindows()) return null;
        // The evergreen runtime registers its version under EdgeUpdate, per machine or per user.
        const string client = @"Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach ((Microsoft.Win32.RegistryKey root, string key) in new[]
        {
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\WOW6432Node\" + client),
            (Microsoft.Win32.Registry.LocalMachine, @"SOFTWARE\" + client),
            (Microsoft.Win32.Registry.CurrentUser, @"Software\" + client),
        })
        {
            using Microsoft.Win32.RegistryKey? entry = root.OpenSubKey(key);
            if (entry?.GetValue("pv") is string version && version.Length > 0 && version != "0.0.0.0") return version;
        }
        return null;
    }
}

internal static class DoctorChecks
{
    private static readonly CompatibilitySetAuthority Authority = CompatibilitySetAuthority.Current;

    internal static async Task<DoctorReport> InspectAsync(
        DoctorProjectConfiguration project,
        string dotnetHost,
        IDoctorRuntime runtime,
        CancellationToken cancellationToken,
        DoctorTargetRid? target = null,
        string? bundle = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(dotnetHost);
        ArgumentNullException.ThrowIfNull(runtime);
        var checks = new List<DoctorCheck>();
        await CheckDotNetAsync(checks, project, dotnetHost, runtime, target, cancellationToken).ConfigureAwait(false);
        DoctorWorkspaceChecks.CheckWindowsTargeting(checks, project, runtime);
        CheckViewsWindow(checks, project);
        CheckViewsHosts(checks, project, runtime, target);
        // #1421: a build that takes its pages from a web bundle runs no install, frontend build or client emission, so
        // the checks of those report that they are not needed, and a runner without Node.js or Bun passes.
        if (PrebuiltFrontend(project, bundle) is { } prebuilt)
        {
            SkipFrontendBuildChecks(checks, project, prebuilt);
        }
        else
        {
            _ = await CheckJavaScriptRuntimeAsync(checks, project, runtime, cancellationToken).ConfigureAwait(false);
            await CheckPackageManagerAsync(checks, project, runtime, cancellationToken).ConfigureAwait(false);
            DoctorWorkspaceChecks.Inspect(checks, project, runtime);
        }
        CheckCompatibilitySet(checks, project);
        await CheckExtensionsAsync(checks, project, dotnetHost, runtime, cancellationToken).ConfigureAwait(false);
        CheckViewsPackageVersions(checks, project);
        CheckApplicationId(checks, project);
        CheckFrontendDevelopment(checks, project);
        CheckLaunchArguments(checks, project.StartArguments, LaunchSettings.Read(project.ProjectDirectory), project.Configuration);
        CheckBrowser(checks, project, runtime);
        bool probeDesktop = project.Hosts.Contains(RaxViewsHost.Desktop) && ProbesHost(project, RaxViewsHost.Desktop, runtime, target);
        await CheckGtk4ProfileAsync(checks, project, runtime, checkNativeLibraries: target is null || probeDesktop, cancellationToken).ConfigureAwait(false);
        // With --rid, target-presentation reports what the primary host needs on the target. Another host's runtime is
        // probed on this machine when the target has this machine's operating system.
        if (probeDesktop) await CheckDesktopRuntimeAsync(checks, project, runtime, cancellationToken).ConfigureAwait(false);
        if (ChecksWpfRuntime(project, runtime, target)) CheckWpfRuntime(checks, runtime, target);
        // With --rid the target machine is unknown; this check inspects the machine that runs doctor.
        if (target is null) CheckPlatformServices(checks, project, runtime);
        if (target is not null)
        {
            await DoctorTargetChecks.InspectAsync(checks, project, target, runtime, cancellationToken).ConfigureAwait(false);
        }
        if ((bundle ?? PrebuiltDirectory(project)) is { } checkedBundle)
        {
            checks.Add(DoctorWorkspaceChecks.CheckWebBundle(checkedBundle, project.AssemblyName));
        }
        return new DoctorReport(checks);
    }

    /// <summary>The checks of the frontend's install, build and client emission, which a prebuilt frontend skips (#1421).</summary>
    internal static readonly IReadOnlyList<string> FrontendBuildChecks =
    [
        "javascript-runtime", "package-manager", "lock-file", "frontend-workspace", "package-manager-agreement",
        "frontend-dependencies", "client-modules", "views-dedupe",
    ];

    /// <summary>The project's <c>RaxApplicationFrontendPrebuiltDirectory</c> as a full path, or null.</summary>
    private static string? PrebuiltDirectory(DoctorProjectConfiguration project) =>
        project.PrebuiltFrontendDirectory.Trim() is { Length: > 0 } directory
            ? Path.GetFullPath(directory, Environment.CurrentDirectory)
            : null;

    /// <summary>Where the build takes its pages from, as the reason of a skipped check; null when it builds them.</summary>
    private static string? PrebuiltFrontend(DoctorProjectConfiguration project, string? bundle) =>
        bundle is not null ? $"the web bundle {bundle} (--bundle)"
        : PrebuiltDirectory(project) is { } directory ? $"the web bundle {directory} (RaxApplicationFrontendPrebuiltDirectory)"
        : null;

    private static void SkipFrontendBuildChecks(List<DoctorCheck> checks, DoctorProjectConfiguration project, string prebuilt)
    {
        string reason = $"the build takes each page from {prebuilt} and runs no install, frontend build or client emission.";
        // The workspace checks run only for a frontend with a package.json, as without a bundle.
        bool frontend = project.FrontendPackageDirectory.Length != 0 && File.Exists(Path.Combine(project.FrontendPackageDirectory, "package.json"));
        foreach ((string id, string subject) in new[]
        {
            ("javascript-runtime", "Node.js or Bun is not needed"),
            ("package-manager", "No package manager is needed"),
            ("lock-file", "No lock file is needed"),
        }.Concat(frontend
            ? [
                ("frontend-workspace", "The JavaScript workspace is not installed"),
                ("package-manager-agreement", "The workspace's package manager is not used"),
                ("frontend-dependencies", "The frontend packages are not built"),
                ("client-modules", "The page's imports are not resolved"),
                ("views-dedupe", "Vite does not bundle the page"),
            ]
            : []))
        {
            checks.Add(new DoctorCheck(DoctorStatus.Skipped, id, $"{subject}: {reason}"));
        }
    }

    private static async Task CheckDotNetAsync(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        string dotnetHost, IDoctorRuntime runtime, DoctorTargetRid? target, CancellationToken cancellationToken)
    {
        string? executable = runtime.FindExecutable(dotnetHost);
        if (executable is null)
        {
            checks.Add(Fail("dotnet-sdk", $".NET SDK host '{Path.GetFileName(dotnetHost)}' is unavailable.", "Install the SDK targeted by this project and put dotnet on PATH."));
            return;
        }
        CommandResult result = await runtime.RunAsync(executable, project.ProjectDirectory, ["--version"], cancellationToken).ConfigureAwait(false);
        string version = result.StandardOutput.Trim();
        if (result.ExitCode != 0 || !Version.TryParse(NormalizeVersion(version), out Version? sdk))
        {
            checks.Add(Fail("dotnet-sdk", $"Could not read a usable .NET SDK version from '{Path.GetFileName(executable)}'.", "Run dotnet --info and install the SDK selected by global.json."));
            return;
        }
        checks.Add(EvaluateDotNetSdk(version, project.BundledRuntimeVersion, project.TargetFramework, Authority.Toolchain, Authority.Id));
        if (checks[^1].Status == DoctorStatus.Failure) return;
        checks.Add(await CheckDotNetRuntimeAsync(project, executable, version, sdk, runtime, target, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The dotnet-sdk decision (D059.17, #1454). An SDK whose bundled runtime is older than the floor, or one that cannot
    /// build the target framework, fails. The floor is the runtime, the security level, in every feature band: the SDK's
    /// third number is &lt;feature band&gt;&lt;patch&gt;, so 10.0.115 (1xx) and 10.0.404 (4xx) both bundle runtime 10.0.15. An SDK
    /// of a newer major version passes the floor. A certified SDK passes: the baseline, or a certified SDK of a newer major
    /// version, such as SDK 11 for a net10.0 project. Any other SDK at or above the floor warns. RAXBRIDGE033 checks the
    /// same rule in the build and gives the same remediation.
    /// </summary>
    /// <param name="version">The SDK version, from <c>dotnet --version</c>.</param>
    /// <param name="bundledRuntime">BundledNETCoreAppPackageVersion of the project's evaluation, or empty.</param>
    internal static DoctorCheck EvaluateDotNetSdk(string version, string bundledRuntime, string targetFramework,
        CompatibilityToolchain toolchain, string authorityId)
    {
        const string id = "dotnet-sdk";
        if (!Version.TryParse(NormalizeVersion(version), out Version? sdk))
            return Fail(id, $"Could not read a usable .NET SDK version from '{version}'.", "Run dotnet --info and install the SDK selected by global.json.");
        string[] certified = [toolchain.DotNetSdk, .. toolchain.AdditionalDotNetSdks];
        string certifiedList = JoinAlternatives(certified);
        int? targetMajor = ParseTargetFrameworkMajor(targetFramework);
        if (targetMajor is not null && sdk.Major < targetMajor)
            return Fail(id, $".NET SDK {version} cannot build {targetFramework}.", $"Install .NET SDK {certifiedList}.");
        Version? baseline = Version.TryParse(NormalizeVersion(toolchain.DotNetSdk), out Version? parsedBaseline) ? parsedBaseline : null;
        Version? floor = Version.TryParse(NormalizeVersion(toolchain.DotNetRuntime), out Version? parsedFloor) ? parsedFloor : null;
        string additional = toolchain.AdditionalDotNetSdks.Count == 0 ? "." : $", or SDK {JoinAlternatives(toolchain.AdditionalDotNetSdks)}.";
        if (floor is not null && sdk.Major <= floor.Major)
        {
            string remediation = $"Install a .NET {floor.Major} SDK with runtime {toolchain.DotNetRuntime} or later: {MinimumSdks(floor, toolchain.DotNetSdk)}{additional}";
            if (Version.TryParse(NormalizeVersion(bundledRuntime), out Version? runtime))
            {
                if (runtime < floor)
                {
                    return Fail(id, $".NET SDK {version} has runtime {bundledRuntime}, older than {toolchain.DotNetRuntime}, the oldest .NET runtime that this release supports.",
                        remediation);
                }
            }
            // Without the bundled runtime (an evaluation that did not report it), only an SDK below the certified one is
            // known to be too old; one of a lower feature band may be at the floor.
            else if (baseline is not null && sdk < baseline)
            {
                return Fail(id, $".NET SDK {version} is older than {toolchain.DotNetSdk}, and doctor could not read the .NET runtime that it bundles (BundledNETCoreAppPackageVersion).",
                    remediation);
            }
        }
        // A compatibility set without the runtime floor: the plain SDK version comparison of 0.24 and before.
        else if (floor is null && baseline is not null && sdk < baseline)
        {
            return Fail(id, $".NET SDK {version} is older than {toolchain.DotNetSdk}, the oldest SDK this release supports.",
                $"Install SDK {toolchain.DotNetSdk} or a newer {baseline.Major}.0 release{additional}");
        }
        if (certified.Contains(version, StringComparer.Ordinal))
            return Pass(id, $".NET SDK {version} is certified by {authorityId} and can build {targetFramework}.");
        return Warn(id, $".NET SDK {version} is compatible with {targetFramework}; certified with SDK {certifiedList}.", "No change is required.");
    }

    /// <summary>
    /// The oldest SDKs with the floor's runtime: the 1xx band's, whose patch is the runtime's (10.0.115 bundles
    /// 10.0.15), and the certified SDK, as "10.0.115+ or 10.0.404+".
    /// </summary>
    private static string MinimumSdks(Version floor, string certifiedSdk)
    {
        string first = $"{floor.Major}.{floor.Minor}.1{floor.Build:00}+";
        return StringComparer.Ordinal.Equals(first, certifiedSdk + "+") ? first : $"{first} or {certifiedSdk}+";
    }

    /// <summary>
    /// Whether the runtime of the target framework is installed. An SDK of the target's major version brings it; a
    /// newer-major SDK builds the application, which then exits with code 150 when it starts without that runtime.
    /// </summary>
    private static async Task<DoctorCheck> CheckDotNetRuntimeAsync(DoctorProjectConfiguration project, string executable,
        string version, Version sdk, IDoctorRuntime runtime, DoctorTargetRid? target, CancellationToken cancellationToken)
    {
        const string id = "dotnet-runtime";
        int? targetMajor = ParseTargetFrameworkMajor(project.TargetFramework);
        if (targetMajor is null)
            return Pass(id, $"{project.TargetFramework} names no .NET runtime version to check.");
        // Without --rid, SelfContained describes the build that dev and dotnet run start.
        if (target is null && project.SelfContained)
            return Pass(id, $"The project is self-contained, so the application carries its .NET {targetMajor} runtime.");
        if (sdk.Major == targetMajor)
            return Pass(id, $".NET SDK {version} includes the .NET {targetMajor} runtime that {project.TargetFramework} applications run on.");
        CommandResult result = await runtime.RunAsync(executable, project.ProjectDirectory, DotNetRuntimes.ListArguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            return Warn(id, $"Could not list the installed .NET runtimes, so doctor cannot tell whether the .NET {targetMajor} runtime is installed.",
                "Run 'dotnet --list-runtimes' and check that it lists Microsoft.NETCore.App " + targetMajor + ".0.");
        }
        IReadOnlyList<InstalledRuntime> installed = DotNetRuntimes.Parse(result.StandardOutput);
        string? rollForward = runtime.GetEnvironmentVariable("DOTNET_ROLL_FORWARD") is { Length: > 0 } environment ? environment : project.RollForward;
        List<string> frameworks = [DotNetRuntimes.NetCoreApp];
        if (project.Hosts.Contains(RaxViewsHost.Desktop) && StringComparer.OrdinalIgnoreCase.Equals(project.DesktopServer, "Kestrel"))
            frameworks.Add(DotNetRuntimes.AspNetCoreApp);
        string[] missing = [.. frameworks.Where(name =>
            !DotNetRuntimes.IsSatisfied(installed, new RequiredRuntime(name, $"{targetMajor}.0.0"), rollForward))];
        if (missing.Length == 0)
        {
            return Pass(id, $"The .NET {targetMajor} runtime that {project.TargetFramework} applications run on is installed ({DotNetRuntimes.Describe(installed, DotNetRuntimes.NetCoreApp)}).");
        }
        string names = string.Join(" and ", missing.Select(name => $"{name} {targetMajor}.0"));
        return Fail(id,
            $".NET SDK {version} builds {project.TargetFramework}, but the application needs the {names} runtime to start, and {DotNetRuntimes.Describe(installed, missing[0])}. Without it the application exits with code 150.",
            $"Install the .NET {targetMajor} runtime{(missing.Contains(DotNetRuntimes.AspNetCoreApp) ? $" and the ASP.NET Core {targetMajor} runtime" : string.Empty)} next to SDK {version}, " +
            $"for example with dotnet-install (--runtime dotnet --channel {targetMajor}.0) or your package manager, or install .NET SDK {Authority.Toolchain.DotNetSdk}, which includes it.");
    }

    private static string JoinAlternatives(IReadOnlyList<string> values) =>
        values.Count <= 1 ? string.Join(string.Empty, values) : $"{string.Join(", ", values.Take(values.Count - 1))} or {values[^1]}";

    private static void CheckViewsWindow(List<DoctorCheck> checks, DoctorProjectConfiguration project)
    {
        if (!project.IsViewsWindowProject)
        {
            checks.Add(Fail("views-window", "The project does not opt into Runic Artifex Views Window.", "Set RaxApplicationFrontendWindowProject=true and reference RunicArtifex.Application.Views.CsWebUi or RunicArtifex.Application.Views.Desktop."));
            return;
        }
        checks.Add(Pass("views-window", "The project uses the Runic Artifex Views Window model."));
    }

    /// <summary>
    /// Names every Views host adapter the project references and the checks that cover each one, so a project with
    /// two hosts sees both checked rather than only the one <see cref="DoctorProjectConfiguration.Host"/> selects.
    /// </summary>
    private static void CheckViewsHosts(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        IDoctorRuntime runtime, DoctorTargetRid? target)
    {
        const string id = "views-hosts";
        IReadOnlyList<RaxViewsHost> hosts = project.Hosts;
        string references = $"{DoctorProjectConfiguration.CsWebUiPackage}, {DoctorProjectConfiguration.DesktopPackage} or {DoctorProjectConfiguration.WpfPackage}";
        if (hosts.Count == 0)
        {
            checks.Add(project.ReferencesHostAdapter
                ? Warn(id, "A Runic Artifex Views host is referenced indirectly (_RaxApplicationHostAdapter is true), so doctor cannot tell which host's requirements to check.",
                    $"Reference the host package ({references}) directly in the application project so doctor checks it.")
                : Warn(id, "The project references no Runic Artifex Views host, so doctor checked no host's requirements.",
                    $"Reference {references}."));
            return;
        }
        List<string> uncovered = [];
        string found = string.Join("; ", hosts.Select(host =>
        {
            string name = DescribeHost(project, host, runtime, target);
            if (HostCheckIds(project, host, runtime, target) is not { } ids)
            {
                uncovered.Add(name);
                return $"{name}, which --runtime {target?.Value} cannot check from this {DescribeOs(runtime.Platform.Os)} machine";
            }
            return $"{name}, checked by {ids}";
        }));
        string summary = $"Found {hosts.Count} Runic Artifex Views host{(hosts.Count == 1 ? string.Empty : "s")}: {found}.";
        if (target is not null && hosts.Count > 1) summary += $" The target checks follow {DescribeHost(project, project.Host, runtime, target)}.";
        checks.Add(uncovered.Count == 0
            ? Pass(id, summary)
            : Warn(id, summary,
                $"Run 'dotnet rax doctor --runtime {target!.Value}' on a {DescribeOs(target.Family)} machine to check {string.Join(" and ", uncovered)} too."));
    }

    internal static string DescribeHost(DoctorProjectConfiguration project, RaxViewsHost host, IDoctorRuntime runtime,
        DoctorTargetRid? target = null) =>
        host switch
        {
            RaxViewsHost.CsWebUi => "CS-WebUI",
            RaxViewsHost.Desktop when project.UsesGtk4 => "Runic Artifex Desktop with the GTK 4 profile",
            RaxViewsHost.Desktop when (target?.Family ?? runtime.Platform.Os) == "linux" => "Runic Artifex Desktop with GTK 3 and WebKitGTK 4.1",
            RaxViewsHost.Desktop => "Runic Artifex Desktop",
            RaxViewsHost.Wpf => "WPF",
            _ => "an unknown host",
        };

    /// <summary>
    /// Whether this machine's runtime probe (desktop-runtime, wpf-runtime, or gtk4-profile's libraries) runs for
    /// <paramref name="host"/>. Without --rid it always does. With --rid, the target checks cover the primary host,
    /// and the probe covers another host when the target has this machine's operating system.
    /// </summary>
    private static bool ProbesHost(DoctorProjectConfiguration project, RaxViewsHost host, IDoctorRuntime runtime, DoctorTargetRid? target) =>
        target is null || (host != project.Host && runtime.Platform.Os == target.Family);

    // wpf-runtime also reports a non-Windows target, which WPF cannot run on, from any machine.
    private static bool ChecksWpfRuntime(DoctorProjectConfiguration project, IDoctorRuntime runtime, DoctorTargetRid? target) =>
        project.Hosts.Contains(RaxViewsHost.Wpf)
        && (ProbesHost(project, RaxViewsHost.Wpf, runtime, target)
            || (target is not null && project.Host != RaxViewsHost.Wpf && target.Family != "win"));

    // Mirrors InspectAsync: the checks that report on each host's native requirements, or null when none does.
    private static string? HostCheckIds(DoctorProjectConfiguration project, RaxViewsHost host, IDoctorRuntime runtime, DoctorTargetRid? target)
    {
        List<string> ids = [];
        bool primary = target is not null && host == project.Host;
        bool probes = !primary && ProbesHost(project, host, runtime, target);
        switch (host)
        {
            case RaxViewsHost.CsWebUi:
                ids.Add("browser");
                if (target is null && !project.Hosts.Contains(RaxViewsHost.Desktop)) ids.Add("platform-services");
                break;
            case RaxViewsHost.Desktop:
                if (probes) ids.Add(project.UsesGtk4 ? "gtk4-profile" : "desktop-runtime");
                if (target is null) ids.Add("platform-services");
                break;
            case RaxViewsHost.Wpf:
                if (!primary && ChecksWpfRuntime(project, runtime, target)) ids.Add("wpf-runtime");
                break;
        }
        if (primary) ids.Add("the target checks");
        return ids.Count == 0 ? null : string.Join(" and ", ids);
    }

    private static string DescribeOs(string os) =>
        os switch
        {
            "win" => "Windows",
            "linux" => "Linux",
            "osx" => "macOS",
            _ => os,
        };

    /// <summary>
    /// Checks the default Runic Artifex Desktop backend's embedded window on this machine: GTK 3 with WebKitGTK 4.1 on Linux,
    /// the WebView2 Runtime on Windows and WKWebView on macOS. The GTK 4 profile is checked by gtk4-profile.
    /// </summary>
    /// <remarks>
    /// The sonames come from RunicArtifex.Desktop's Gtk3NativeLibraries, which LinuxWebKitGtkHost and
    /// DesktopPlatform.GetAvailability's LinuxBackends use, and the probe mirrors LinuxDesktopRuntime.IsLibraryAvailable.
    /// </remarks>
    private static async Task CheckDesktopRuntimeAsync(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        IDoctorRuntime runtime, CancellationToken cancellationToken)
    {
        const string id = "desktop-runtime";
        const string fallback = "With the default EmbeddedThenBrowser presentation policy, RaxDesktopHost.Run then opens the app in an installed browser instead.";
        if (!project.Hosts.Contains(RaxViewsHost.Desktop) || project.UsesGtk4) return;
        switch (runtime.Platform.Os)
        {
            case "linux":
                var missing = new List<string>();
                foreach (string library in new[] { Gtk3NativeLibraries.Gtk, Gtk3NativeLibraries.WebKit })
                {
                    if (!await runtime.IsNativeLibraryAvailableAsync(library, cancellationToken).ConfigureAwait(false)) missing.Add(library);
                }
                checks.Add(missing.Count == 0
                    ? Pass(id, "Runic Artifex Desktop's embedded window has GTK 3 and WebKitGTK 4.1 on this machine.")
                    : Warn(id, $"Runic Artifex Desktop's embedded window needs GTK 3 and WebKitGTK 4.1, and this machine is missing {string.Join(" and ", missing)}. {fallback}",
                        $"Install GTK 3 and WebKitGTK 4.1 (for example {Gtk3NativeLibraries.ExamplePackages}) in the native loader search path, " +
                        $"or reference {DoctorProjectConfiguration.DesktopGtk4Package} for the GTK 4 profile."));
                return;
            case "win":
                checks.Add(runtime.GetWebView2RuntimeVersion() is { } version
                    ? Pass(id, $"Runic Artifex Desktop's embedded window has WebView2 Runtime {version} on this machine.")
                    : Warn(id, $"Runic Artifex Desktop's embedded window needs the Microsoft Edge WebView2 Runtime, which this machine lacks. {fallback}",
                        "Install the evergreen WebView2 Runtime (Windows 11 includes it)."));
                return;
            case "osx":
                checks.Add(Pass(id, "Runic Artifex Desktop's embedded window uses WKWebView, which macOS includes."));
                return;
            default:
                checks.Add(Warn(id, $"Runic Artifex Desktop has no embedded window on a {runtime.Platform.Os} machine.",
                    "Run the application on Windows, Linux or macOS, or provide an IDesktopWindowHostFactory."));
                return;
        }
    }

    /// <summary>Checks that this machine can run the WPF host: Windows with the WebView2 Runtime. With a non-Windows --rid it reports that the target cannot run WPF.</summary>
    private static void CheckWpfRuntime(List<DoctorCheck> checks, IDoctorRuntime runtime, DoctorTargetRid? target)
    {
        const string id = "wpf-runtime";
        if (target is not null && target.Family != "win")
        {
            checks.Add(Warn(id, $"The WPF host runs only on Windows, so it cannot run on {target.Value}.",
                "Publish the WPF application for a Windows runtime identifier such as win-x64."));
            return;
        }
        if (runtime.Platform.Os != "win")
        {
            checks.Add(Warn(id, "The WPF host runs only on Windows, so this machine cannot run it.",
                "Run the WPF application on Windows with the Microsoft Edge WebView2 Runtime."));
            return;
        }
        checks.Add(runtime.GetWebView2RuntimeVersion() is { } version
            ? Pass(id, $"The WPF host's RaxWebView has WebView2 Runtime {version} on this machine.")
            : Warn(id, "The WPF host's RaxWebView needs the Microsoft Edge WebView2 Runtime, which this machine lacks, so it cannot show the page.",
                "Install the evergreen WebView2 Runtime (Windows 11 includes it)."));
    }

    private static async Task<string?> CheckJavaScriptRuntimeAsync(List<DoctorCheck> checks,
        DoctorProjectConfiguration project, IDoctorRuntime runtime, CancellationToken cancellationToken)
    {
        // The workspace's package manager (devtools-library-dx §2.2), which installs and builds the frontend.
        JavaScriptPackageManager packageManager;
        try { packageManager = project.ResolvePackageManager().Manager; }
        catch (DevDevelopmentException error)
        {
            checks.Add(Fail("javascript-runtime", error.Message, "Set packageManager to npm, pnpm, or Bun."));
            return null;
        }
        string executableName = packageManager.Name == "bun" ? "bun" : "node";
        string baseline = packageManager.Name == "bun" ? Authority.Toolchain.Bun : Authority.Toolchain.Node;
        string? executable = runtime.FindExecutable(executableName);
        if (executable is null)
        {
            checks.Add(Fail("javascript-runtime", $"{executableName} is required by the {packageManager.Name} workflow but was not found on PATH.", $"Install {executableName} {baseline} or a compatible newer release."));
            return null;
        }
        CommandResult result = await runtime.RunAsync(executable, project.ProjectDirectory, ["--version"], cancellationToken).ConfigureAwait(false);
        string version = result.StandardOutput.Trim().TrimStart('v');
        bool compatible = IsCompatibleToolVersion(version, baseline) ||
            (executableName == "node" && IsCompatibleToolVersion(version, AdditionalNodeBaseline));
        if (result.ExitCode != 0 || !compatible)
        {
            checks.Add(Fail("javascript-runtime", $"{executableName} {version} is outside the supported range beginning at {baseline}.", executableName == "node"
                ? $"Install node {baseline} or a newer Node {baseline.Split('.')[0]} release, or Node {AdditionalNodeBaseline} or a newer Node {AdditionalNodeBaseline.Split('.')[0]} release."
                : $"Install {executableName} {baseline} or a newer release in the same major version."));
            return null;
        }
        checks.Add(StringComparer.Ordinal.Equals(version, baseline)
            ? Pass("javascript-runtime", $"{executableName} {version} matches certified baseline {Authority.Id}.")
            : Warn("javascript-runtime", $"{executableName} {version} is supported; certification used {baseline}.", "No change is required."));
        return executable;
    }

    private static async Task CheckPackageManagerAsync(List<DoctorCheck> checks,
        DoctorProjectConfiguration project, IDoctorRuntime runtime, CancellationToken cancellationToken)
    {
        JavaScriptPackageManager packageManager;
        string root = project.EffectiveWorkspaceRoot;
        try { packageManager = project.ResolvePackageManager().Manager; }
        catch (DevDevelopmentException error)
        {
            checks.Add(Fail("package-manager", error.Message, "Choose npm, pnpm, or Bun and commit its matching lock file."));
            return;
        }
        string? executable = runtime.FindExecutable(packageManager.Executable);
        string baseline = packageManager.Name switch
        {
            "npm" => Authority.Toolchain.Npm,
            "pnpm" => Authority.Toolchain.Pnpm,
            "bun" => Authority.Toolchain.Bun,
            _ => throw new InvalidOperationException(),
        };
        if (executable is null)
        {
            checks.Add(Fail("package-manager", $"The workspace selects {packageManager.Name}, but '{packageManager.Executable}' is unavailable.", $"Install {packageManager.Name} {baseline} and put it on PATH."));
        }
        else
        {
            CommandResult result = await runtime.RunAsync(executable, Directory.Exists(root) ? root : project.FrontendPackageDirectory, ["--version"], cancellationToken).ConfigureAwait(false);
            string version = result.StandardOutput.Trim().TrimStart('v');
            // The version that the workspace root declares, else the frontend's own.
            string? declared = JavaScriptPackageManager.ReadDeclaredVersion(Path.Combine(root, "package.json")) ??
                JavaScriptPackageManager.ReadDeclaredVersion(Path.Combine(project.FrontendPackageDirectory, "package.json"));
            bool npm = packageManager.Name == "npm";
            bool compatible = IsCompatibleToolVersion(version, baseline) ||
                (npm && IsCompatibleToolVersion(version, AdditionalNpmBaseline));
            if (result.ExitCode != 0 || !compatible)
            {
                checks.Add(npm
                    ? Fail("package-manager",
                        $"npm {version} is outside the supported range: npm {AdditionalNpmBaseline} or a later npm {Major(AdditionalNpmBaseline)}, " +
                        $"as Node 24 and 26 ship it, or npm {baseline} or a later npm {Major(baseline)}.",
                        $"Use the npm that a supported Node release ships (Node {Major(Authority.Toolchain.Node)} or {Major(AdditionalNodeBaseline)}), or run 'npm install --global npm@{baseline}'.")
                    : Fail("package-manager", $"{packageManager.Name} {version} is outside the supported range beginning at {baseline}.", $"Activate {packageManager.Name} {baseline}."));
            }
            else if (!StringComparer.Ordinal.Equals(version, baseline) || (declared is not null && !StringComparer.Ordinal.Equals(version, declared)))
            {
                checks.Add(Warn("package-manager", $"{packageManager.Name} {version} is supported; certified baseline is {baseline}.", declared is null
                    ? "No change is required."
                    : $"Activate packageManager-declared {packageManager.Name} {declared} for reproducible results" +
                        (npm ? $", for example with 'npm install --global npm@{declared}'." : ".")));
            }
            else
            {
                checks.Add(Pass("package-manager", $"{packageManager.Name} {version} matches certified baseline."));
            }
        }
        // In a JavaScript workspace the lock file is the root's, which locks every member.
        bool workspace = !StringComparer.Ordinal.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(project.FrontendPackageDirectory));
        string? lockPath = DoctorWorkspaceChecks.FindLockFiles(root)
            .Where(found => found.Manager == packageManager.Name).Select(static found => found.Path).FirstOrDefault();
        string where = workspace ? $" at the root of the {packageManager.Name} workspace {root}" : string.Empty;
        checks.Add(lockPath is not null
            ? Pass("lock-file", $"Found reproducible lock file '{(workspace ? lockPath : Path.GetFileName(lockPath))}'.")
            : Fail("lock-file", $"The workspace has no '{packageManager.LockFileName}'{where}.", workspace
                ? $"Run '{packageManager.Name} install' in {root} and commit {packageManager.LockFileName}; the workspace's install needs it."
                : $"Run {packageManager.Name} and commit its lock file."));
    }

    private static void CheckCompatibilitySet(List<DoctorCheck> checks, DoctorProjectConfiguration project)
    {
        if (!File.Exists(project.ProjectAssetsFile))
        {
            // A freshly generated project has not been restored yet. That is
            // expected: dotnet rax dev and dotnet build restore it.
            checks.Add(Warn("compatibility-set", "The project has not been restored yet, so Runic Artifex package versions were not checked.",
                "Run 'dotnet rax dev' or 'dotnet restore', then rerun doctor to check package versions."));
            return;
        }
        // The set defines the train's packages: sdk's exactly, and those of the train's Command Line and
        // Translations repositories by its patterns. Any other package, Runic-named or not, is not checked (#1087).
        var mismatches = new List<string>();
        var drift = new List<string>();
        int selected = 0;
        try
        {
            using JsonDocument assets = JsonDocument.Parse(File.ReadAllBytes(project.ProjectAssetsFile));
            if (!assets.RootElement.TryGetProperty("libraries", out JsonElement libraries))
            {
                checks.Add(Fail("compatibility-set", "NuGet restore graph has no libraries."));
                return;
            }
            bool hasViewsHost = false;
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                int separator = library.Name.LastIndexOf('/');
                if (separator <= 0) continue;
                string identity = library.Name[..separator];
                string version = library.Name[(separator + 1)..];
                string type = library.Value.TryGetProperty("type", out JsonElement typeNode) ? typeNode.GetString() ?? string.Empty : string.Empty;
                if (identity is "RunicArtifex.Application.Views.CsWebUi" or "RunicArtifex.Application.Views.Desktop") hasViewsHost = true;
                if (Authority.NuGetPackages.TryGetValue(identity, out CompatibilityPackage? expected))
                {
                    selected++;
                    if (type == "package" && !StringComparer.Ordinal.Equals(version, expected.Version)) mismatches.Add($"{identity} {version} (expected {expected.Version})");
                }
                else if (type == "package" && Authority.TrainRepositoryOfNuGetPackage(identity) is { } repository)
                {
                    selected++;
                    if (!IsOnTrainLine(version, repository.Version)) drift.Add(DescribeDrift(identity, version, repository));
                }
            }
            if (!hasViewsHost) mismatches.Add("a Runic Artifex Views host package (RunicArtifex.Application.Views.CsWebUi or RunicArtifex.Application.Views.Desktop) is missing");
        }
        catch (JsonException error)
        {
            checks.Add(Fail("compatibility-set", $"NuGet restore graph could not be read: {Compact(error.Message)}", "Restore the project and rerun doctor."));
            return;
        }

        string manifestPath = Path.Combine(project.FrontendPackageDirectory, "package.json");
        try
        {
            using JsonDocument manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            foreach (string sectionName in new[] { "dependencies", "devDependencies", "optionalDependencies" })
            {
                if (!manifest.RootElement.TryGetProperty(sectionName, out JsonElement dependencies) || dependencies.ValueKind != JsonValueKind.Object) continue;
                foreach (JsonProperty dependency in dependencies.EnumerateObject())
                {
                    string version = dependency.Value.ValueKind == JsonValueKind.String ? dependency.Value.GetString() ?? string.Empty : string.Empty;
                    if (Authority.NpmPackages.TryGetValue(dependency.Name, out CompatibilityPackage? expected))
                    {
                        selected++;
                        if (!StringComparer.Ordinal.Equals(version, expected.Version)) mismatches.Add($"{dependency.Name} {version} (expected {expected.Version})");
                    }
                    else if (Authority.TrainRepositoryOfNpmPackage(dependency.Name) is { } repository)
                    {
                        selected++;
                        if (!IsOnTrainLine(version.TrimStart('^', '~', '='), repository.Version)) drift.Add(DescribeDrift(dependency.Name, version, repository));
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            mismatches.Add("frontend package.json is missing or unreadable");
        }

        if (mismatches.Count != 0)
        {
            checks.Add(Fail("compatibility-set", $"Compatibility set {Authority.Id} does not match: {string.Join("; ", mismatches)}.", $"Select the exact package versions recorded by {Authority.Id}, restore, and rerun doctor."));
            return;
        }
        // Command Line and Translations release on their own between trains, and an application may use them without
        // an sdk package that depends on them, so a version of another line only warns.
        if (drift.Count != 0)
        {
            checks.Add(Warn("compatibility-set", $"{Authority.Id} was tested with {DescribeTrain()}, and the project uses {string.Join("; ", drift)}.",
                "Use the train's version of each, or a later release of the same line, unless the application needs another one."));
            return;
        }
        checks.Add(selected > 0
            ? Pass("compatibility-set", $"{selected} Runic Artifex package(s) match {Authority.Id} ({Authority.ReleaseTrainVersion}).")
            : Warn("compatibility-set", $"No Runic Artifex package was selected by {Authority.Id}.", "Restore the generated Views Window project."));
    }

    private static bool IsNewerLine(string actual, string train) =>
        Version.TryParse(NormalizeVersion(actual), out Version? actualVersion) &&
        Version.TryParse(NormalizeVersion(train), out Version? trainVersion) &&
        LineOf(actual) != LineOf(train) && actualVersion > trainVersion;

    /// <summary>
    /// Checks the installed tool extensions that <c>dotnet rax &lt;name&gt;</c> runs, found as dispatch finds them
    /// from the project directory. Each reports its name, version and protocol with <c>--extension-info</c>, or only its
    /// version with <c>--version</c> when it predates that option. Another protocol or an older release line than the
    /// compatibility set's fails; an older release of the train's line, or a later line, warns. Without an installed
    /// extension the check passes: extensions are optional.
    /// </summary>
    internal static async Task CheckExtensionsAsync(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        string dotnetHost, IDoctorRuntime runtime, CancellationToken cancellationToken)
    {
        var environment = new ExtensionEnvironment(runtime.GetEnvironmentVariable, runtime.FindExecutable, dotnetHost);
        var failures = new List<string>();
        var warnings = new List<string>();
        var passed = new List<string>();
        var remediation = new List<string>();
        foreach (KnownExtension extension in ToolExtensions.Known)
        {
            if (ToolExtensions.Resolve(extension, project.ProjectDirectory, environment) is not { } resolved) continue;
            TrainRepository? train = Authority.Train.FirstOrDefault(repository => repository.Name == extension.TrainRepository);
            ExtensionInfo? info = await ReadExtensionInfoAsync(resolved, project.ProjectDirectory, runtime, cancellationToken).ConfigureAwait(false);
            string label = $"{extension.Command} ({resolved.RouteDescription})";
            string update = train is null ? string.Empty : ToolExtensions.InstallCommand(extension, train.Version, project.ProjectDirectory, update: true);
            if (info is null && resolved.Route == ExtensionRoute.Manifest)
            {
                // dotnet tool run cannot start a tool that the manifest lists until dotnet tool restore installs it
                // (#1451). The build of a project that translates with it restores it too.
                warnings.Add($"{label} did not start: the tool manifest lists {extension.Package}, but it is not restored");
                remediation.Add("Run 'dotnet tool restore'.");
            }
            else if (info is null)
            {
                warnings.Add($"{label} reported no version");
                remediation.Add($"Check that '{extension.Command} --version' runs.");
            }
            else if (!StringComparer.Ordinal.Equals(info.Name, extension.Name))
            {
                failures.Add($"{label} reports the extension name '{info.Name}', not '{extension.Name}'");
                remediation.Add($"Point {ToolExtensions.EnvironmentVariable(extension)} or the tool manifest at the {extension.Package} tool.");
            }
            else if (info.Protocol is { } protocol && protocol != ToolExtensions.Protocol)
            {
                failures.Add($"{label} {info.Version} speaks extension protocol {protocol}, and this dotnet rax speaks {ToolExtensions.Protocol}");
                if (update.Length != 0) remediation.Add($"Run '{update}'.");
            }
            else if (train is null)
            {
                passed.Add($"{label} {info.Version}");
            }
            else if (IsOnTrainLine(info.Version, train.Version))
            {
                passed.Add($"{label} {info.Version}");
            }
            else if (LineOf(info.Version) == LineOf(train.Version))
            {
                warnings.Add($"{label} {info.Version} is older than {train.Name} {train.Version}, which {Authority.Id} was tested with");
                remediation.Add($"Run '{update}'.");
            }
            else if (IsNewerLine(info.Version, train.Version))
            {
                // Translations releases on its own between trains, as the compatibility-set check allows.
                warnings.Add($"{label} {info.Version} is of a later line than {train.Name} {train.Version}, which {Authority.Id} was tested with");
                remediation.Add($"Use the tested release with '{update}' if a command misbehaves.");
            }
            else
            {
                failures.Add($"{label} {info.Version} is older than the {LineOf(train.Version)} line of {train.Name} {train.Version}, which {Authority.Id} was tested with");
                remediation.Add($"Run '{update}'.");
            }
        }
        if (failures.Count != 0)
            checks.Add(Fail("extensions", $"Tool extension mismatch: {string.Join("; ", failures)}.", string.Join(" ", remediation)));
        else if (warnings.Count != 0)
            checks.Add(Warn("extensions", $"Tool extension drift: {string.Join("; ", warnings)}.", string.Join(" ", remediation)));
        else
            checks.Add(Pass("extensions", passed.Count == 0
                ? "No dotnet rax tool extension is installed."
                : $"{string.Join("; ", passed)} match{(passed.Count == 1 ? "es" : string.Empty)} {Authority.Id}."));
    }

    private static async Task<ExtensionInfo?> ReadExtensionInfoAsync(ResolvedExtension extension, string directory,
        IDoctorRuntime runtime, CancellationToken cancellationToken)
    {
        try
        {
            CommandResult info = await runtime.RunAsync(extension.Executable, directory,
                extension.CommandLine([ToolExtensions.InfoOption]), cancellationToken).ConfigureAwait(false);
            if (info.ExitCode == 0 && ToolExtensions.ParseInfo(info.StandardOutput) is { } parsed) return parsed;
            // A release before --extension-info reports it as an unknown option; its --version still names the release.
            CommandResult version = await runtime.RunAsync(extension.Executable, directory,
                extension.CommandLine(["--version"]), cancellationToken).ConfigureAwait(false);
            return version.ExitCode == 0 ? ToolExtensions.ParseVersion(extension.Extension, version.StandardOutput) : null;
        }
        catch (Exception exception) when (exception is DevDevelopmentException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    internal const string ViewsNuGetPackage = "RunicArtifex.Application.Views";
    internal const string ViewsNpmPackage = "@runic-artifex/views";

    /// <summary>
    /// Compares the installed <c>@runic-artifex/views</c> with the restored RunicArtifex.Application.Views. The generated
    /// clients and the npm runtime speak one protocol version, so a frontend whose packages were not reinstalled after
    /// a .NET update fails only at run time. The check is omitted until both are installed.
    /// </summary>
    internal static void CheckViewsPackageVersions(List<DoctorCheck> checks, DoctorProjectConfiguration project)
    {
        const string id = "views-package-versions";
        string? dotnetVersion = RestoredVersion(project.ProjectAssetsFile, ViewsNuGetPackage);
        string? npmVersion = InstalledNpmVersion(project.FrontendPackageDirectory, ViewsNpmPackage);
        if (dotnetVersion is null || npmVersion is null) return;
        // Build metadata (+sha) does not distinguish releases; a prerelease label does.
        static string Release(string version) => version.Split('+')[0];
        checks.Add(StringComparer.OrdinalIgnoreCase.Equals(Release(dotnetVersion), Release(npmVersion))
            ? Pass(id, $"{ViewsNpmPackage} {npmVersion} matches {ViewsNuGetPackage} {dotnetVersion}.")
            : Warn(id, $"The installed {ViewsNpmPackage} {npmVersion} differs from {ViewsNuGetPackage} {dotnetVersion}; the page and the .NET host may not understand each other.",
                $"Use the same version of both packages, then reinstall the frontend packages, for example with 'dotnet rax dev', and rebuild."));
    }

    /// <summary>The version of a library in the restore graph, or null when the project is not restored or lacks it.</summary>
    internal static string? RestoredVersion(string assetsFile, string identity)
    {
        try
        {
            if (!File.Exists(assetsFile)) return null;
            using JsonDocument assets = JsonDocument.Parse(File.ReadAllBytes(assetsFile));
            if (!assets.RootElement.TryGetProperty("libraries", out JsonElement libraries) || libraries.ValueKind != JsonValueKind.Object) return null;
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                int separator = library.Name.LastIndexOf('/');
                if (separator > 0 && library.Name.AsSpan(0, separator).Equals(identity, StringComparison.OrdinalIgnoreCase))
                    return library.Name[(separator + 1)..];
            }
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The version of an installed npm package, found as Node.js resolves it: in <c>node_modules</c> of the frontend
    /// directory or of a parent, such as a workspace root. Null when it is not installed or unreadable.
    /// </summary>
    internal static string? InstalledNpmVersion(string frontendDirectory, string package)
    {
        for (DirectoryInfo? directory = new(frontendDirectory); directory is not null; directory = directory.Parent)
        {
            string manifest = Path.Combine(directory.FullName, "node_modules", package.Replace('/', Path.DirectorySeparatorChar), "package.json");
            if (!File.Exists(manifest)) continue;
            try
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifest));
                return document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.String
                    ? version.GetString()
                    : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
        return null;
    }

    /// <summary>
    /// The rule of the rax-app template's packaging script: a reverse-DNS name of ASCII letters and digits, each part
    /// starting with a letter, at most 50 characters, which a D-Bus and Flatpak name, a bundle identifier and an MSIX
    /// package name all accept.
    /// </summary>
    internal static bool IsPortableApplicationId(string id)
    {
        if (id.Length is 0 or > 50) return false;
        string[] parts = id.Split('.');
        return parts.Length >= 2 && parts.All(static part =>
            part.Length != 0 && char.IsAsciiLetter(part[0]) && part.All(char.IsAsciiLetterOrDigit));
    }

    /// <summary>
    /// Checks the ApplicationId format. Packaging, single-instance activation and the macOS and polkit providers read
    /// it; a malformed one builds and runs but fails when the application is packaged or registered.
    /// </summary>
    internal static void CheckApplicationId(List<DoctorCheck> checks, DoctorProjectConfiguration project)
    {
        const string id = "application-id";
        if (project.ApplicationId.Length == 0)
        {
            checks.Add(Pass(id, "The project sets no ApplicationId. Set a reverse-DNS name such as org.example.Notes before you package the application."));
            return;
        }
        checks.Add(IsPortableApplicationId(project.ApplicationId)
            ? Pass(id, $"ApplicationId '{project.ApplicationId}' is a reverse-DNS name that every platform accepts.")
            : Warn(id, $"ApplicationId '{project.ApplicationId}' is not a reverse-DNS name that every platform accepts.",
                "Use ASCII letters and digits in at least two dot-separated parts, each starting with a letter, at most 50 characters, for example org.example.Notes."));
    }

    /// <summary>
    /// Lists every piece a GTK 4 Desktop application is missing in one check: the platform services, which only
    /// RunicArtifex.Application.Views.Desktop creates for a GTK 4 window, and, on a Linux machine, the native libraries.
    /// </summary>
    /// <remarks>
    /// RunicArtifex.Application.Views.Desktop brings every platform provider and selects the GTK 4 window services at run time;
    /// the provider packages keep those internal, so a project without it has no native window services. With --rid
    /// the target-presentation check reports the native libraries instead.
    /// </remarks>
    private static async Task CheckGtk4ProfileAsync(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        IDoctorRuntime runtime, bool checkNativeLibraries, CancellationToken cancellationToken)
    {
        const string id = "gtk4-profile";
        if (!project.UsesGtk4) return;
        HashSet<string> available = new(project.DirectReferences, StringComparer.OrdinalIgnoreCase);
        AddRestoredLibraries(available, project.ProjectAssetsFile);
        bool facade = available.Contains(DoctorProjectConfiguration.DesktopPackage);
        var missing = new List<string>();
        var remediation = new List<string>();
        if (!facade)
        {
            missing.Add($"{DoctorProjectConfiguration.DesktopPackage} (the GTK 4 window services: portal file dialogs, file handoff and the clipboard)");
            remediation.Add($"reference {DoctorProjectConfiguration.DesktopPackage}");
        }
        if (checkNativeLibraries && runtime.Platform.Os == "linux")
        {
            bool gtk4 = await runtime.IsNativeLibraryAvailableAsync(Gtk4NativeLibraries.Gtk, cancellationToken).ConfigureAwait(false);
            bool webKit6 = false;
            foreach (string library in Gtk4NativeLibraries.WebKit)
            {
                if (webKit6 = await runtime.IsNativeLibraryAvailableAsync(library, cancellationToken).ConfigureAwait(false)) break;
            }
            if (!gtk4) missing.Add(Gtk4NativeLibraries.Gtk);
            if (!webKit6) missing.Add(Gtk4NativeLibraries.WebKit[0]);
            bool oldGtk4 = false;
            if (gtk4 && webKit6 && await DoctorTargetChecks.ReadPkgConfigVersionAsync(project, runtime, "gtk4", cancellationToken).ConfigureAwait(false) is { } version
                && version < DoctorTargetChecks.MinimumGtk4)
            {
                missing.Add($"GTK {DoctorTargetChecks.MinimumGtk4} (this machine has GTK {version})");
                oldGtk4 = true;
            }
            if (!gtk4 || !webKit6 || oldGtk4)
            {
                remediation.Add(DoctorGtk4Packages.Remediation(DoctorGtk4Packages.FromOsRelease(runtime.OsReleasePaths),
                    DoctorTargetChecks.MinimumGtk4, gtk4: !gtk4 || oldGtk4, webKit6: !webKit6));
            }
        }
        if (missing.Count == 0)
        {
            checks.Add(Pass(id, "The GTK 4 profile has its window provider, platform services and native libraries."));
            return;
        }
        checks.Add(Warn(id, $"The GTK 4 profile is missing {missing.Count} piece(s): {string.Join("; ", missing)}.",
            $"To use native services with GTK 4: {string.Join(", ", remediation)}. Call services.AddRaxPlatformServices(), " +
            "whose DesktopPlatformServices selects the GTK 4 provider, and select the window provider with DesktopHostOptions.WithGtk4()."));
    }

    internal const string PortalServiceFile = "dbus-1/services/org.freedesktop.portal.Desktop.service";

    /// <summary>
    /// Names the provider that RunicArtifex.Application.Views.Desktop's DesktopPlatformServices selects for this machine, and on Linux
    /// checks that the session can reach xdg-desktop-portal, which serves the file dialogs and file handoff.
    /// CS-WebUI windows have no native owner, so their platform services report that they are unavailable.
    /// </summary>
    private static void CheckPlatformServices(List<DoctorCheck> checks, DoctorProjectConfiguration project, IDoctorRuntime runtime)
    {
        const string id = "platform-services";
        // With both hosts, Desktop owns the native services, so its portal check runs.
        if (!project.Hosts.Contains(RaxViewsHost.Desktop))
        {
            if (!project.Hosts.Contains(RaxViewsHost.CsWebUi)) return;
            checks.Add(Pass(id, "CS-WebUI windows have no native owner: AddRaxPlatformServices() registers file dialogs, " +
                "the clipboard and file launching that report OwnerUnavailable. Native services need the Runic Artifex Desktop host."));
            return;
        }
        switch (runtime.Platform.Os)
        {
            case "win":
                checks.Add(Pass(id, "DesktopPlatformServices selects the Windows provider: Win32 file dialogs, clipboard and shell handoff."));
                return;
            case "osx":
                checks.Add(Pass(id, "DesktopPlatformServices selects the macOS provider: AppKit file dialogs, clipboard and file handoff."));
                return;
            case not "linux":
                return;
        }
        string toolkit = project.UsesGtk4 ? "GTK 4" : "GTK 3";
        string? runtimeDirectory = runtime.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        bool sessionBus = !string.IsNullOrWhiteSpace(runtime.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"))
            || (!string.IsNullOrWhiteSpace(runtimeDirectory) && Path.IsPathFullyQualified(runtimeDirectory)
                && runtime.FileExists(Path.Combine(runtimeDirectory, "bus")));
        bool portal = PortalServiceDirectories(runtime).Any(directory => runtime.FileExists(Path.Combine(directory, PortalServiceFile)));
        if (sessionBus && portal)
        {
            checks.Add(Pass(id, $"DesktopPlatformServices selects xdg-desktop-portal file dialogs and handoff parented through {toolkit}, " +
                $"and the {toolkit} clipboard. The session bus and the portal service are present."));
            return;
        }
        var problems = new List<string>();
        if (!sessionBus) problems.Add("no D-Bus session bus is reachable");
        if (!portal) problems.Add("xdg-desktop-portal is not installed");
        checks.Add(Warn(id, $"DesktopPlatformServices selects xdg-desktop-portal file dialogs parented through {toolkit}, but {string.Join(" and ", problems)}; " +
            "file dialogs and file handoff then report BackendUnavailable.",
            "Install xdg-desktop-portal and a backend for the desktop (xdg-desktop-portal-gnome, -kde or -gtk), and run the application in a desktop session."));
    }

    // D-Bus activation reads services from $XDG_DATA_HOME and $XDG_DATA_DIRS, with the specification's defaults.
    private static IEnumerable<string> PortalServiceDirectories(IDoctorRuntime runtime)
    {
        string? home = runtime.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(home) && runtime.GetEnvironmentVariable("HOME") is { Length: > 0 } user)
            home = Path.Combine(user, ".local/share");
        string? dirs = runtime.GetEnvironmentVariable("XDG_DATA_DIRS");
        IEnumerable<string> system = string.IsNullOrWhiteSpace(dirs) ? ["/usr/local/share", "/usr/share"] : dirs.Split(':', StringSplitOptions.RemoveEmptyEntries);
        return (home is null ? system : system.Prepend(home)).Where(Path.IsPathFullyQualified);
    }

    // A transitive package (for example the portal through RunicArtifex.Platform.Linux) counts once restored.
    private static void AddRestoredLibraries(HashSet<string> available, string assetsFile)
    {
        if (!File.Exists(assetsFile)) return;
        try
        {
            using JsonDocument assets = JsonDocument.Parse(File.ReadAllBytes(assetsFile));
            if (!assets.RootElement.TryGetProperty("libraries", out JsonElement libraries) || libraries.ValueKind != JsonValueKind.Object) return;
            foreach (JsonProperty library in libraries.EnumerateObject())
            {
                int separator = library.Name.LastIndexOf('/');
                if (separator > 0) available.Add(library.Name[..separator]);
            }
        }
        catch (Exception error) when (error is IOException or JsonException)
        {
            // compatibility-set reports an unreadable restore graph.
        }
    }

    private static void CheckFrontendDevelopment(List<DoctorCheck> checks, DoctorProjectConfiguration project)
    {
        if (!project.ViteDevServerEnabled)
        {
            checks.Add(Pass("frontend-dev-server", "The project uses its configured frontend dev script."));
            return;
        }
        if (project.ViteConfigurationPath.Length == 0 || !File.Exists(project.ViteConfigurationPath))
        {
            checks.Add(Fail("vite-config", "The configured Vite configuration file is missing.", "Create vite.config.ts or correct its project property."));
            return;
        }
        // Vite and dev resolve the entry against Vite's root, which doctor takes from RaxApplicationFrontendViteRoot
        // (by default the package directory) rather than by running the Vite configuration.
        string entry = project.ViteDevServerEntry;
        string root = project.ViteRoot.Length == 0 ? project.FrontendPackageDirectory : project.ViteRoot;
        const string entryFix = "Set RaxApplicationFrontendViteDevServerEntry to the module's path below Vite's root, starting with '/' " +
            "(for <root>/src/main.ts: /src/main.ts). When vite.config sets 'root', set RaxApplicationFrontendViteRoot to that directory.";
        if (entry.Length == 0 || entry[0] != '/' || entry.StartsWith("//", StringComparison.Ordinal))
        {
            checks.Add(Fail("vite-entry", $"The configured Vite entry module '{entry}' is not a path below Vite's root starting with '/'.", entryFix));
            return;
        }
        string entryPath = Path.GetFullPath(Path.Combine(root, entry.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        if (!File.Exists(entryPath))
        {
            checks.Add(Fail("vite-entry", $"The configured Vite entry module '{entry}' does not exist below Vite's root '{root}'.", entryFix));
            return;
        }
        checks.Add(Pass("vite-config", $"Found Vite configuration and entry module '{entry}' below Vite's root '{root}'."));
    }

    private static void CheckBrowser(List<DoctorCheck> checks, DoctorProjectConfiguration project,
        IDoctorRuntime runtime)
    {
        // A CS-WebUI reference keeps the browser check when the project also references another host.
        if (project.Hosts.Count != 0 && !project.Hosts.Contains(RaxViewsHost.CsWebUi))
        {
            checks.Add(Pass("browser", project.Hosts.Contains(RaxViewsHost.Desktop)
                ? "Not required: Runic Artifex Desktop renders the app in its own native window."
                : "Not required: the WPF host renders the app in its own WebView2 control."));
            return;
        }
        // CS-WebUI's browser override; WebUI itself reads no browser variable. On macOS it names the .app bundle.
        string? configured = runtime.GetEnvironmentVariable(CsWebUiBrowserPathVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string path = Path.GetFullPath(configured);
            checks.Add(File.Exists(path) || Directory.Exists(path)
                ? Pass("browser", $"Found configured browser at '{path}'.")
                : Fail("browser", $"{CsWebUiBrowserPathVariable} points to a missing file.", "Set it to an installed Chromium-family browser or unset it."));
            return;
        }
        string? browser = FindBrowser(runtime);
        checks.Add(browser is not null
            ? Pass("browser", $"Found browser '{browser}'.")
            : Warn("browser", "No Chromium-family browser was found on PATH.", project.Host == RaxViewsHost.CsWebUi
                ? $"CS-WebUI opens the app in an installed browser, preferring Chromium-family browsers, and falls back to the platform WebView. Install Chrome, Edge or Chromium, or set {CsWebUiBrowserPathVariable}."
                : $"The project references neither {DoctorProjectConfiguration.CsWebUiPackage} nor {DoctorProjectConfiguration.DesktopPackage}. A browser-based host prefers an installed Chromium-family browser; install Chrome, Edge or Chromium, or set {CsWebUiBrowserPathVariable}."));
    }

    internal const string CsWebUiBrowserPathVariable = "CSWEBUI_BROWSER_PATH";

    /// <summary>Finds a Chromium-family browser on this machine.</summary>
    internal static string? FindBrowser(IDoctorRuntime runtime)
    {
        string[] candidates = runtime.Platform.Os switch
        {
            "win" => ["msedge", "chrome", "chromium"],
            "osx" => ["/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"],
            _ => ["chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "microsoft-edge"],
        };
        return candidates.Select(runtime.FindExecutable).FirstOrDefault(static path => path is not null);
    }

    private static string DescribeTrain() =>
        string.Join(" and ", Authority.Train.Select(static repository => $"{repository.Name} {repository.Version}"));

    private static string DescribeDrift(string identity, string version, TrainRepository repository) =>
        $"{identity} {version} (expected {repository.Name} {repository.Version} or a later {LineOf(repository.Version)} release)";

    // The compatibility line of a version (D061.13): its minor before 1.0, its major from 1.0.
    private static string LineOf(string version) =>
        Version.TryParse(NormalizeVersion(version), out Version? parsed)
            ? parsed.Major == 0 ? $"0.{parsed.Minor}" : $"{parsed.Major}.x"
            : version;

    /// <summary>
    /// Whether a Command Line or Translations version is the train's or a later release of its line: the same minor
    /// before 1.0, the same major from 1.0 (D061.13). A prerelease of the train's version is older than it.
    /// </summary>
    internal static bool IsOnTrainLine(string actual, string train)
    {
        if (!Version.TryParse(NormalizeVersion(actual), out Version? actualVersion) ||
            !Version.TryParse(NormalizeVersion(train), out Version? trainVersion)) return false;
        if (actualVersion.Major != trainVersion.Major || (trainVersion.Major == 0 && actualVersion.Minor != trainVersion.Minor)) return false;
        if (actualVersion != trainVersion) return actualVersion > trainVersion;
        return !IsPrerelease(actual) || IsPrerelease(train);
    }

    private static bool IsPrerelease(string version)
    {
        int build = version.IndexOf('+');
        return (build < 0 ? version : version[..build]).Contains('-');
    }

    private static int? ParseTargetFrameworkMajor(string targetFramework)
    {
        if (!targetFramework.StartsWith("net", StringComparison.OrdinalIgnoreCase)) return null;
        string value = targetFramework[3..];
        int separator = value.IndexOf('.');
        if (separator >= 0) value = value[..separator];
        return int.TryParse(value, out int major) ? major : null;
    }

    private static string NormalizeVersion(string version)
    {
        int separator = version.IndexOfAny(['-', '+']);
        return separator > 0 ? version[..separator] : version;
    }

    // The Runic Artifex npm packages that run in Node and the rax-app starters declare engines.node ^24.18.0 || ^26.0.0
    // (D031.3). The compatibility set certifies Node 24; Node 26 is supported too, with a warning that names it.
    internal const string AdditionalNodeBaseline = "26.0.0";

    // The compatibility set certifies npm 12 (eng/toolchain.mjs), which no Node release ships yet. The supported Node
    // releases ship npm 11: Node 24.18.0 npm 11.16.0, Node 26.0.0 npm 11.12.1, the oldest (#1088). Nothing in the
    // starters needs npm 12 (lockfileVersion 3, npm ci --ignore-scripts), so npm 11 from that version is supported too,
    // with a warning that names the certified npm; the Node 26 Templates lane of ci.yml runs with Node 26's own npm.
    internal const string AdditionalNpmBaseline = "11.12.1";

    private static string Major(string version) => version.Split('.')[0];

    private static bool IsCompatibleToolVersion(string actual, string baseline) =>
        Version.TryParse(NormalizeVersion(actual), out Version? actualVersion) &&
        Version.TryParse(NormalizeVersion(baseline), out Version? baselineVersion) &&
        actualVersion.Major == baselineVersion.Major && actualVersion >= baselineVersion;

    private static string Compact(string text) => text.Length <= 300 ? text : text[..300] + "…";
    internal const string LaunchArgumentsCheck = "launch-arguments";

    /// <summary>
    /// <c>launch-arguments</c> (design/ide-run-debug §3.3, D084.2): the Window's arguments for the evaluated configuration
    /// on each surface. Warns when the project's <c>StartArguments</c> and a <c>Project</c> profile's
    /// <c>commandLineArgs</c> are both set (dotnet run drops the profile's, the others pass both; RAXDEV1020 in dev),
    /// when <c>launchSettings.json</c> cannot be read, and when a profile's <c>rax</c> object has a wrong key or value.
    /// </summary>
    internal static void CheckLaunchArguments(List<DoctorCheck> checks, string startArguments, LaunchSettings? settings, string configuration)
    {
        const string Remediation = "Keep each argument in one place: Debug-only arguments in a configuration-conditioned StartArguments, " +
            "per-run arguments in the launch profile. See docs/debugging.md, Arguments for Debug builds.";
        string project = startArguments.Trim();
        if (settings?.Error is { } error)
        {
            checks.Add(Warn(LaunchArgumentsCheck,
                $"{LaunchSettings.RelativePath} could not be read ({error}), so dotnet run, dotnet rax dev and the IDEs start the Window without its profiles.",
                $"Fix the file's JSON. {Remediation}"));
            return;
        }
        LaunchProfile[] both = project.Length == 0 || settings is null
            ? []
            : [.. settings.Profiles.Where(static profile => profile.IsProject && profile.CommandLineArgs.Trim().Length != 0)];
        string[] rax = settings is null
            ? []
            : [.. settings.Profiles.SelectMany(static profile => profile.RaxProblems.Select(problem => $"{profile.Name}: {problem}"))];
        var problems = new List<string>();
        foreach (LaunchProfile profile in both)
        {
            problems.Add($"{DevLaunch.BothArgumentsMessage(project, profile)} With profile '{profile.Name}' in {configuration}: " +
                $"dotnet run passes {project}; dotnet rax dev, Visual Studio and Runic Artifex DevKit pass {project} {profile.CommandLineArgs.Trim()}.");
        }
        if (rax.Length != 0) problems.Add($"The rax object of {LaunchSettings.RelativePath} is wrong: {string.Join("; ", rax)}.");
        if (problems.Count != 0)
        {
            checks.Add(Warn(LaunchArgumentsCheck, string.Join(" ", problems), both.Length != 0 ? Remediation
                : "rax takes \"dev\": \"no-window\" or \"off\", \"page\": true or false, and \"devArguments\": an array of strings."));
            return;
        }
        LaunchProfile? first = settings?.FirstProject;
        string profileText = first is null
            ? "no launch profile"
            : first.CommandLineArgs.Trim() is { Length: > 0 } arguments
                ? $"launch profile '{first.Name}' with {arguments}"
                : $"launch profile '{first.Name}' without arguments";
        checks.Add(Pass(LaunchArgumentsCheck, project.Length == 0
            ? $"The project sets no StartArguments in {configuration}; the Window starts with {profileText} on every surface."
            : $"Every surface starts the Window with the project's {project} in {configuration}, and {profileText}."));
    }

    private static DoctorCheck Pass(string name, string message) => new(DoctorStatus.Pass, name, message);
    private static DoctorCheck Warn(string name, string message, string remediation) => new(DoctorStatus.Warning, name, message, remediation);
    private static DoctorCheck Fail(string name, string message, string? remediation = null) => new(DoctorStatus.Failure, name, message, remediation);
}
