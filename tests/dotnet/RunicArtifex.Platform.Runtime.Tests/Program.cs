using Microsoft.Testing.Platform.Builder;
using RunicArtifex.Desktop;

namespace RunicArtifex.Platform.Runtime.Tests;

/// <summary>
/// The entry point is hand-written because the opt-in native cases on macOS need the AppKit event loop on the process
/// main thread (<see cref="DesktopEventLoop.Run(Func{Task})"/>), which the generated entry point does not start. When a
/// native category is selected, the whole test application runs inside that loop, as the former
/// <c>--native-services</c> and <c>--native-select</c> modes did; the <c>NativeAppKit</c> and <c>NativeAppearance</c> categories run there too. Every other run is the ordinary test application.
/// </summary>
internal static class Program
{
#pragma warning disable TUnit0034 // The generated test entry point is disabled; this one also starts the macOS event loop.
    public static int Main(string[] args)
#pragma warning restore TUnit0034
    {
        // The running instance in another process, for the forwarding test (ApplicationInstanceTests).
        if (args is ["--instance-primary", var directory]) return ApplicationInstanceTests.RunPrimaryAsync(directory).GetAwaiter().GetResult();
        if (args is ["--instance-replier", var replierDirectory]) return ApplicationInstanceTests.RunReplierAsync(replierDirectory).GetAwaiter().GetResult();
        // Started by the D-Bus daemon from the service file of the D-Bus activation test (OpenRequestsTests).
        if (args is ["--open-probe", var activationId, var activationScheme, "--dbus-probe", var activationLog])
            return OpenRequestsTests.RunDBusProbeAsync(activationId, activationScheme, activationLog).GetAwaiter().GetResult();
        // Started by gio through the desktop entry the open-registration test registered (OpenRequestsTests): the
        // probe's ID and scheme come from gio's environment.
        if (Environment.GetEnvironmentVariable("RAX_OPEN_PROBE")?.Split(' ') is [var probeId2, var probeScheme2])
            return OpenRequestsTests.RunProbeAsync(probeId2, probeScheme2, args).GetAwaiter().GetResult();
        // The running instance that a desktop registration starts, for the open-request test (OpenRequestsTests).
        if (args is ["--open-probe", var probeId, var probeScheme, .. var probeArguments])
            return OpenRequestsTests.RunProbeAsync(probeId, probeScheme, probeArguments).GetAwaiter().GetResult();
        // Started by the Windows shell through the scheme the open-registration test registered (OpenRequestsTests).
        if (args is [var opened] && OpenRequestsTests.RegisteredProbe(opened) is var (registeredId, registeredScheme))
            return OpenRequestsTests.RunProbeAsync(registeredId, registeredScheme, args).GetAwaiter().GetResult();
        // Run from the bundles the CI scripts build around this executable: registration of the open probe with Launch
        // Services and its launches by LaunchServices (MacOpenEventsNativeTests), and bookmarks in the App Sandbox
        // fixture (MacBookmarksNativeTests). With other arguments, such as a filter, the bundle runs the tests.
        if (OperatingSystem.IsMacOS() && Environment.ProcessPath is { } path && path.Contains(".app/Contents/MacOS/", StringComparison.Ordinal))
        {
            if (args is ["--registration-probe"]) return MacOpenEventsNativeTests.RunRegistrationProbe();
            if (args is ["--bookmark-probe", var outside]) return MacBookmarksNativeTests.RunSandboxProbe(outside);
            if (args.Length == 0) return MacOpenEventsNativeTests.RunBundleProbe(path[..(path.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal) + 4)]);
        }
        if (OperatingSystem.IsMacOS() && args.Any(static arg => arg.Contains("Category=NativeServices", StringComparison.Ordinal)
            || arg.Contains("Category=NativeSelect", StringComparison.Ordinal) || arg.Contains("Category=NativeAppKit", StringComparison.Ordinal)
            || arg.Contains("Category=NativeAppearance", StringComparison.Ordinal)
            || arg.Contains("Category=NativeOpenEvents", StringComparison.Ordinal)))
        {
            int exitCode = 1;
            DesktopEventLoop.Run(async () => exitCode = await RunTestsAsync(args));
            return exitCode;
        }
        return RunTestsAsync(args).GetAwaiter().GetResult();
    }

    private static async Task<int> RunTestsAsync(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args).ConfigureAwait(false);
        builder.AddSelfRegisteredExtensions(args);
        using ITestApplication application = await builder.BuildAsync().ConfigureAwait(false);
        return await application.RunAsync().ConfigureAwait(false);
    }
}
