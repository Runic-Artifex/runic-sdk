using Microsoft.Win32;
using TUnit.Core;

namespace RunicArtifex.Platform.Windows.Tests;

internal sealed class LoginStartupTests
{
    // Pure quoting; runs on every OS.
    [Test]
    public void QuotesArgumentsAsWindowsReadsThem()
    {
#pragma warning disable CA1416 // Quote is pure string handling; nothing here calls native code.
        Check(WindowsLoginStartup.Quote("plain") == "plain");
        Check(WindowsLoginStartup.Quote("") == "\"\"");
        Check(WindowsLoginStartup.Quote(@"C:\Program Files\App\app.exe") == "\"C:\\Program Files\\App\\app.exe\"");
        Check(WindowsLoginStartup.Quote("say \"hi\"") == "\"say \\\"hi\\\"\"");
        Check(WindowsLoginStartup.Quote(@"ends in \ ") == "\"ends in \\ \"");
        Check(WindowsLoginStartup.Quote(@"dir with space\") == "\"dir with space\\\\\"");
#pragma warning restore CA1416
    }

    // An MSIX package's process uses its package's AppUserModelID for notifications; an unpackaged one the ID it passes.
    [Test]
    public void NotificationsUseThePackageApplicationId()
    {
        Check(WindowsPackageIdentity.NotificationsApplicationId("org.example.App", null) == "org.example.App");
        Check(WindowsPackageIdentity.NotificationsApplicationId("org.example.App", "Example.App_1a2b3c4d5e6f7!App") == "Example.App_1a2b3c4d5e6f7!App");
    }

    // The runner's test process has no package identity, read through GetCurrentApplicationUserModelId, and a packaged
    // process gets the package's startup task instead of the Run key, whose HKCU writes Windows redirects into the
    // package. Without a package, as here, the startup task reports unavailable; the packaging job turns a real one on
    // and off.
    [Test, Explicit, Category("NativeLoginStartup")]
    public async Task PackageIdentityAsync()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Package identity requires Windows.");
        Check(WindowsPackageIdentity.Current is null);
        Check(WindowsPlatformProvider.CreateLoginStartup("org.example.App", null) is WindowsLoginStartup);
        var packaged = WindowsPlatformProvider.CreateLoginStartup("org.example.App", "Example.App_1a2b3c4d5e6f7!App");
        Check(packaged is WindowsStartupTask);
        Check(await packaged.IsEnabledAsync() is PlatformResult<bool>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable });
        Check(await packaged.EnableAsync(new LoginStartupRequest([])) is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable });
        Check(await packaged.DisableAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable });
    }

    // The Run and StartupApproved keys, in a scratch key under the current user.
    [Test, Explicit, Category("NativeLoginStartup")]
    public async Task RunKeyAsync()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Login startup requires Windows.");
        string root = @"Software\RunicArtifex.Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            var startup = new WindowsLoginStartup("org.example.App", root + @"\Run", root + @"\Approved");
            Check(await startup.IsEnabledAsync() is PlatformResult<bool>.Success { Value: false });
            Check(await startup.EnableAsync(new LoginStartupRequest(["--background", "two words"])) is PlatformResult<PlatformUnit>.Success);
            using (var run = Registry.CurrentUser.OpenSubKey(root + @"\Run"))
                Check(run?.GetValue("org.example.App") is string command && command.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase)
                    && command.EndsWith(" --background \"two words\"", StringComparison.Ordinal));
            Check(await startup.IsEnabledAsync() is PlatformResult<bool>.Success { Value: true });

            // Task Manager turned it off.
            using (var approved = Registry.CurrentUser.CreateSubKey(root + @"\Approved"))
                approved.SetValue("org.example.App", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
            Check(await startup.IsEnabledAsync() is PlatformResult<bool>.Success { Value: false });
            Check(await startup.EnableAsync(new LoginStartupRequest([])) is PlatformResult<PlatformUnit>.Failed { Code: PlatformFailureCode.PermissionDenied });

            // Disabling forgets the user's choice, so the application can enable it again.
            Check(await startup.DisableAsync() is PlatformResult<PlatformUnit>.Success);
            using (var approved = Registry.CurrentUser.OpenSubKey(root + @"\Approved"))
                Check(approved?.GetValue("org.example.App") is null);
            Check(await startup.EnableAsync(new LoginStartupRequest([])) is PlatformResult<PlatformUnit>.Success);
            Check(await startup.IsEnabledAsync() is PlatformResult<bool>.Success { Value: true });

            Check(await startup.DisableAsync() is PlatformResult<PlatformUnit>.Success);
            using (var run = Registry.CurrentUser.OpenSubKey(root + @"\Run"))
                Check(run?.GetValue("org.example.App") is null);
            Console.WriteLine("PASS Windows login startup: Run value written, quoted, read, respected when turned off, removed, enabled again.");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Login startup check failed.");
    }
}
