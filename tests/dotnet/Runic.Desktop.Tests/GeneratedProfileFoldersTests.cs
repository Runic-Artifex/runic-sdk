using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using TUnit.Core;
using Runic.Desktop.Internal;

namespace Runic.Desktop.Tests;

// The profiles Runic generates when the application names none: only this user can open them (on Windows through an
// explicit ACL), and a later run sweeps the ones a crash left, never one a run holds.
public sealed class GeneratedProfileFoldersTests
{
    [Test]
    public async Task WindowsFolderGrantsOnlyTheUserAndSystem()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("The ACL applies on Windows.");
            return;
        }
        var root = Directory.CreateTempSubdirectory("runic-profile-acl-test-");
        try
        {
            var folder = GeneratedProfileFolders.CreateWindows(root.FullName, "runic-desktop-webview-");
            Assert.StartsWith(Path.Combine(root.FullName, "runic-desktop-webview-"), folder);
            AssertOwnerOnly(folder);
            // What WebView2 creates inside gets the same entries.
            var inner = Directory.CreateDirectory(Path.Combine(folder, "EBWebView")).FullName;
            File.WriteAllText(Path.Combine(inner, "Local State"), "{}");
            Assert.Equal(ExpectedIdentities(), FileIdentities(Path.Combine(inner, "Local State")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
        await Task.CompletedTask;
    }

    [Test]
    public async Task CreatesAMarkedFolderOnlyThisUserCanOpen()
    {
        var folder = GeneratedProfileFolders.Create("webview");
        try
        {
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "runic-desktop-webview-"), folder);
            var marker = Path.Combine(folder, GeneratedProfileFolders.MarkerName);
            Assert.Equal(new[] { marker }, Directory.GetFileSystemEntries(folder));
            Assert.Equal(0L, new FileInfo(marker).Length);
            // The run holds the marker until it deletes the folder.
            Assert.ThrowsAny<IOException>(() => new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());
            if (OperatingSystem.IsWindows()) AssertOwnerOnly(folder);
            else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
        finally
        {
            GeneratedProfileFolders.Release(folder);
            Directory.Delete(folder, recursive: true);
        }
        await Task.CompletedTask;
    }

    // sdk#1490: a folder whose run is alive is never swept, however long nothing in it changed and whatever browser (or
    // none) uses it; once the run lets go of it, it is.
    [Test]
    public async Task SweepLeavesAFolderItsRunHolds()
    {
        var root = Directory.CreateTempSubdirectory("runic-profile-sweep-test-");
        try
        {
            var held = Profile(root.FullName, "runic-desktop-firefox-held", marked: false, age: TimeSpan.FromDays(2));
            GeneratedProfileFolders.Mark(held);
            var later = DateTime.UtcNow + TimeSpan.FromDays(2);

            GeneratedProfileFolders.Sweep(root.FullName, later);
            Assert.True(File.Exists(Path.Combine(held, "Default", "Cookies")));

            GeneratedProfileFolders.Release(held);
            GeneratedProfileFolders.Sweep(root.FullName, later);
            Assert.Empty(root.EnumerateFileSystemInfos());
        }
        finally
        {
            root.Delete(recursive: true);
        }
        await Task.CompletedTask;
    }

    // A held file has its name only once it is held, and creating one where a file exists leaves that file alone.
    [Test]
    public async Task AHeldFileIsHeldUnderItsName()
    {
        var root = Directory.CreateTempSubdirectory("runic-held-file-test-");
        try
        {
            var path = Path.Combine(root.FullName, "owner");
            using (HeldFiles.Create(path))
            {
                Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(root.FullName));
                Assert.ThrowsAny<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());
            }
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None).Dispose();

            Assert.ThrowsAny<IOException>(() => HeldFiles.Create(path).Dispose());
            Assert.Equal(new[] { path }, Directory.GetFileSystemEntries(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
        await Task.CompletedTask;
    }

    [Test]
    public async Task SweepRemovesOnlyStaleGeneratedFolders()
    {
        var root = Directory.CreateTempSubdirectory("runic-profile-sweep-test-");
        try
        {
            var stale = Profile(root.FullName, "runic-desktop-webview-stale", marked: true, age: TimeSpan.FromDays(2));
            var staleHosted = Profile(root.FullName, "runic-desktop-hosted-stale", marked: true, age: TimeSpan.FromDays(2));
            var fresh = Profile(root.FullName, "runic-desktop-webview-fresh", marked: true, age: TimeSpan.FromHours(1));
            // A ProfilePath the application named: no marker, so it is never swept.
            var named = Profile(root.FullName, "runic-desktop-webview-mine", marked: false, age: TimeSpan.FromDays(30));
            // A folder whose deletion failed half-way after it was renamed.
            var leftover = Profile(root.FullName, "runic-desktop-swept-0123456789abcdef", marked: false, age: TimeSpan.FromDays(2));
            // A stale marked folder with one file changed recently counts as in use.
            var touched = Profile(root.FullName, "runic-desktop-chrome-touched", marked: true, age: TimeSpan.FromDays(2));
            File.SetLastWriteTimeUtc(Path.Combine(touched, "Default", "Cookies"), DateTime.UtcNow);

            GeneratedProfileFolders.Sweep(root.FullName, DateTime.UtcNow);

            Assert.False(Directory.Exists(stale));
            Assert.False(Directory.Exists(staleHosted));
            Assert.False(Directory.Exists(leftover));
            Assert.True(Directory.Exists(fresh));
            Assert.True(Directory.Exists(named));
            Assert.True(File.Exists(Path.Combine(named, "Default", "Cookies")));
            Assert.True(Directory.Exists(touched));
            Assert.Equal(new[] { fresh, named, touched }.Order(), root.EnumerateDirectories().Select(static entry => entry.FullName).Order());
        }
        finally
        {
            root.Delete(recursive: true);
        }
        await Task.CompletedTask;
    }

    [Test]
    public async Task SweepLeavesAFolderInUse()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) Skip.Test("Use is detected on Windows and Linux.");
        var root = Directory.CreateTempSubdirectory("runic-profile-sweep-test-");
        try
        {
            var profile = Profile(root.FullName, "runic-desktop-webview-busy", marked: true, age: TimeSpan.FromDays(2));
            var cookies = Path.Combine(profile, "Default", "Cookies");
            if (OperatingSystem.IsWindows())
            {
                // A running WebView2 holds files of its profile open: the folder is not renamed, so none of it goes.
                using (new FileStream(cookies, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    GeneratedProfileFolders.Sweep(root.FullName, DateTime.UtcNow);
                }
            }
            else
            {
                // A browser process that names the profile; "; true" keeps the shell from replacing itself with sleep.
                using var process = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "sleep 60; true", "--user-data-dir=" + profile]))!;
                try
                {
                    // Until the child has run exec, its command line is still this process's.
                    for (var wait = 0; wait < 200 && BrowserProfileProcesses.FindUser(profile) is null; wait++) await Task.Delay(25);
                    Assert.Equal(process.Id, BrowserProfileProcesses.FindUser(profile));
                    GeneratedProfileFolders.Sweep(root.FullName, DateTime.UtcNow);
                }
                finally
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
            }
            Assert.True(File.Exists(cookies));
            Assert.True(File.Exists(Path.Combine(profile, GeneratedProfileFolders.MarkerName)));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // A profile folder with a file in a subfolder, all last written age ago.
    private static string Profile(string root, string name, bool marked, TimeSpan age)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        var inner = Directory.CreateDirectory(Path.Combine(folder, "Default")).FullName;
        var time = DateTime.UtcNow - age;
        var cookies = Path.Combine(inner, "Cookies");
        File.WriteAllText(cookies, "cookies");
        File.SetLastWriteTimeUtc(cookies, time);
        if (marked)
        {
            var marker = Path.Combine(folder, GeneratedProfileFolders.MarkerName);
            File.WriteAllBytes(marker, []);
            File.SetLastWriteTimeUtc(marker, time);
        }
        Directory.SetLastWriteTimeUtc(inner, time);
        Directory.SetLastWriteTimeUtc(folder, time);
        return folder;
    }

    // The identities a file's ACL grants anything.
    [SupportedOSPlatform("windows")]
    private static HashSet<string> FileIdentities(string path) =>
        new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(static rule => rule.IdentityReference.Value).ToHashSet();

    [SupportedOSPlatform("windows")]
    private static HashSet<string> ExpectedIdentities() =>
    [
        WindowsIdentity.GetCurrent().User!.Value,
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
    ];

    // Protected, owned by this user, and only this user and SYSTEM with full control, inherited by what it contains.
    [SupportedOSPlatform("windows")]
    private static void AssertOwnerOnly(string folder)
    {
        var security = new DirectoryInfo(folder).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(WindowsIdentity.GetCurrent().User, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Assert.All(rules, static rule =>
        {
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.False(rule.IsInherited);
            Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights & FileSystemRights.FullControl);
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, rule.InheritanceFlags);
        });
        Assert.Equal(ExpectedIdentities(), rules.Select(static rule => rule.IdentityReference.Value).ToHashSet());
    }
}
