using System.Runtime.InteropServices;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;

// W315-002 and W315-003 on the macOS runner: the application's menus join the standard ones in NSApp.mainMenu, items
// follow their command's availability when AppKit validates them, choosing one or pressing its key equivalent runs the
// command of the key window (or the application's), and the standard Edit, File and application shortcuts stay theirs.
internal static partial class MacOsMenuSmoke
{
    internal static readonly IReadOnlyList<DesktopMenu> Bar =
    [
        new("Settings", [new DesktopMenuItem("Settings…", "app.settings") { Shortcut = DesktopShortcut.Parse("Primary+,") }])
        {
            Role = DesktopMenuRole.Application,
        },
        new("Fichier", [new DesktopMenuItem("Enregistrer", "file.save") { Shortcut = DesktopShortcut.Parse("Primary+S") }])
        {
            Role = DesktopMenuRole.File,
        },
        new("Tools",
        [
            new DesktopMenuItem("Run", "tools.run") { Shortcut = DesktopShortcut.Parse("Primary+Shift+R") },
            new DesktopMenuSeparator(),
            new DesktopMenuItem("Copy Special", "tools.copy") { Shortcut = DesktopShortcut.Parse("Primary+C") },
            new DesktopMenu("More", [new DesktopMenuItem("Nothing", "tools.nothing")]),
            // Declared state: disabled although the target runs tools.run, checked, and a disabled submenu.
            new DesktopMenuItem("Locked", "tools.run") { IsEnabled = false },
            new DesktopMenuItem("Word Wrap", "tools.run") { IsChecked = true },
            new DesktopMenuItem("Ruler", "tools.run") { IsChecked = false },
            new DesktopMenu("Disabled More", [new DesktopMenuItem("Inside", "tools.run")]) { IsEnabled = false },
            // A radio group whose items pass their zoom level to one command; AppKit shows the check mark.
            new DesktopMenuItem("Small", "tools.zoom") { RadioGroup = "zoom", IsChecked = false, CommandParameter = "0.8" },
            new DesktopMenuItem("Large", "tools.zoom") { RadioGroup = "zoom", IsChecked = true, CommandParameter = "1.5" },
        ]),
        new("Archive", [new DesktopMenuItem("Restore", "tools.run")]) { IsEnabled = false },
        new("Help", [new DesktopMenuItem("Runic Help", "help.show")]) { Role = DesktopMenuRole.Help },
    ];

    internal sealed class Target : IDesktopMenuCommandTarget
    {
        private readonly HashSet<string> _handled;
        internal Target(params string[] handled) => _handled = [.. handled];
        internal bool Enabled { get; set; } = true;
        internal System.Collections.Concurrent.ConcurrentQueue<string> Executed { get; } = new();
        internal System.Collections.Concurrent.ConcurrentQueue<string?> Parameters { get; } = new();
        public bool CanExecute(DesktopMenuItem item) => Enabled && _handled.Contains(item.CommandId);
        // B3: check marks by "id" or "id:parameter"; the declaration otherwise.
        internal System.Collections.Concurrent.ConcurrentDictionary<string, bool> Checked { get; } = new(StringComparer.Ordinal);
        public bool? IsChecked(DesktopMenuItem item) =>
            Checked.TryGetValue(item.CommandParameter is { } parameter ? item.CommandId + ":" + parameter : item.CommandId, out var value) ? value : item.IsChecked;
        public void Execute(DesktopMenuItem item)
        {
            Parameters.Enqueue(item.CommandParameter);
            Executed.Enqueue(item.CommandId);
        }
    }

