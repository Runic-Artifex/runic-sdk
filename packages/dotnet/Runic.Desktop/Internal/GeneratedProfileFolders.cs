using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Runic.Desktop.Internal;

// The browser profiles Runic generates when the application names none (DesktopWindowOptions.ProfilePath): the user data
// folder of one window's WebView2 or launched browser (runic-desktop-<browser>-*, such as runic-desktop-webview-*) and
// the WebView2 folder of a runic-host/1 session (runic-desktop-hosted-*, EphemeralDataStores). Each is a new directory
// in the temporary folder that holds the profile's cookies, storage and cache, deleted when its window or session ends.
// - Only this user can open it. On Linux and macOS it is created like mkdtemp(3), with mode 0700. On Windows a directory
//   inherits the temporary folder's ACL, in which other principals can have rights (a shared or redirected TEMP), so it
//   is created with an explicit protected ACL instead: this user and SYSTEM, with full control of the folder and what
//   it contains, owned by this user, nothing inherited. A directory of that name that existed before is not used. The
//   upload folder (Runic.Application.Views BridgeUploadFolder) is created the same way.
// - The marker file names the folder as one Runic generated, so the sweep never deletes a folder the application named.
// - The sweep: at the first generated profile of the process, every marked runic-desktop-* directory of the temporary
//   folder in which nothing changed for a day and that no process uses is deleted, so the profiles of runs that crashed
//   do not accumulate. "In use" is a browser process naming it on Linux (BrowserProfileProcesses), and on Windows a file
//   open in it, which makes renaming the directory fail; the folder is renamed before it is deleted, so a folder in use
//   is never partly deleted there. Links are never followed or deleted through, and another user's folders are left.
internal static class GeneratedProfileFolders
{
    internal const string Prefix = "runic-desktop-";
    internal const string MarkerName = "Runic.GeneratedProfile";
    // A marked folder renamed for deletion; a deletion that failed half-way is retried by a later sweep.
    private const string SweepPrefix = Prefix + "swept-";
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);
    private static int _swept;

    // A new profile folder runic-desktop-<kind>-* in the temporary folder, which only this user can open.
    internal static string Create(string kind)
    {
        var prefix = Prefix + kind + "-";
        var root = Path.GetTempPath();
        if (Interlocked.Exchange(ref _swept, 1) == 0)
            _ = Task.Run(() => Sweep(root, DateTime.UtcNow));
        var folder = OperatingSystem.IsWindows() ? CreateWindows(root, prefix) : Directory.CreateTempSubdirectory(prefix).FullName;
        File.WriteAllBytes(Path.Combine(folder, MarkerName), []);
        return folder;
    }

    [SupportedOSPlatform("windows")]
    internal static string CreateWindows(string root, string prefix)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var folder = Path.Combine(root, prefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
            if (Directory.Exists(folder) || File.Exists(folder)) continue;
            try
            {
                new DirectoryInfo(folder).Create(PrivateSecurity());
            }
            catch (IOException) when (Directory.Exists(folder) || File.Exists(folder))
            {
                continue;
            }
            if (IsPrivateWindowsDirectory(folder)) return folder;
        }
        throw new IOException("No browser profile folder can be created that only this user can open.");
    }

    // This user and SYSTEM, with full control of the folder and what it contains; nothing inherited from the base.
    [SupportedOSPlatform("windows")]
    internal static DirectorySecurity PrivateSecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var user = WindowsIdentity.GetCurrent().User!;
        security.SetOwner(user);
        foreach (var identity in new IdentityReference[] { user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    // The folder as CreateWindows made it: a directory, not a link, owned by this user, with a protected ACL.
    [SupportedOSPlatform("windows")]
    internal static bool IsPrivateWindowsDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var security = info.GetAccessControl();
        return security.AreAccessRulesProtected
            && security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner && owner == WindowsIdentity.GetCurrent().User;
    }

    // Deletes the marked runic-desktop-* directories of root (and the swept ones a failed deletion left) in which nothing
    // changed since StaleAfter before now and that no process uses.
    internal static void Sweep(string root, DateTime now)
    {
        IEnumerable<DirectoryInfo> candidates;
        try
        {
            candidates = new DirectoryInfo(root).EnumerateDirectories(Prefix + "*");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }
        try
        {
            foreach (var directory in candidates)
            {
                try
                {
                    SweepOne(directory, now);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Another user's folder, or one whose files are in use.
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The temporary folder could not be listed further.
        }
    }

    private static void SweepOne(DirectoryInfo directory, DateTime now)
    {
        if (directory.LinkTarget is not null || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        var swept = directory.Name.StartsWith(SweepPrefix, StringComparison.Ordinal);
        if (!swept)
        {
            var marker = new FileInfo(Path.Combine(directory.FullName, MarkerName));
            if (!marker.Exists || marker.LinkTarget is not null) return;
        }
        var newest = directory.LastWriteTimeUtc;
        foreach (var entry in directory.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            if (entry.LinkTarget is null && entry.LastWriteTimeUtc > newest) newest = entry.LastWriteTimeUtc;
        if (now - newest < StaleAfter) return;
        if (BrowserProfileProcesses.FindUser(directory.FullName) is not null) return;
        var target = directory.FullName;
        if (!swept)
        {
            // On Windows, renaming fails while a file in the folder is open, so a profile in use is left whole.
            target = Path.Combine(directory.Parent!.FullName, SweepPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
            directory.MoveTo(target);
        }
        // Recursive deletion removes links inside the folder, never their targets.
        Directory.Delete(target, recursive: true);
    }
}
