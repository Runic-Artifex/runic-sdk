using System.Runtime.Versioning;
using RunicArtifex.Platform.Administration.Windows.GroupPolicy;
using RunicArtifex.Platform.Administration.Windows.Accounts;
using System.Security.Principal;
using System.Collections.Immutable;
using RunicArtifex.Platform.Administration.Windows.Internal;
using RunicArtifex.Platform.Administration.Windows.DirectoryServices;
using RunicArtifex.Platform.Administration.Windows.SystemInformation;
using RunicArtifex.Platform.Administration.Windows.Networks;
using RunicArtifex.Platform.Administration.Windows.Shares;
using System.DirectoryServices.Protocols;
using System.Net;
using System.Net.Sockets;
using RunicArtifex.Platform.Administration.Windows.Firewall;
using RunicArtifex.Platform.Administration.Windows.Tasks;
using RunicArtifex.Platform.Administration.Windows;
using RunicArtifex.Platform.Administration.Windows.Processes;
using RunicArtifex.Platform.Administration.Windows.Services;
using RunicArtifex.Platform.Administration.Windows.Shortcuts;
using TUnit.Core;
using TUnit.Core.Enums;

namespace RunicArtifex.Platform.Administration.Windows.Tests;

// The former runner printed "SKIP Windows native administration tests." and ran nothing on other operating systems;
// RunOn reports these cases as skipped there in the same way.
[SupportedOSPlatform("windows")]
[RunOn(OS.Windows)]
internal sealed class NativeTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [Test]
    public async Task CheckGeneratedClientsAsync()
    {
        var firewall = new WindowsFirewallClient();
        Check((await firewall.GetProfilesAsync()).Length == 3, "Expected all firewall profiles.");
        _ = await firewall.EnumerateAsync();
        var missing = "RaxMissing-" + Guid.NewGuid().ToString("N");
        Check(await firewall.FindAsync(missing) is null, "Missing firewall rule must remain absent.");
        try
        {
            await firewall.CreateAsync(new(missing, FirewallDirection.Inbound, FirewallAction.Block)
            { Protocol = FirewallProtocol.IcmpV4, LocalPorts = "80" });
            throw new InvalidOperationException("Invalid firewall specification reached native creation.");
        }
        catch (ArgumentException) { }
        try
        {
            await firewall.CreateAsync(new(missing, FirewallDirection.Inbound, FirewallAction.Allow) { RemoteAddresses = "10.0.0.1" });
            throw new InvalidOperationException("Unscoped inbound allow rule reached native creation.");
        }
        catch (ArgumentException) { }
        Check((new FirewallRuleSpecification(missing, FirewallDirection.Inbound, FirewallAction.Block).Profiles & FirewallProfiles.Public) == 0,
            "Firewall rules must not default to the Public profile.");
        var shares = new WindowsShareClient();
        _ = await shares.EnumerateAsync();
        Check(await shares.FindAsync(missing) is null, "Missing share must remain absent.");
        Console.WriteLine("PASS Generated firewall and SMB inspection, missing lookups and validation.");
    }

    [Test]
    public void CheckDuplicateShareError()
    {
        var error = NativeError.Win32("Create SMB share", 2118); // NERR_DuplicateShare
        Check(error.Category == AdministrationErrorCategory.Conflict, "Duplicate SMB share must be a conflict.");
        Check(error.NativeErrorDomain == NativeErrorDomain.Win32 && error.NativeErrorCode == 2118 &&
            error.Operation == "Create SMB share", "Conflict classification must retain the native error identity.");
    }

    [Test]
    public async Task CheckShortcutsAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "RaxAdmin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var client = new WindowsShellLinkClient();
            var path = Path.Combine(folder, "Überprüfung.lnk");
            var target = Path.Combine(folder, "Ziel ä.txt");
            await File.WriteAllTextAsync(target, "fixture");
            Check(await client.FindAsync(path) is null, "Missing shortcut must return null.");
            var specification = new ShellLinkSpecification(target)
            {
                Arguments = "--name \"Schüler ä\"",
                WorkingDirectory = folder,
                Description = "Beschreibung ä",
                Icon = new(target, -12),
                ShowState = ShellLinkShowState.Maximized,
                Hotkey = 0x0241
            };
            await client.CreateAsync(path, specification);
            var before = await client.FindAsync(path) ?? throw new InvalidOperationException("Created link missing.");
            Check(before.TargetPath == target && before.Arguments == specification.Arguments, "Target/arguments did not roundtrip.");
            Check(before.Description == specification.Description && before.WorkingDirectory == folder, "Unicode metadata did not roundtrip.");
            Check(before.Icon == specification.Icon && before.ShowState == ShellLinkShowState.Maximized && before.Hotkey == specification.Hotkey, "Icon/show state/hotkey did not roundtrip.");
            try { await client.CreateAsync(path, new(target)); throw new InvalidOperationException("Duplicate shortcut was overwritten."); }
            catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.Conflict, "Duplicate shortcut was not classified as conflict."); }
            await client.UpdateAsync(path, new() { Description = "Changed" });
            var updated = await client.FindAsync(path);
            Check(updated == before with { Description = "Changed" }, "Selected-field update lost unrelated metadata.");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try { await client.UpdateAsync(path, new() { Description = "Should not be written" }, cancellation.Token); throw new InvalidOperationException("Cancellation ignored."); }
            catch (OperationCanceledException) { }
            Check(await client.FindAsync(path) == updated, "Cancelled update changed the file.");
            var originalBytes = await File.ReadAllBytesAsync(path);
            var resolved = await client.ResolveAsync(path, TimeSpan.FromSeconds(1));
            Check(resolved.TargetPath == target, "Explicit resolution failed.");
            var resolvedBytes = await File.ReadAllBytesAsync(path); Check(originalBytes.SequenceEqual(resolvedBytes), "Resolution wrote the source link.");
            await client.CreateAsync(path, specification with { Arguments = "replacement" }, true);
            Check((await client.FindAsync(path))?.Arguments == "replacement", "Explicit replacement failed.");
            var unc = Path.Combine(folder, "unc.lnk");
            await client.CreateAsync(unc, new(@"\\rax-invalid-host\share\target.txt"));
            Check((await client.FindAsync(unc))?.TargetPath == @"\\rax-invalid-host\share\target.txt", "UNC target did not roundtrip.");
            await File.WriteAllTextAsync(path, "invalid shell link");
            try { _ = await client.FindAsync(path); throw new InvalidOperationException("Malformed shortcut accepted."); }
            catch (WindowsAdministrationException) { }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Test]
    public async Task CheckTaskInspectionAsync()
    {
        var client = new WindowsTaskSchedulerClient();
        var folders = await client.EnumerateFoldersAsync();
        Check(folders.Length > 0, "Task Scheduler folders unavailable on fixture.");
        _ = await client.EnumerateAsync();
        Check(await client.FindAsync("\\RaxMissing-" + Guid.NewGuid().ToString("N")) is null, "Missing task must return null.");
        Console.WriteLine("PASS Native Task Scheduler connection, folder/task enumeration and missing lookup.");
    }
    [Test]
    public async Task CheckFirewallInspectionAsync()
    {
        var client = new WindowsFirewallClient();
        Check((await client.GetProfilesAsync()).Length == 3, "Expected all firewall profiles.");
        _ = await client.EnumerateAsync();
        Check(await client.FindAsync("RaxMissing-" + Guid.NewGuid().ToString("N")) is null, "Missing firewall rule must return null.");
        Console.WriteLine("PASS Native firewall profile and rule enumeration; missing rule lookup.");
    }
    // sdk#740: DeleteAllAsync removes every rule of a name, as netsh does. The rules are disabled outbound blocks for
    // programs that do not exist; netsh adds the duplicates, which CreateAsync refuses.
    [Test]
    public async Task CheckFirewallDeleteAllAsync()
    {
        if (!Environment.IsPrivilegedProcess) Skip.Test("Creating firewall rules requires an elevated process.");
        var name = "RaxTest-" + Guid.NewGuid().ToString("N");
        var client = new WindowsFirewallClient(new FirewallClientOptions { WriteWhenLocalPolicyOverridden = true });
        var state = await client.GetLocalPolicyStateAsync();
        Check(Enum.IsDefined(state), "Unexpected local policy state: " + state);
        var program = Path.Combine(Path.GetTempPath(), name);
        try
        {
            await client.CreateAsync(new(name, FirewallDirection.Outbound, FirewallAction.Block) { Enabled = false, ApplicationPath = program + "-a.exe" });
            foreach (var suffix in new[] { "b", "c" })
                Netsh($"advfirewall firewall add rule name=\"{name}\" dir=out action=block enable=no program=\"{program}-{suffix}.exe\"");
            Check((await client.EnumerateAsync()).Count(rule => rule.Identity.Name == name) == 3, "Expected three rules of one name.");
            try { _ = await client.FindAsync(name); throw new InvalidOperationException("An ambiguous name was resolved."); }
            catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.Conflict, "An ambiguous name must be a conflict."); }
            Check(await client.DeleteAllAsync(name.ToUpperInvariant()) == 3, "DeleteAllAsync did not delete the three rules.");
            Check(await client.DeleteAllAsync(name) == 0, "A second DeleteAllAsync found rules.");
            Check(!(await client.EnumerateAsync()).Any(rule => rule.Configuration.ApplicationPath.StartsWith(program, StringComparison.OrdinalIgnoreCase)),
                "A deleted rule remained under another name.");
        }
        finally { Netsh($"advfirewall firewall delete rule name=\"{name}\"", ignoreExitCode: true); }
        Console.WriteLine($"PASS Firewall rules of one name deleted together; local policy state {state}.");
    }

    private static void Netsh(string arguments, bool ignoreExitCode = false) => Run("netsh", arguments, ignoreExitCode);

    private static void Run(string program, string arguments, bool ignoreExitCode = false)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(program, arguments)
        { UseShellExecute = false, RedirectStandardOutput = true }) ?? throw new InvalidOperationException(program + " did not start.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Check(ignoreExitCode || process.ExitCode == 0, $"{program} {arguments} failed ({process.ExitCode}): {output}");
    }

    // sdk#738: groups by well-known SID, independent of the UI language.
    [Test]
    public async Task CheckLocalGroupsAsync()
    {
        var client = new WindowsLocalGroupClient();
        var administrators = new AccountReference.Sid(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        var name = await client.GetGroupNameAsync(administrators);
        var expected = administrators.Value.Translate(typeof(NTAccount)).Value;
        Check(expected.EndsWith(@"\" + name, StringComparison.OrdinalIgnoreCase), $"Administrators resolved to {name}, not {expected}.");
        var members = await client.EnumerateMembersAsync(administrators);
        Check(members.Length > 0, "Administrators has no members.");
        Check((await client.EnumerateMembersAsync(new AccountReference.Name(name))).SequenceEqual(members), "Name and SID address different groups.");
        try { _ = await client.EnumerateMembersAsync(new AccountReference.Name("RaxMissing-" + Guid.NewGuid().ToString("N")[..8])); throw new InvalidOperationException("A missing group had members."); }
        catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.NotFound, $"A missing group must be NotFound, not {error.Category} ({error.NativeErrorCode})."); }
        Console.WriteLine($"PASS Local group by well-known SID ({name}), {members.Length} members, missing group NotFound.");
    }

    // A temporary local group, so membership changes touch nothing else; its member is the well-known Authenticated Users.
    [Test]
    public async Task CheckLocalGroupMembershipChangesAsync()
    {
        if (!Environment.IsPrivilegedProcess) Skip.Test("Changing local groups requires an elevated process.");
        var group = "RaxTest-" + Guid.NewGuid().ToString("N")[..8];
        Run("net", $"localgroup {group} /add");
        try
        {
            var client = new WindowsLocalGroupClient();
            var reference = new AccountReference.Name(group);
            var sid = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
            var bySid = new AccountReference.Sid(sid);
            var byName = new AccountReference.Name(sid.Translate(typeof(NTAccount)).Value);
            Check((await client.EnumerateMembersAsync(reference)).IsEmpty, "A new group has members.");
            Check(await client.AddMemberAsync(reference, bySid), "The first add did not add.");
            Check(!await client.AddMemberAsync(reference, byName), "Adding a member twice must report already a member.");
            var members = await client.EnumerateMembersAsync(reference);
            Check(members.Length == 1 && members[0].Sid == sid && members[0].Kind == AccountKind.WellKnownGroup
                && string.Equals(members[0].Name, byName.Value, StringComparison.OrdinalIgnoreCase), "Unexpected members: " + string.Join(", ", members));
            Check(await client.RemoveMemberAsync(reference, byName), "The removal did not remove.");
            Check(!await client.RemoveMemberAsync(reference, bySid), "Removing a non-member must report not a member.");
            try { await client.AddMemberAsync(reference, new AccountReference.Name(@"RaxMissing\nobody-" + group)); throw new InvalidOperationException("A missing account was added."); }
            catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.NotFound, $"A missing member must be NotFound, not {error.Category} ({error.NativeErrorCode})."); }
        }
        finally { Run("net", $"localgroup {group} /delete", ignoreExitCode: true); }
        Console.WriteLine("PASS Local group membership: added, already a member, enumerated, removed, not a member.");
    }

    [Test]
    public void CheckLdapTransport()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var connection = new LdapConnection(new LdapDirectoryIdentifier("127.0.0.1", port));
        connection.Timeout = TimeSpan.FromSeconds(1);
        connection.AuthType = AuthType.Negotiate;
        try { connection.Bind(); throw new InvalidOperationException("Unexpected LDAP endpoint on temporary port."); }
        catch (LdapException error) { Check(error.ErrorCode is 81 or 82 or 85 or 91, "Unexpected LDAP failure: " + error.ErrorCode); }
        Console.WriteLine("PASS LDAP native transport initialization and unavailable-endpoint failure; domain operations require a fixture.");
    }
    [Test]
    public async Task CheckLdapConnectionReuseAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var options = new DirectoryConnectionOptions("127.0.0.1") { Port = port, Timeout = TimeSpan.FromSeconds(1), ReuseConnection = true };
        using (var reusing = new WindowsDirectoryClient(options))
        {
            // A failed bind leaves no connection behind; the next operation binds again rather than reusing a broken one.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try { _ = await reusing.ReadRootDseAsync(["dnsHostName"]); throw new InvalidOperationException("Unexpected LDAP endpoint on temporary port."); }
                catch (WindowsAdministrationException error)
                {
                    Check(error.NativeErrorDomain == NativeErrorDomain.Ldap && error.Category == AdministrationErrorCategory.Unavailable,
                        $"Unexpected reused-connection failure: {error.NativeErrorDomain} {error.NativeErrorCode} {error.Category}.");
                }
            }
            // Operations on one reusing client run one at a time and fail independently.
            var concurrent = Enumerable.Range(0, 3).Select(async index =>
            {
                try { _ = await reusing.FindAsync("DC=rax,DC=test", ["distinguishedName"]); return false; }
                catch (WindowsAdministrationException) { return true; }
            }).ToArray();
            Check((await Task.WhenAll(concurrent)).All(failed => failed), "Concurrent operations on a reusing client did not all fail.");
            reusing.Dispose();
            try { _ = reusing.ReadRootDseAsync(["dnsHostName"]); throw new InvalidOperationException("A disposed client started an operation."); }
            catch (ObjectDisposedException) { }
        }
        var perOperation = new WindowsDirectoryClient(options with { ReuseConnection = false });
        perOperation.Dispose();
        try { _ = perOperation.ReadRootDseAsync(["dnsHostName"]); throw new InvalidOperationException("A disposed client started an operation."); }
        catch (ObjectDisposedException) { }
        Console.WriteLine("PASS LDAP connection reuse: failed binds are not kept, operations are serialized, disposal is final.");
    }
    [Test]
    public async Task CheckInventoryAsync()
    {
        var system = new WindowsSystemInformationClient();
        var nativeVersion = system.GetOperatingSystem().Version; var managedVersion = Environment.OSVersion.Version;
        Check(nativeVersion.Major == managedVersion.Major && nativeVersion.Minor == managedVersion.Minor && nativeVersion.Build == managedVersion.Build, $"Native OS version mismatch: {nativeVersion} / {managedVersion}.");
        Check(system.GetBiosInformation().Length > 0, "BIOS unavailable on fixture.");
        var membership = await new WindowsDomainClient().GetMembershipAsync();
        // sdk#744: the DNS and forest names come from the local membership, and only a domain member has them.
        Check(membership.State == DomainJoinState.Domain || (membership.DnsDomainName is null && membership.ForestName is null),
            $"A {membership.State} computer reported a DNS domain name: {membership}.");
        Check(membership.DnsDomainName is not null || membership.ForestName is null, "A forest name without a DNS domain name.");
        _ = await new WindowsNetworkClient().EnumerateAsync();
        var shares = new WindowsShareClient();
        _ = await shares.EnumerateAsync();
        Check(await shares.FindAsync("RaxMissing-" + Guid.NewGuid().ToString("N")) is null, "Missing share must return null.");
        Console.WriteLine("PASS Native OS/BIOS, domain membership, networks and SMB share inspection.");
    }
    [Test]
    public async Task CheckNativeWmiAsync()
    {
        await ComApartment.RunAsync(() =>
        {
            using var connection = new WmiConnection(".", @"root\cimv2", null, TimeSpan.FromSeconds(5));
            var rows = connection.Query("SELECT * FROM Win32_OperatingSystem", ["__PATH", "Caption", "Version"], default);
            Check(rows.Length == 1 && rows[0]["Caption"] is string && rows[0]["Version"] is string, "WMI OS inspection incomplete.");
            var path = (string)rows[0]["__PATH"]!;
            Check(connection.Read(path, ["Version"])["Version"] as string == rows[0]["Version"] as string, "WMI query/object read mismatch.");
            connection.Invoke($"Win32_Process.Handle=\"{Environment.ProcessId}\"", "GetOwner", new Dictionary<string, object>());
            return true;
        }, default);
        Check(!string.IsNullOrWhiteSpace(await new WindowsSystemInformationClient().GetOperatingSystemNameAsync()), "OS display name unavailable.");
        Check(DirectoryNames.EscapeFilterValue("a*(b)\\") == @"a\2A\28b\29\5C", "LDAP filter escaping mismatch.");
        Check(DirectoryNames.EscapeRdnValue(" x,y ") == @"\ x\,y\ ", "RDN escaping mismatch.");
        Console.WriteLine("PASS Native WMI local query/object read/read-only method and LDAP name escaping.");
    }
    [Test]
    public async Task CheckTaskDefinitionsAsync()
    {
        var client = new WindowsTaskSchedulerClient();
        ImmutableArray<TaskTrigger> triggers = [
            new TimeTaskTrigger { StartBoundary = new DateTime(2030, 1, 1, 12, 0, 0) },
            new DailyTaskTrigger { StartBoundary = new DateTime(2030, 1, 1, 12, 0, 0) },
            new WeeklyTaskTrigger([DayOfWeek.Monday]) { StartBoundary = new DateTime(2030, 1, 1, 12, 0, 0) },
            new MonthlyTaskTrigger([1, 6], [1, 15], true) { StartBoundary = new DateTime(2030, 1, 1, 12, 0, 0) },
            new BootTaskTrigger(), new LogonTaskTrigger(), new IdleTaskTrigger(), new RegistrationTaskTrigger(),
            new EventTaskTrigger("<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">*[System[(EventID=1)]]</Select></Query></QueryList>"),
            new SessionStateTaskTrigger(TaskSessionChange.SessionLock)
        ];
        var specification = new ScheduledTaskSpecification(new("SYSTEM", TaskLogonType.ServiceAccount, true),
            [new(@"C:\Windows\System32\cmd.exe", "/c exit 0")], triggers);
        await client.ValidateAsync(specification with { Triggers = [] });
        foreach (var trigger in triggers) { await client.ValidateAsync(specification with { Triggers = [trigger] }); }
        await client.ValidateAsync(specification);
        var xml = TaskXml.Create(specification);
        var patched = TaskXml.Update(xml, new() { Description = "Updated" });
        await client.ValidateXmlAsync(patched);
        var before = System.Xml.Linq.XDocument.Parse(xml);
        var after = System.Xml.Linq.XDocument.Parse(patched);
        Check(System.Xml.Linq.XNode.DeepEquals(before.Root!.Element(TaskXml.Namespace + "Triggers"), after.Root!.Element(TaskXml.Namespace + "Triggers")), "Task patch changed unrelated triggers.");
        Console.WriteLine("PASS Windows validates all typed task trigger definitions and selected-field updates without registration.");
    }

    [Test]
    public async Task CheckGpmcPrerequisiteAsync()
    {
        await ComApartment.RunAsync(() =>
        {
            try
            {
                using var gpm = ComObject.Create(new("f5694708-88fe-4b35-babf-e56162d5fbc8"), new("f5fae809-3bd6-4da9-a65e-17665b41d763"));
                using var criteria = Automation.GetObject(gpm, 12, "Create GPMC search criteria");
                Console.WriteLine("PASS GPMC activation and search criteria; domain operations still require a fixture.");
            }
            catch (WindowsAdministrationException error) when (error.NativeErrorCode == unchecked((int)0x80040154))
            {
                Check(error.Category == AdministrationErrorCategory.NotInstalled, "Missing GPMC was not classified as NotInstalled.");
                Console.WriteLine("PASS Missing GPMC is an identifiable NotInstalled prerequisite; domain operations not executed.");
            }
            return true;
        }, default);
    }


    [Test]
    public async Task CheckBackupEnumerationAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RaxBackupEnumeration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            try { await WindowsGroupPolicyClient.EnumerateBackupsAsync("relative"); throw new InvalidOperationException("Relative backup path accepted."); }
            catch (ArgumentException) { }
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            try { await WindowsGroupPolicyClient.EnumerateBackupsAsync(directory, cancellation.Token); throw new InvalidOperationException("Canceled enumeration succeeded."); }
            catch (OperationCanceledException) { }
            try
            {
                for (var i = 0; i < 3; i++)
                    Check((await WindowsGroupPolicyClient.EnumerateBackupsAsync(directory)).IsEmpty, "Empty backup directory returned data.");
                Console.WriteLine("PASS GPMC empty backup enumeration without domain connection.");
            }
            catch (WindowsAdministrationException error) when (error.NativeErrorCode == unchecked((int)0x80040154))
            {
                Check(error.Category == AdministrationErrorCategory.NotInstalled, "Missing GPMC must be NotInstalled.");
                Console.WriteLine("PASS Backup enumeration prerequisite and cancellation; native backup fixture unavailable.");
            }
        }
        finally { Directory.Delete(directory); }
    }

    [Test]
    public void CheckLinkOrder()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid();
        var low = $"[LDAP://CN={first:B},CN=Policies,CN=System,DC=example,DC=test;2]";
        var high = $"[LDAP://CN={second:B},CN=Policies,CN=System,DC=example,DC=test;1]";
        Check(WindowsGroupPolicyClient.ReorderLinks(low + high, [second, first], [first, second]) == high + low, "GPO reordering lost direction or flags.");
        try { _ = WindowsGroupPolicyClient.ReorderLinks(low + high, [second, first], [first]); throw new InvalidOperationException("Incomplete order accepted."); }
        catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.Conflict, "Expected link-order conflict."); }
        Check(WindowsGroupPolicyClient.ReorderLinks(" ", [], []) == " ", "Whitespace-only gPLink must be an empty link list.");
        Console.WriteLine("PASS GPO link ordering preserves raw flags and rejects incomplete replacements; no directory write performed.");
    }
    [Test]
    public void CheckProcesses()
    {
        var client = new WindowsProcessClient();
        var snapshot = client.Enumerate();
        Check(snapshot.Any(row => row.ProcessId == Environment.ProcessId), "Current process missing from snapshot.");
        Check(client.Find(int.MaxValue) is null, "Missing process must return null.");
        Check(client.GetChildren(Environment.ProcessId).All(row => row.ParentProcessId == Environment.ProcessId), "Child filter mismatch.");
        try { _ = client.Find(-1); throw new InvalidOperationException("Negative process ID accepted."); }
        catch (ArgumentOutOfRangeException) { }
    }

    // sdk#729: image paths, close-or-kill, terminate and start-and-wait.
    [Test]
    public async Task CheckProcessControlAsync()
    {
        var client = new WindowsProcessClient();
        var self = Environment.ProcessPath ?? throw new InvalidOperationException("No process path.");
        Check(string.Equals(client.Find(Environment.ProcessId)?.ImagePath, self, StringComparison.OrdinalIgnoreCase), "The current process image path is wrong.");
        Check(client.FindByImagePath(self).Any(row => row.ProcessId == Environment.ProcessId), "FindByImagePath missed the current process.");
        Check(client.Enumerate().Any(row => row.ImagePath is null), "Protected processes (System, Idle) must have no image path.");
        try { _ = client.FindByImagePath("relative.exe"); throw new InvalidOperationException("A relative image path was accepted."); }
        catch (ArgumentException) { }

        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Check(await client.StartAndWaitAsync(new(cmd) { Arguments = "/c exit 7" }) == 7, "The exit code was not returned.");
        try { _ = await client.StartAndWaitAsync(new(Path.Combine(Path.GetTempPath(), "RaxMissing-" + Guid.NewGuid().ToString("N") + ".exe"))); throw new InvalidOperationException("A missing program started."); }
        catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.NotFound && error.NativeErrorCode == 2, $"A missing program must be NotFound, not {error.Category} ({error.NativeErrorCode})."); }

        // A program without windows cannot be asked to close and is terminated at once.
        using (var windowless = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 120 127.0.0.1")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            Check(client.FindByImagePath(Path.Combine(Environment.SystemDirectory, "PING.EXE")).Any(row => row.ProcessId == windowless.Id), "FindByImagePath missed the child.");
            Check(await client.CloseOrKillAsync(windowless.Id, TimeSpan.FromSeconds(30)) == ProcessCloseOutcome.Killed, "A windowless process was not killed.");
            Check(windowless.HasExited && windowless.ExitCode == 1, "The killed process did not exit with 1.");
            Check(await client.CloseOrKillAsync(windowless.Id, TimeSpan.FromSeconds(1)) == ProcessCloseOutcome.NotRunning, "An exited process was running.");
            Check(!await client.TerminateAsync(windowless.Id), "An exited process was terminated.");
        }
        using (var sleeper = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 120 127.0.0.1")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            Check(await client.TerminateAsync(sleeper.Id, 42), "A running process was not terminated.");
            Check(sleeper.HasExited && sleeper.ExitCode == 42, "The terminated process did not exit with 42.");
        }

        // A window that handles WM_CLOSE closes politely.
        var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        using var windowed = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(powershell,
            "-NoProfile -NonInteractive -Command \"Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.Application]::Run((New-Object System.Windows.Forms.Form -Property @{ Text = 'Runic close test' }))\"")
        { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (windowed.MainWindowHandle == 0 && !windowed.HasExited && clock.Elapsed < TimeSpan.FromSeconds(60)) { await Task.Delay(200); windowed.Refresh(); }
            if (windowed.MainWindowHandle == 0) { Console.WriteLine("SKIP The windowed process showed no window; polite close not checked."); return; }
            Check(await client.CloseOrKillAsync(windowed.Id, TimeSpan.FromSeconds(30)) == ProcessCloseOutcome.Closed, "A window that handles WM_CLOSE was killed.");
            Check(windowed.HasExited && windowed.ExitCode == 0, "The closed process did not exit normally.");
        }
        finally { if (!windowed.HasExited) windowed.Kill(); }
        Console.WriteLine("PASS Process image paths, start-and-wait, close, kill and terminate.");
    }

    // sdk#739: the console session's user, read without changing anything.
    [Test]
    public void CheckConsoleUser()
    {
        var user = new WindowsSystemInformationClient().GetActiveConsoleUser();
        Check(user is null || (user.UserName.Length > 0 && user.SessionId >= 0), "Unexpected console user: " + user);
        Console.WriteLine("PASS Console user: " + (user?.ToString() ?? "none"));
    }

    [Test]
    public async Task CheckServicesAsync()
    {
        var client = new WindowsServiceClient();
        var missing = "RaxMissing-" + Guid.NewGuid().ToString("N");
        Check(await client.FindAsync(missing) is null && await client.FindStatusAsync(missing) is null, "Missing service must return null.");
        // A missing service is NotFound, distinct from an unavailable SCM or machine.
        try { await client.StartAsync(missing); throw new InvalidOperationException("A missing service started."); }
        catch (WindowsAdministrationException error)
        {
            Check(error.Category == AdministrationErrorCategory.NotFound && error.NativeErrorCode == 1060,
                $"A missing service must be NotFound, not {error.Category} ({error.NativeErrorCode}).");
        }
        foreach (var command in new[] { @"C:\Program Files\Runic\service.exe", @"C:\Runic\service.exe --name x", "\"C:\\Runic\\service.exe\"--name" })
        {
            try { await client.CreateAsync(new(missing, command, @"NT AUTHORITY\LocalService")); throw new InvalidOperationException("Unquoted service path accepted: " + command); }
            catch (ArgumentException) { }
        }
        var rows = await client.EnumerateAsync();
        Check(rows.Length > 0, "No services returned.");
        // EventLog is queried only; this test never changes a service or machine configuration.
        var service = await client.FindAsync("EventLog") ?? throw new InvalidOperationException("EventLog unavailable on fixture.");
        Check(service.BinaryCommandLine.Length > 0 && service.AccountName.Length > 0, "Service configuration incomplete.");
        Check(service.ExecutablePath.EndsWith("svchost.exe", StringComparison.OrdinalIgnoreCase) && !service.ExecutablePath.Contains(' ', StringComparison.Ordinal),
            "EventLog executable path: " + service.ExecutablePath);
        // sdk#739: a missing service fails before anything is stopped.
        try { _ = await client.StopWithDependentsAsync(missing, TimeSpan.FromSeconds(1)); throw new InvalidOperationException("A missing service was stopped."); }
        catch (WindowsAdministrationException error) { Check(error.Category == AdministrationErrorCategory.NotFound, "A missing service must be NotFound."); }
        try { _ = client.StopWithDependentsAsync("EventLog", TimeSpan.Zero); throw new InvalidOperationException("A zero timeout was accepted."); }
        catch (ArgumentOutOfRangeException) { }
        Check(service.Status.State == ServiceState.Running, "EventLog is not running on fixture.");
        Check(new WindowsProcessClient().Find(service.Status.ProcessId) is not null, "Service process ID is not observable.");
        var result = await client.WaitForStateAsync("EventLog", ServiceState.Running, TimeSpan.FromSeconds(1));
        Check(result.State == ServiceState.Running, "Wait failed for already-reached state.");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        try { await client.WaitForStateAsync("EventLog", ServiceState.Stopped, TimeSpan.FromSeconds(1), cancellation.Token); throw new InvalidOperationException("Cancelled wait accepted."); }
        catch (OperationCanceledException) { }
    }

    [Test]
    public async Task CheckCanceledNativeCallsDoNotStartAsync()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var missing = "RaxMissing-" + Guid.NewGuid().ToString("N");
        var services = new WindowsServiceClient();
        var shares = new WindowsShareClient();
        var domain = new WindowsDomainClient();
        Func<Task>[] calls =
        [
            () => services.EnumerateAsync(cancellation.Token),
            () => services.StartAsync(missing, cancellation.Token),
            () => services.DeleteAsync(missing, cancellation.Token),
            () => services.StopWithDependentsAsync(missing, TimeSpan.FromSeconds(1), cancellation.Token),
            () => new WindowsProcessClient().CloseOrKillAsync(Environment.ProcessId, TimeSpan.Zero, cancellation.Token),
            () => new WindowsProcessClient().TerminateAsync(Environment.ProcessId, 1, cancellation.Token),
            () => new WindowsProcessClient().StartAndWaitAsync(new("cmd.exe"), cancellation.Token),
            () => shares.EnumerateAsync(cancellation.Token),
            () => shares.DeleteAsync(missing, cancellation.Token),
            () => domain.GetMembershipAsync(cancellation.Token),
            () => domain.DiscoverControllerAsync(cancellationToken: cancellation.Token),
            () => domain.DiscoverControllerAsync(null, false, true, DomainControllerNameFormat.Flat, cancellation.Token),
        ];
        try { _ = domain.DiscoverControllerAsync(null, false, true, (DomainControllerNameFormat)2); throw new InvalidOperationException("An undefined name format was accepted."); }
        catch (ArgumentOutOfRangeException) { }
        foreach (var call in calls)
        {
            try { await call(); throw new InvalidOperationException("A canceled native call ran."); }
            catch (OperationCanceledException) { }
        }
    }

    // A self-relative descriptor with no owner, group or ACLs: revision 1, control SE_SELF_RELATIVE.
    private static readonly byte[] EmptyDescriptor = [1, 0, 0, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    // System.Security.AccessControl supports only Windows.
    [Test]
    public void SecurityDescriptorsCompareByBinaryForm()
    {
        var left = WindowsSecurityDescriptor.FromBinaryForm(EmptyDescriptor);
        var right = WindowsSecurityDescriptor.From(new System.Security.AccessControl.RawSecurityDescriptor(EmptyDescriptor, 0));
        Check(left == right && left.Equals((object)right) && left.GetHashCode() == right.GetHashCode(), "Equal binary forms must compare equal.");
        Check(new ShareUpdate { SecurityDescriptor = left } == new ShareUpdate { SecurityDescriptor = right }, "Records must compare descriptors by value.");
        Check(left.BinaryForm.AsSpan().SequenceEqual(EmptyDescriptor), "The binary form must be kept as supplied.");
        var raw = left.ToRawSecurityDescriptor();
        Check(!ReferenceEquals(raw, left.ToRawSecurityDescriptor()), "Each call must return a new RawSecurityDescriptor.");
        raw.SetFlags(System.Security.AccessControl.ControlFlags.DiscretionaryAclPresent);
        Check(left == right, "Changing a returned RawSecurityDescriptor must not change the descriptor.");
        Check(left != WindowsSecurityDescriptor.From(raw), "A changed descriptor must compare unequal.");
        foreach (var invalid in new[] { Array.Empty<byte>(), new byte[] { 1, 0, 0, 0x80 }, EmptyDescriptor[..19] })
        {
            try { _ = WindowsSecurityDescriptor.FromBinaryForm(invalid); throw new InvalidOperationException("An invalid descriptor was accepted."); }
            catch (ArgumentException) { }
        }
    }

    // SDDL conversion uses the Windows security APIs.
    [Test]
    public void SecurityDescriptorSddlRoundTrips()
    {
        const string sddl = "O:BAG:BAD:(A;;FA;;;BA)(A;;FR;;;BU)(D;;FW;;;WD)";
        var descriptor = WindowsSecurityDescriptor.FromSddl(sddl);
        Check(descriptor.Sddl == sddl && descriptor.ToString() == sddl, "SDDL did not round-trip: " + descriptor.Sddl);
        Check(WindowsSecurityDescriptor.FromBinaryForm(descriptor.BinaryForm.AsSpan()) == descriptor, "The binary form did not round-trip.");
        Check(WindowsSecurityDescriptor.FromSddl("O:BAG:BAD:(A;;FR;;;BU)(A;;FA;;;BA)") != WindowsSecurityDescriptor.FromSddl("O:BAG:BAD:(A;;FA;;;BA)(A;;FR;;;BU)"),
            "ACE order must be part of the value.");
        try { _ = WindowsSecurityDescriptor.FromSddl("not sddl"); throw new InvalidOperationException("Invalid SDDL accepted."); }
        catch (ArgumentException) { }
    }
}