    internal static async Task ExerciseAsync(DesktopHost host, DesktopWindow window)
    {
        var windowTarget = new Target("file.save", "tools.run", "tools.copy", "tools.zoom");
        var applicationTarget = new Target("app.settings", "help.show", "tools.run");
        host.MenuCommands = applicationTarget;
        window.MenuCommands = windowTarget;
        host.SetMenuBar(Bar);
        await window.FocusAsync();
        await Task.Delay(500);
        string? failure = null;
        await window.InvokeNativeAsync(handle =>
        {
            var pool = Send(Send(Class("NSAutoreleasePool"), Sel("alloc")), Sel("init"));
            try { failure = Check(handle, windowTarget, applicationTarget); }
            catch (Exception error) { failure = error.ToString(); }
            finally { Send(pool, Sel("drain")); }
        });
        if (failure is not null) throw new InvalidOperationException("Menu bar: " + failure);
        // The command runs after AppKit returns; the target only records it.
        Console.WriteLine("PASS menu bar: declared menus beside the standard ones, availability, declared disabled, checked and radio state, parameters, actions and key equivalents.");
        if (window.MenuBarPlacement != DesktopMenuBarPlacement.Global)
            throw new InvalidOperationException($"Menu bar: the placement is {window.MenuBarPlacement}, not Global.");
        windowTarget.Parameters.Clear();
        if (!await window.TryExecuteMenuItemAsync(new DesktopMenuItem("Large", "tools.zoom") { CommandParameter = "1.5" })
            || !windowTarget.Parameters.TryDequeue(out var parameter) || parameter != "1.5")
            throw new InvalidOperationException("Menu bar: TryExecuteMenuItemAsync did not run the window's command with its parameter.");
        windowTarget.Executed.Clear();
        await ExerciseContextMenuAsync(window);
        Console.WriteLine("PASS context menu: chosen item returned, dismissed by a later menu, closed by cancellation, in AppKit's tracking run loop mode.");
        host.MenuCommands = null;
        window.MenuCommands = null;
        host.SetMenuBar([]);
    }

    private static string? Check(nint window, Target windowTarget, Target applicationTarget)
    {
        var application = Send(Class("NSApplication"), Sel("sharedApplication"));
        var mainMenu = Send(application, Sel("mainMenu"));
        Console.WriteLine("MENU " + Describe(mainMenu, 0));
        var titles = Items(mainMenu).Select(item => Text(Send(item, Sel("title")))).ToArray();
        string[] expectedOrder = ["Fichier", "Edit", "View", "Tools", "Archive", "Window", "Help"];
        if (!titles.Skip(1).SequenceEqual(expectedOrder))
            return $"the menus are [{string.Join(", ", titles)}], not the application menu then [{string.Join(", ", expectedOrder)}]";

        var applicationMenu = Submenu(mainMenu, 0);
        var settings = Find(applicationMenu, "Settings…") ?? 0;
        if (settings == 0 || Text(Send(settings, Sel("keyEquivalent"))) != "," || (ulong)Send(settings, Sel("keyEquivalentModifierMask")) != Command)
            return "the application menu has no Settings… ⌘, item";
        var file = Submenu(mainMenu, 1);
        var close = Find(file, "Close") ?? 0;
        if (Find(file, "Enregistrer") is not { } save || Text(Send(save, Sel("keyEquivalent"))) != "s" || close == 0 || Text(Send(close, Sel("keyEquivalent"))) != "w")
            return "the File menu lacks Enregistrer ⌘S or the standard Close ⌘W";
        var edit = Submenu(mainMenu, 2);
        if (Find(edit, "Copy") is not { } copy || Text(Send(copy, Sel("keyEquivalent"))) != "c")
            return "the Edit menu lost Copy ⌘C";
        var tools = Submenu(mainMenu, 4);
        if (Find(tools, "Copy Special") is not { } special || Text(Send(special, Sel("keyEquivalent"))) != "")
            return "the declared ⌘C item took the Edit menu's shortcut";
        var run = Find(tools, "Run") ?? 0;
        if (Text(Send(run, Sel("keyEquivalent"))) != "r" || (ulong)Send(run, Sel("keyEquivalentModifierMask")) != (Command | Shift))
            return "Run has no ⇧⌘R key equivalent";
        if (Find(Submenu(tools, 3), "Nothing") is not { } nothing)
            return "the Tools submenu is missing";

        // AppKit validates the declared items through their target before showing them.
        Send(tools, Sel("update"));
        Send(Submenu(tools, 3), Sel("update"));
        if (Bool(run, Sel("isEnabled")) == 0 || Bool(nothing, Sel("isEnabled")) != 0)
            return "Run is not enabled, or the unhandled Nothing is";
        windowTarget.Enabled = false;
        Send(tools, Sel("update"));
        // The application's target also runs tools.run.
        if (Bool(run, Sel("isEnabled")) == 0) return "Run did not fall back to the application's command";
        applicationTarget.Enabled = false;
        Send(tools, Sel("update"));
        if (Bool(run, Sel("isEnabled")) != 0) return "Run stayed enabled while no target could run it";
        windowTarget.Enabled = true;
        applicationTarget.Enabled = true;
        Send(tools, Sel("update"));

        // IsEnabled = false and IsChecked are shown as declared (NSControlStateValueOn is 1).
        if (Find(tools, "Locked") is not { } locked || Bool(locked, Sel("isEnabled")) != 0)
            return "the declared-disabled Locked item is enabled while its command can run";
        if (Find(tools, "Word Wrap") is not { } wrap || Send(wrap, Sel("state")) != 1 || Bool(wrap, Sel("isEnabled")) == 0)
            return "Word Wrap is not an enabled checked item";
        if (Find(tools, "Ruler") is not { } ruler || Send(ruler, Sel("state")) != 0 || Send(run, Sel("state")) != 0)
            return "Ruler or Run shows a check mark";
        if (Find(tools, "Disabled More") is not { } disabledMore || Bool(disabledMore, Sel("isEnabled")) != 0)
            return "the disabled submenu Disabled More is enabled";
        var disabledMenu = Send(disabledMore, Sel("submenu"));
        Send(disabledMenu, Sel("update"));
        if (Find(disabledMenu, "Inside") is not { } inside || Bool(inside, Sel("isEnabled")) != 0)
            return "an item of the disabled submenu is enabled";
        Send(mainMenu, Sel("update"));
        if (Find(mainMenu, "Archive") is not { } archive || Bool(archive, Sel("isEnabled")) != 0)
            return "the disabled Archive menu is enabled in the menu bar";
        if (Find(mainMenu, "Tools") is not { } toolsItem || Bool(toolsItem, Sel("isEnabled")) == 0)
            return "the Tools menu is not enabled in the menu bar";
        Arg(tools, Sel("performActionForItemAtIndex:"), (nint)4);
        if (!windowTarget.Executed.IsEmpty || !applicationTarget.Executed.IsEmpty)
            return "choosing the disabled Locked item ran its command";

        // Radio items show AppKit's check mark as declared; choosing one passes its parameter.
        if (Find(tools, "Small") is not { } small || Send(small, Sel("state")) != 0 || Find(tools, "Large") is not { } large || Send(large, Sel("state")) != 1)
            return "the radio group does not show Large checked and Small unchecked";
        // B3: validation takes the check marks from the key window's target, or the application's without one.
        foreach (var target in new[] { windowTarget, applicationTarget })
        {
            target.Checked["tools.run"] = false;
            target.Checked["tools.zoom:0.8"] = true;
            target.Checked["tools.zoom:1.5"] = false;
        }
        Send(tools, Sel("update"));
        if (Send(wrap, Sel("state")) != 0 || Send(small, Sel("state")) != 1 || Send(large, Sel("state")) != 0)
            return "the check marks did not follow the target's IsChecked when AppKit validated the menu";
        windowTarget.Checked.Clear();
        applicationTarget.Checked.Clear();
        Send(tools, Sel("update"));
        if (Send(wrap, Sel("state")) != 1 || Send(small, Sel("state")) != 0 || Send(large, Sel("state")) != 1)
            return "the check marks did not return to the declaration";
        var key = Bool(window, Sel("isKeyWindow")) != 0;
        var zoomTarget = key ? windowTarget : null;
        Arg(tools, Sel("performActionForItemAtIndex:"), (nint)8);
        if (zoomTarget is not null && (!zoomTarget.Executed.TryDequeue(out var zoom) || zoom != "tools.zoom"
            || !zoomTarget.Parameters.TryDequeue(out var level) || level != "0.8"))
            return "choosing Small did not run tools.zoom with 0.8";
        windowTarget.Parameters.Clear();
        applicationTarget.Parameters.Clear();
        Arg(tools, Sel("performActionForItemAtIndex:"), (nint)0);
        var ran = key ? windowTarget.Executed : applicationTarget.Executed;
        if (!ran.TryDequeue(out var executed) || executed != "tools.run")
            return $"choosing Run did not run the {(key ? "key window's" : "application's")} command";
        if (!key) Console.WriteLine("MENU the window is not key on this runner: the application's target ran the command.");

        // A real ⇧⌘R key event through the menu's key equivalent matching.
        var keyEvent = CreateKeyboardEvent(0, 0x0f, true); // kVK_ANSI_R
        SetFlags(keyEvent, Command | Shift);
        var nsEvent = Arg(Class("NSEvent"), Sel("eventWithCGEvent:"), keyEvent);
        var handled = Arg(mainMenu, Sel("performKeyEquivalent:"), nsEvent) != 0;
        CFRelease(keyEvent);
        if (!handled || !ran.TryDequeue(out executed) || executed != "tools.run")
            return "⇧⌘R did not run Run";
        // ⌘, runs the application's Settings… even with a window open: the window does not handle it.
        var comma = CreateKeyboardEvent(0, 0x2b, true); // kVK_ANSI_Comma
        SetFlags(comma, Command);
        handled = Arg(mainMenu, Sel("performKeyEquivalent:"), Arg(Class("NSEvent"), Sel("eventWithCGEvent:"), comma)) != 0;
        CFRelease(comma);
        if (!handled || !applicationTarget.Executed.TryDequeue(out executed) || executed != "app.settings")
            return "⌘, did not run the application's Settings…";
        return null;
    }

    // The context menu tracks modally on the main thread; these requests reach it through the tracking run loop mode,
    // as a user's click would.
    private static async Task ExerciseContextMenuAsync(DesktopWindow window)
    {
        try { await ExerciseContextMenuCoreAsync(window); }
        catch
        {
            // The steps of the context menus, to tell which menu tracked, was dismissed or never started.
            Console.WriteLine("Context menu trace: " + string.Join("; ", RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.ContextMenuTrace));
            throw;
        }
        Console.WriteLine("Context menu trace: " + string.Join("; ", RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.ContextMenuTrace));
    }

    private static async Task ExerciseContextMenuCoreAsync(DesktopWindow window)
    {
        if (!window.Capabilities.HasFlag(DesktopWindowCapabilities.ContextMenu))
            throw new InvalidOperationException("Context menu: the window does not report the capability.");
        System.Collections.Immutable.ImmutableArray<DesktopMenuEntry> items =
        [
            new DesktopMenuItem("Rename", "row.rename") { CommandParameter = "row-7", Shortcut = DesktopShortcut.Parse("Primary+R") },
            new DesktopMenuSeparator(),
            new DesktopMenu("More", [new DesktopMenuItem("Delete", "row.delete") { IsEnabled = false }]),
        ];
        // Chosen: the first item's action, sent while the menu tracks, then the menu closes.
        var chosen = window.ShowContextMenuAsync(items, new DesktopContextMenuOptions { X = 40, Y = 30 }).AsTask();
        var menu = await TrackingAsync(0);
        // Main-thread work queued while the menu tracks runs in the tracking run loop mode, not after the menu closes.
        string? mode = null;
        await window.InvokeNativeAsync(_ => mode = CurrentRunLoopMode()).AsTask().WaitScaledAsync(TimeSpan.FromSeconds(5));
        if (mode is null or "kCFRunLoopDefaultMode" || RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.TrackingContextMenu != menu)
            throw new InvalidOperationException($"Context menu: work queued while the menu tracks ran in mode {mode ?? "(none)"}, not during tracking.");
        Console.WriteLine($"PASS Main-thread work runs while a context menu tracks ({mode}).");
        PerformInTrackingMode(menu, "performActionForItemAtIndex:", 0);
        PerformInTrackingMode(menu, "cancelTracking", 0);
        var result = await chosen.WaitScaledAsync(TimeSpan.FromSeconds(10));
        if (!ReferenceEquals(result, items[0])) throw new InvalidOperationException($"Context menu: returned {result?.Title ?? "null"}, not Rename.");
        // The chosen item's action completes the request while the menu still tracks; it closes right after.
        await NotTrackingAsync();

        // Dismissed: a later menu of the window closes the open one, which returns null; cancellation closes the later one.
        var first = window.ShowContextMenuAsync(items).AsTask();
        var firstMenu = await TrackingAsync(0);
        using var cancel = new CancellationTokenSource();
        var second = window.ShowContextMenuAsync(items, cancellationToken: cancel.Token).AsTask();
        if (await first.WaitScaledAsync(TimeSpan.FromSeconds(10)) is not null)
            throw new InvalidOperationException("Context menu: a menu replaced by a later one did not return null.");
        await TrackingAsync(firstMenu);
        cancel.Cancel();
        try
        {
            await second.WaitScaledAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Context menu: a cancelled menu did not throw OperationCanceledException.");
        }
        catch (OperationCanceledException) { }
        if (RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.TrackingContextMenu != 0)
            throw new InvalidOperationException("Context menu: a menu still tracks after the last one closed.");
    }

    private static async Task NotTrackingAsync()
    {
        for (var waited = 0; RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.TrackingContextMenu != 0; waited += 20)
        {
            if (waited > 10_000) throw new InvalidOperationException("Context menu: the chosen menu still tracks after 10 seconds.");
            await Task.Delay(20);
        }
    }

    // Waits until a context menu other than the given one tracks.
    private static async Task<nint> TrackingAsync(nint previous)
    {
        for (var waited = 0; waited < 10_000; waited += 20)
        {
            var menu = RunicArtifex.Desktop.Internal.MacOsWkWebViewHost.TrackingContextMenu;
            if (menu != 0 && menu != previous)
            {
                // Let the menu start tracking before it is driven.
                await Task.Delay(300);
                return menu;
            }
            await Task.Delay(20);
        }
        throw new InvalidOperationException("Context menu: no menu tracked within 10 seconds.");
    }

    // performSelectorOnMainThread:withObject:waitUntilDone:modes: with the common modes, which include the event
    // tracking mode; the argument travels in the object register.
    private static void PerformInTrackingMode(nint target, string selector, nint argument)
    {
        var mode = Arg(Class("NSString"), Sel("stringWithUTF8String:"), Utf8("kCFRunLoopCommonModes"));
        var modes = Arg(Class("NSArray"), Sel("arrayWithObject:"), mode);
        PerformOnMain(target, Sel("performSelectorOnMainThread:withObject:waitUntilDone:modes:"), Sel(selector), argument, 0, modes);
    }

    private static nint Utf8(string text) => Marshal.StringToCoTaskMemUTF8(text);

    // The mode the main run loop runs in now. Main thread.
    private static string? CurrentRunLoopMode()
    {
        var mode = CopyCurrentMode(GetCurrentRunLoop());
        if (mode == 0) return null;
        try { return Text(mode); }
        finally { CFRelease(mode); }
    }

    private static IEnumerable<nint> Items(nint menu)
    {
        for (long index = 0, count = Send(menu, Sel("numberOfItems")); index < count; index++)
            yield return Arg(menu, Sel("itemAtIndex:"), (nint)index);
    }

    private static nint Submenu(nint menu, int index) => Send(Arg(menu, Sel("itemAtIndex:"), index), Sel("submenu"));

    private static nint? Find(nint menu, string title) =>
        menu == 0 ? null : Items(menu).Where(item => Text(Send(item, Sel("title"))) == title).Select(static item => (nint?)item).FirstOrDefault();

    private static string Describe(nint menu, int depth) => menu == 0 ? "(none)" : string.Join("; ", Items(menu).Select(item =>
    {
        var submenu = Send(item, Sel("submenu"));
        return $"'{Text(Send(item, Sel("title")))}' key='{Text(Send(item, Sel("keyEquivalent")))}'" +
            (submenu != 0 && depth < 1 ? " [" + Describe(submenu, depth + 1) + "]" : "");
    }));

    private static string Text(nint value) => value == 0 ? "" : Marshal.PtrToStringUTF8(Send(value, Sel("UTF8String"))) ?? "";

    private const ulong Command = 0x100000, Shift = 0x20000;
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [LibraryImport(ObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Class(string name);
    [LibraryImport(ObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Sel(string name);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Arg(nint target, nint selector, nint value);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte Bool(nint target, nint selector);
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial void PerformOnMain(nint target, nint selector, nint action, nint argument, byte wait, nint modes);
    [LibraryImport(CoreGraphics, EntryPoint = "CGEventCreateKeyboardEvent")] private static partial nint CreateKeyboardEvent(nint source, ushort key, [MarshalAs(UnmanagedType.U1)] bool down);
    [LibraryImport(CoreGraphics, EntryPoint = "CGEventSetFlags")] private static partial void SetFlags(nint keyEvent, ulong flags);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", EntryPoint = "CFRelease")] private static partial void CFRelease(nint value);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", EntryPoint = "CFRunLoopGetCurrent")] private static partial nint GetCurrentRunLoop();
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", EntryPoint = "CFRunLoopCopyCurrentMode")] private static partial nint CopyCurrentMode(nint runLoop);
}
