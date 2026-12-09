using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using RunicArtifex.Platform.Linux.DBus;
using RunicArtifex.Platform.Runtime;
using TUnit.Core;

namespace RunicArtifex.Platform.Linux.Tests;

// Each native case was a separate run of the former executable (--native, --portal-cancel, --directory-native,
// --directory-loop-stopped): it creates its own GTK owner thread and clipboard, then exports the GTK3 portal parent
// before the mode's own checks. The modes close the window or stop the loop, so they cannot share one owner; run
// one native category per process, as CI does.
internal sealed class ClipboardTests
{
    // The owner can disappear after IsAvailable succeeds but before the queued
    // callback is admitted. These checks require no GTK initialization.
    [Test]
    public async Task OwnerDispatchRacesAsync()
    {
        foreach (Exception failure in new Exception[] { new OwnerClosedException(), new ObjectDisposedException("presentation") })
        {
            await using var raced = LinuxPlatformProvider.CreateTextClipboard(new DisappearingOwner(failure));
            Check(await raced.ReadTextAsync(30) is PlatformResult<string?>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed }, "read owner dispatch race " + failure.GetType().Name);
            Check(await raced.WriteTextAsync("unwritten") is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed }, "write owner dispatch race " + failure.GetType().Name);
        }
        await using (var broken = LinuxPlatformProvider.CreateTextClipboard(new DisappearingOwner(new InvalidOperationException("dispatcher defect"))))
        {
            try { await broken.ReadTextAsync(30); throw new InvalidOperationException("Unexpected dispatcher failure was swallowed."); }
            catch (InvalidOperationException error) when (error.Message == "dispatcher defect") { }
        }
        Console.WriteLine("PASS Linux clipboard owner dispatch races.");
    }

    // lin-04 (W319-003 D34): inside Flatpak or Snap the GTK-native dialogs report unavailable, as every other
    // RunicArtifex.Platform service reports an environment it cannot serve, instead of throwing at creation.
    [Test]
    public async Task SandboxedGtkDialogsReportUnavailableAsync()
    {
        string? previous = Environment.GetEnvironmentVariable("SNAP");
        Environment.SetEnvironmentVariable("SNAP", "/snap/rax-test/1");
        try
        {
            var dialogs = LinuxPlatformProvider.CreateGtkNativeFileDialogs(new DisappearingOwner(new InvalidOperationException("no dispatch expected")));
            Check(await dialogs.OpenFileAsync(new()) is PickerResult<IReadFileLease>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable }, "open");
            Check(await dialogs.SaveFileAsync(new("a.txt")) is PickerResult<ISaveFileLease>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable }, "save");
            Check(await dialogs.OpenDirectoryAsync(new()) is PickerResult<IDirectoryLease>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable }, "directory");
        }
        finally { Environment.SetEnvironmentVariable("SNAP", previous); }
    }

    [Test, Explicit, Category("Native")]
    public async Task NativeClipboardAsync()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        await using var owner = new GtkOwner();
        await using var clipboard = LinuxPlatformProvider.CreateTextClipboard(owner);
        await ExportPortalParentAsync(owner);
        await owner.InvokeAsync(_ => Native.Clear(Native.Clipboard(Native.Atom("CLIPBOARD", 0))));
        Check(await clipboard.ReadTextAsync(30) is PlatformResult<string?>.Success { Value: null }, "no text");
        Check(await clipboard.WriteTextAsync("") is PlatformResult<PlatformUnit>.Success, "empty write");
        Check(await clipboard.ReadTextAsync(0) is PlatformResult<string?>.Success { Value: "" }, "empty distinct from absent");
        const string sample = "Runic Ω 文本";
        Check(await clipboard.WriteTextAsync(sample) is PlatformResult<PlatformUnit>.Success, "write");
        Check(await clipboard.ReadTextAsync(sample.Length) is PlatformResult<string?>.Success { Value: sample }, "read");
        var bounded = await clipboard.ReadTextAsync(2);
        Check(bounded is PlatformResult<string?>.Failed { Code: PlatformFailureCode.TooLarge }, "bound: " + bounded);
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            try { await clipboard.WriteTextAsync("wrong", canceled.Token); throw new InvalidOperationException("Cancellation was ignored."); }
            catch (OperationCanceledException) { }
        }
        Check(await clipboard.ReadTextAsync(30) is PlatformResult<string?>.Success { Value: sample }, "canceled write unchanged and retry");
        using (var late = new CancellationTokenSource())
        {
            owner.AfterDispatch = late.Cancel;
            Check(await clipboard.WriteTextAsync(sample, late.Token) is PlatformResult<PlatformUnit>.Success, "late cancellation retains actual write outcome");
        }
        using (var pending = new CancellationTokenSource())
        {
            owner.AfterDispatch = pending.Cancel;
            try { await clipboard.ReadTextAsync(30, pending.Token); throw new InvalidOperationException("Read cancellation was ignored."); }
            catch (OperationCanceledException) { }
        }
        Check(await clipboard.ReadTextAsync(30) is PlatformResult<string?>.Success { Value: sample }, "retry after drained canceled read");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        start.ArgumentList.Add("--observer");
        using var observer = Process.Start(start)!;
        Task<string> observerOutput = observer.StandardOutput.ReadToEndAsync();
        Task<string> observerError = observer.StandardError.ReadToEndAsync();
        bool observerCompleted = false;
        try
        {
            await Task.WhenAll(observerOutput, observerError, observer.WaitForExitAsync()).WaitScaledAsync(TimeSpan.FromSeconds(20));
            observerCompleted = true;
        }
        finally
        {
            if (!observer.HasExited) observer.Kill(entireProcessTree: true);
            await observer.WaitForExitAsync();
            if (!observerCompleted) Console.Error.Write(await observerError);
        }
        string actual = await observerOutput;
        Check(observer.ExitCode == 0 && actual == sample, "independent native observer: " + actual + " stderr: " + await observerError);
        await FormatsAsync(clipboard);
        await using var replacement = LinuxPlatformProvider.CreateTextClipboard(owner);
        Check(await replacement.WriteTextAsync("replacement") is PlatformResult<PlatformUnit>.Success, "replacement owns clipboard");
        await clipboard.DisposeAsync();
        Check(await replacement.ReadTextAsync(30) is PlatformResult<string?>.Success { Value: "replacement" }, "disposing previous owner preserves new owner");
        Console.WriteLine("PASS GTK native clipboard: absent, empty, unicode, bounds, cancellation, independent process observer. Display=" + Environment.GetEnvironmentVariable("DISPLAY") + " GDK_BACKEND=" + Environment.GetEnvironmentVariable("GDK_BACKEND") + " Wayland=" + Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
    }

    [Test, Explicit, Category("PortalCancel")]
    public async Task PortalCancelAsync()
    {
        await using var owner = new GtkOwner();
        await using var clipboard = LinuxPlatformProvider.CreateTextClipboard(owner);
        await ExportPortalParentAsync(owner);
        var files = LinuxPlatformProvider.CreateFileDialogs(owner);
        await using var bus = await DBusConnection.ConnectAsync(DBusBus.Session) is PlatformResult<DBusConnection>.Success(var connected) ? connected
            : throw new InvalidOperationException("No session bus.");
        var earlier = await PortalRequestsAsync(bus);
        using var cancellation = new CancellationTokenSource();
        var request = files.OpenFileAsync(new OpenFileOptions(), cancellation.Token).AsTask();
        // Cancel once the portal has exported the request's object, so the caller cancels a live request.
        var live = TestTimeouts.Start(TimeSpan.FromSeconds(10));
        while (!request.IsCompleted && !(await PortalRequestsAsync(bus)).Except(earlier).Any())
        {
            if (live.IsExpired) throw live.Expired();
            await Task.Delay(50);
        }
        live.Succeeded();
        cancellation.Cancel();
        try
        {
            var result = await request.WaitScaledAsync(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Expected a live portal request cancelled by the caller; got " + result);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        Console.WriteLine("PASS real desktop portal request and cancellation; clipboard untouched.");
    }

    // The portal's live Request objects, /org/freedesktop/portal/desktop/request/<sender>/<token>.
    private static async Task<HashSet<string>> PortalRequestsAsync(DBusConnection bus)
    {
        const string root = "/org/freedesktop/portal/desktop/request";
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string sender in await ChildrenAsync(root))
            foreach (string token in await ChildrenAsync($"{root}/{sender}")) paths.Add($"{root}/{sender}/{token}");
        return paths;

        async Task<IEnumerable<string>> ChildrenAsync(string path)
        {
            try
            {
                var reply = await new DBusProxy(bus, "org.freedesktop.portal.Desktop", path).CallAsync("org.freedesktop.DBus.Introspectable", "Introspect");
                return Regex.Matches(reply[0].GetString(), "<node name=\"([^\"/]+)\"").Select(static match => match.Groups[1].Value).ToList();
            }
            catch (DBusException) { return []; }
        }
    }

    [Test, Explicit, Category("DirectoryNative")]
    public async Task DirectoryNativeAsync()
    {
        await using var owner = new GtkOwner();
        await using var clipboard = LinuxPlatformProvider.CreateTextClipboard(owner);
        await ExportPortalParentAsync(owner);
        var directories = LinuxPlatformProvider.CreateGtkNativeFileDialogs(owner);
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.AfterDispatch = () => shown.TrySetResult();
        using (var cancellation = new CancellationTokenSource())
        {
            var selection = directories.OpenDirectoryAsync(new(), cancellation.Token).AsTask();
            await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
            try { await selection.WaitScaledAsync(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("Directory cancellation ignored."); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        // Filters, the initial folder and multiple selection reach the chooser. Without a portal, GTK shows its own
        // dialog, which reports the options it was given.
        string folder = Directory.CreateTempSubdirectory("rax-chooser-").FullName;
        try
        {
            ChooserState? state = null;
            shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            owner.AfterDispatch = () => shown.TrySetResult();
            using var cancellation = new CancellationTokenSource();
            var files = directories.OpenFilesAsync(new OpenFileOptions
            {
                Filters = [new("Images", ["png", "jpg"]), new("All files", ["*"])], InitialDirectory = folder,
            }, cancellation.Token).AsTask();
            await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
            // The dialog applies the folder once its main loop has run; read it from later dispatches.
            for (var deadline = DateTime.UtcNow.AddSeconds(5); state?.Folder is null && DateTime.UtcNow < deadline; await Task.Delay(50))
                await owner.InvokeAsync(_ => state = ChooserState.Read());
            cancellation.Cancel();
            try { await files.WaitScaledAsync(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("Multiple selection cancellation ignored."); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Check(state is { Multiple: true, Current: "Images", Folder: var shownFolder } && state.Filters.SequenceEqual(["Images", "All files"]) && shownFolder == folder,
                $"GTK chooser options: {state}");

            // MIME types reach the chooser's filter.
            state = null;
            shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            owner.AfterDispatch = () => shown.TrySetResult();
            using var typed = new CancellationTokenSource();
            var pictures = directories.OpenFileAsync(new OpenFileOptions { Filters = [new("Pictures", ["png"]) { MimeTypes = ["image/*"] }] }, typed.Token).AsTask();
            await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
            for (var deadline = DateTime.UtcNow.AddSeconds(5); state is null && DateTime.UtcNow < deadline; await Task.Delay(50))
                await owner.InvokeAsync(_ => state = ChooserState.Read());
            typed.Cancel();
            try { await pictures.WaitScaledAsync(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("MIME filter cancellation ignored."); }
            catch (OperationCanceledException) when (typed.IsCancellationRequested) { }
            Check(state is { Rules: [var rules] } && rules.Contains("(1, 'image/*')", StringComparison.Ordinal) && rules.Contains("*.[pP][nN][gG]", StringComparison.Ordinal),
                $"GTK MIME filter: {state}");

            // Several directories: SELECT_FOLDER with select-multiple.
            state = null;
            shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            owner.AfterDispatch = () => shown.TrySetResult();
            using var folders = new CancellationTokenSource();
            var several = directories.OpenDirectoriesAsync(new OpenDirectoryOptions { InitialDirectory = folder }, folders.Token).AsTask();
            await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
            for (var deadline = DateTime.UtcNow.AddSeconds(5); state is null && DateTime.UtcNow < deadline; await Task.Delay(50))
                await owner.InvokeAsync(_ => state = ChooserState.Read());
            folders.Cancel();
            try { await several.WaitScaledAsync(TimeSpan.FromSeconds(5)); throw new InvalidOperationException("Directories cancellation ignored."); }
            catch (OperationCanceledException) when (folders.IsCancellationRequested) { }
            Check(state is { Multiple: true, Action: 2 }, $"GTK folder multi-select: {state}");

            // The filter left selected when the user accepts is the result's SelectedFilter.
            state = null;
            shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            owner.AfterDispatch = () => shown.TrySetResult();
            var text = new FileDialogFilter("Text", ["txt"]);
            var save = directories.SaveFileAsync(new SaveFileOptions("chosen.txt") { Filters = [new("Images", ["png"]), text], InitialDirectory = folder }).AsTask();
            await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
            for (var deadline = DateTime.UtcNow.AddSeconds(5); state?.Folder != folder && DateTime.UtcNow < deadline; await Task.Delay(50))
                await owner.InvokeAsync(_ => state = ChooserState.Read());
            bool accepted = false;
            await owner.InvokeAsync(_ => accepted = ChooserState.Accept(1));
            var saved = await save.WaitScaledAsync(TimeSpan.FromSeconds(5));
            Check(accepted && saved is PickerResult<ISaveFileLease>.Selected { SelectedFilter: var chosen, Value.DisplayName: "chosen.txt" } && chosen == text,
                $"GTK chosen filter: {saved}");
            if (saved is PickerResult<ISaveFileLease>.Selected(var lease)) await lease.DisposeAsync();
        }
        finally { Directory.Delete(folder, recursive: true); }
        shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.AfterDispatch = () => shown.TrySetResult();
        var pendingDirectory = directories.OpenDirectoryAsync(new()).AsTask();
        await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
        await owner.CloseWindowAsync();
        Check(await pendingDirectory.WaitScaledAsync(TimeSpan.FromSeconds(5)) is PickerResult<IDirectoryLease>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed }, "GTK native directory owner destruction");
        Console.WriteLine("PASS GTK3 native directory chooser cancellation, retry and destroyed-owner cleanup.");
    }

    [Test, Explicit, Category("DirectoryLoopStopped")]
    public async Task DirectoryLoopStoppedAsync()
    {
        await using var owner = new GtkOwner();
        await using var clipboard = LinuxPlatformProvider.CreateTextClipboard(owner);
        await ExportPortalParentAsync(owner);
        // The GTK loop can quit while a chooser is open, before presentation shutdown.
        // Queued native cancellation and cleanup can then never run; shutdown must not wait for them.
        // Not `await using`: a regression must fail with the bounded wait below, not hang in disposal.
        var presentation = new PresentationLifetime(() => owner.IsAvailable, owner.Generation);
        var files = new PresentationFiles(presentation, LinuxPlatformProvider.CreateGtkNativeFileDialogs(owner));
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.AfterDispatch = () => shown.TrySetResult();
        var pending = files.OpenDirectoryAsync(new()).AsTask();
        await shown.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
        await owner.StopLoopAsync(destroyWindow: false);
        await presentation.DisposeAsync().AsTask().WaitScaledAsync(TimeSpan.FromSeconds(10));
        Check(await pending.WaitScaledAsync(TimeSpan.FromSeconds(1)) is PickerResult<IDirectoryLease>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed }, "stopped GTK loop chooser shutdown");
        Console.WriteLine("PASS GTK3 native directory chooser completes and presentation shutdown drains after the GTK loop stopped.");
    }

    // HTML, RTF, PNG and files written in one ownership and read back, by Runic Artifex and by an independent GTK process, and
    // the owner-change watch when another process takes the clipboard.
    private static async Task FormatsAsync(LinuxTextClipboard clipboard)
    {
        string directory = Directory.CreateTempSubdirectory("rax-clipboard-").FullName;
        try
        {
            const string html = "<p>Runic <b>bold</b> é 日本</p>";
            const string rtf = "{\\rtf1\\ansi caf\\'e9 \\b bold\\b0}";
            string first = Path.Combine(directory, "first file #1.txt"), second = Path.Combine(directory, "second dir");
            File.WriteAllText(first, "a");
            Directory.CreateDirectory(second);
            byte[] png = Png();
            var write = await clipboard.WriteAsync(new DesktopClipboardContent { Text = "plain", Html = html, Rtf = rtf, Image = png, Files = [first, second] });
            Check(write is PlatformResult<PlatformUnit>.Success, "one write of every format: " + write);
            var formats = await clipboard.GetFormatsAsync();
            Check(formats is PlatformResult<DesktopClipboardFormats>.Success { Value: var all } && all == (DesktopClipboardFormats.Text | DesktopClipboardFormats.Html
                | DesktopClipboardFormats.Rtf | DesktopClipboardFormats.Image | DesktopClipboardFormats.Files), "every format: " + formats);
            Check(await clipboard.ReadTextAsync(10) is PlatformResult<string?>.Success { Value: "plain" }, "text of one write");
            Check(await clipboard.ReadHtmlAsync(html.Length) is PlatformResult<string?>.Success { Value: html }, "HTML");
            Check(await clipboard.ReadHtmlAsync(html.Length - 1) is PlatformResult<string?>.Failed { Code: PlatformFailureCode.TooLarge }, "HTML bound");
            Check(await clipboard.ReadRtfAsync(rtf.Length) is PlatformResult<string?>.Success { Value: rtf }, "RTF");
            var image = await clipboard.ReadImageAsync(png.Length);
            Check(image is PlatformResult<byte[]?>.Success { Value: { } same } && same.AsSpan().SequenceEqual(png), "PNG as written: " + image);
            Check(await clipboard.ReadImageAsync(png.Length - 1) is PlatformResult<byte[]?>.Failed { Code: PlatformFailureCode.TooLarge }, "PNG bound");
            var files = await clipboard.ReadFilesAsync(2);
            Check(files is PlatformResult<ImmutableArray<string>>.Success { Value: [var a, var b] } && a == first && b == second, "files: " + files);
            Check(await clipboard.ReadFilesAsync(1) is PlatformResult<ImmutableArray<string>>.Failed { Code: PlatformFailureCode.TooLarge }, "file bound");

            // An independent GTK process reads what a GTK application pastes.
            string observed = await PeerAsync("--observer-formats");
            foreach (var expected in new[] { "text/html", "text/rtf", "image/png", "text/uri-list", "x-special/gnome-copied-files", "html:" + html,
                "uris:" + LinuxTextClipboardUris(first, second), "image:2x1" })
                Check(observed.Split('\n').Contains(expected), $"the independent reader sees {expected}: {observed}");
            Console.WriteLine("PASS GTK 3 HTML, RTF, PNG and files in one ownership, read by Runic and by an independent GTK process");

            // The watch reports the formats now, then the change when another process takes the clipboard.
            using var cancellation = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));
            await using var watch = clipboard.WatchAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
            Check(await watch.MoveNextAsync() && watch.Current is PlatformResult<DesktopClipboardFormats>.Success { Value: var now } && now.HasFlag(DesktopClipboardFormats.Files),
                "the watch's first formats: " + watch.Current);
            var taking = PeerAsync("--observer-take", "taken");
            Check(await watch.MoveNextAsync() && watch.Current is PlatformResult<DesktopClipboardFormats>.Success { Value: var changed } && !changed.HasFlag(DesktopClipboardFormats.Files),
                "the watch after another process took the clipboard: " + watch.Current);
            await taking;
            Console.WriteLine("PASS GTK 3 owner-change watch");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string LinuxTextClipboardUris(params string[] paths) => string.Join(" ", paths.Select(LinuxTextClipboard.UriOf));

    // A 2×1 RGBA PNG, as GdkPixbuf writes it.
    private static byte[] Png()
    {
        nint pixbuf = Native.PixbufNew(0, 1, 8, 2, 1);
        nint buffer = 0;
        try
        {
            Native.PixbufFill(pixbuf, 0x3060_90FF);
            if (Native.SaveToBuffer(pixbuf, out buffer, out nuint size, "png", 0, 0, out _) == 0) throw new InvalidOperationException("PNG encoding failed.");
            return Copy(buffer, size);
        }
        finally
        {
            if (buffer != 0) Native.Free(buffer);
            Native.Unref(pixbuf);
        }

        static unsafe byte[] Copy(nint buffer, nuint size) => new ReadOnlySpan<byte>((void*)buffer, checked((int)size)).ToArray();
    }

    // Runs this executable as an independent GTK peer and returns what it printed.
    private static async Task<string> PeerAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var peer = Process.Start(start)!;
        var output = peer.StandardOutput.ReadToEndAsync();
        var error = peer.StandardError.ReadToEndAsync();
        try { await Task.WhenAll(output, error, peer.WaitForExitAsync()).WaitScaledAsync(TimeSpan.FromSeconds(20)); }
        finally { if (!peer.HasExited) peer.Kill(entireProcessTree: true); }
        Check(peer.ExitCode == 0, $"the peer {arguments[0]} failed: {await error}");
        return await output;
    }

    // Every native mode of the former executable exported the GTK3 portal parent first.
    private static async Task ExportPortalParentAsync(GtkOwner owner)
    {
        await using (var parent = await new Gtk3PortalWindowOwner(owner).ExportParentAsync())
        {
            Check(parent.Identifier.StartsWith("x11:", StringComparison.Ordinal) || parent.Identifier.StartsWith("wayland:", StringComparison.Ordinal), "native portal parent export");
            Console.WriteLine("PASS GTK3 portal parent export: " + parent.Identifier.Split(':')[0]);
        }
    }

    private static void Check(bool value, string scenario) { if (!value) throw new InvalidOperationException(scenario); }
}

internal sealed class DisappearingOwner(Exception failure) : INativeWindowOwner
{
    public Guid Generation { get; } = Guid.NewGuid();
    public bool IsAvailable => true;
    public ValueTask InvokeAsync(Action<nint> action, CancellationToken cancellationToken = default) => ValueTask.FromException(failure);
}

internal sealed class GtkOwner : INativeWindowOwner, IAsyncDisposable
{
    readonly ConcurrentQueue<(Action<nint>, TaskCompletionSource)> queue = new();
    readonly Thread thread;
    readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    volatile bool stopping;
    volatile bool closed;
    volatile bool keepWindow;
    public Action? AfterDispatch { get; set; }
    public Guid Generation { get; } = Guid.NewGuid();
    public bool IsAvailable => !stopping && !closed;
    public GtkOwner()
    {
        thread = new Thread(() =>
        {
            if (Native.Init(0, 0) == 0) { started.SetException(new InvalidOperationException("GTK display unavailable")); return; }
            nint window = Native.NewWindow(0);
            Native.Show(window);
            started.SetResult();
            while (!stopping)
            {
                while (Native.Iteration(0, 0) != 0) { }
                if (queue.TryDequeue(out var item))
                    try { item.Item1(window); var after = AfterDispatch; AfterDispatch = null; after?.Invoke(); item.Item2.SetResult(); } catch (Exception e) { item.Item2.SetException(e); }
                while (Native.Iteration(0, 0) != 0) { }
                Thread.Sleep(1);
            }
            if (!closed && !keepWindow) Native.Destroy(window);
        });
        thread.Start();
    }
    public async ValueTask InvokeAsync(Action<nint> action, CancellationToken cancellationToken = default)
    {
        await started.Task;
        cancellationToken.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Enqueue((handle => { cancellationToken.ThrowIfCancellationRequested(); if (closed) throw new OwnerClosedException(); action(handle); }, completion));
        await completion.Task;
    }
    public ValueTask CloseWindowAsync() => InvokeAsync(window => { Native.Destroy(window); closed = true; });
    // Quits the loop; the thread no longer iterates GTK. A kept window models a loop
    // that quit before its windows were destroyed.
    public ValueTask StopLoopAsync(bool destroyWindow) { keepWindow = !destroyWindow; return DisposeAsync(); }
    public ValueTask DisposeAsync() { stopping = true; thread.Join(); return ValueTask.CompletedTask; }
}

// The options of the GTK file chooser dialog that is open, read on the GTK thread.
internal sealed record ChooserState(bool Multiple, string[] Filters, string? Current, string? Folder)
{
    // GTK_FILE_CHOOSER_ACTION_*: 0 open, 1 save, 2 select folder.
    internal int Action { get; init; }
    // Each filter as gtk_file_filter_to_gvariant prints it, with its (0, glob) and (1, MIME type) rules.
    internal string[] Rules { get; init; } = [];

    // On the owner's thread: the shown chooser, which selects the filter at the index and accepts.
    internal static bool Accept(int filter)
    {
        nint toplevels = Native.ListToplevels();
        try
        {
            for (nint node = toplevels; node != 0; node = Marshal.ReadIntPtr(node, IntPtr.Size))
            {
                nint window = Marshal.ReadIntPtr(node);
                if (Native.IsA(window, Native.FileChooserType()) == 0) continue;
                nint list = Native.ListFilters(window);
                nint item = list;
                for (int index = 0; index < filter && item != 0; index++) item = Marshal.ReadIntPtr(item, IntPtr.Size);
                if (item != 0) Native.SetFilter(window, Marshal.ReadIntPtr(item));
                Native.FreeSList(list);
                Native.Respond(window, -3); // GTK_RESPONSE_ACCEPT
                return true;
            }
            return false;
        }
        finally { Native.FreeList(toplevels); }
    }

    internal static ChooserState? Read()
    {
        nint toplevels = Native.ListToplevels();
        try
        {
            for (nint node = toplevels; node != 0; node = Marshal.ReadIntPtr(node, IntPtr.Size))
            {
                nint window = Marshal.ReadIntPtr(node);
                if (Native.IsA(window, Native.FileChooserType()) == 0) continue;
                var filters = new List<string>();
                var rules = new List<string>();
                nint list = Native.ListFilters(window);
                for (nint item = list; item != 0; item = Marshal.ReadIntPtr(item, IntPtr.Size))
                {
                    nint native = Marshal.ReadIntPtr(item);
                    filters.Add(Marshal.PtrToStringUTF8(Native.FilterName(native)) ?? "");
                    nint variant = Native.VariantRefSink(Native.FilterToVariant(native));
                    nint printed = Native.VariantPrint(variant, 0);
                    rules.Add(Marshal.PtrToStringUTF8(printed) ?? "");
                    Native.Free(printed);
                    Native.VariantUnref(variant);
                }
                Native.FreeSList(list);
                nint current = Native.CurrentFilter(window);
                nint folder = Native.CurrentFolder(window);
                try
                {
                    return new(Native.SelectMultiple(window) != 0, [.. filters],
                        current == 0 ? null : Marshal.PtrToStringUTF8(Native.FilterName(current)), Marshal.PtrToStringUTF8(folder))
                    { Action = Native.GetAction(window), Rules = [.. rules] };
                }
                finally { Native.Free(folder); }
            }
            return null;
        }
        finally { Native.FreeList(toplevels); }
    }
    public override string ToString() => $"multiple {Multiple}, action {Action}, filters [{string.Join(", ", Filters)}], rules [{string.Join(" ", Rules)}], current {Current}, folder {Folder}";
}

internal static partial class Native
{
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_window_list_toplevels")] internal static partial nint ListToplevels();
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_list_free")] internal static partial void FreeList(nint list);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_slist_free")] internal static partial void FreeSList(nint list);
    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_type_check_instance_is_a")] internal static partial int IsA(nint instance, nint type);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_get_type")] internal static partial nint FileChooserType();
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_get_select_multiple")] internal static partial int SelectMultiple(nint chooser);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_list_filters")] internal static partial nint ListFilters(nint chooser);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_get_filter")] internal static partial nint CurrentFilter(nint chooser);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_get_current_folder")] internal static partial nint CurrentFolder(nint chooser);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_filter_get_name")] internal static partial nint FilterName(nint filter);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_filter_to_gvariant")] internal static partial nint FilterToVariant(nint filter);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_get_action")] internal static partial int GetAction(nint chooser);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_file_chooser_set_filter")] internal static partial void SetFilter(nint chooser, nint filter);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_dialog_response")] internal static partial void Respond(nint dialog, int response);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_variant_ref_sink")] internal static partial nint VariantRefSink(nint value);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_variant_unref")] internal static partial void VariantUnref(nint value);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_variant_print")] internal static partial nint VariantPrint(nint value, int typeAnnotate);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_window_new")] internal static partial nint NewWindow(int type);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_widget_show")] internal static partial void Show(nint window);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_widget_destroy")] internal static partial void Destroy(nint window);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_init_check")] internal static partial int Init(nint argc, nint argv);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_main_context_iteration")] internal static partial int Iteration(nint context, int block);
    [LibraryImport("libgdk-3.so.0", EntryPoint = "gdk_atom_intern", StringMarshalling = StringMarshalling.Utf8)] internal static partial nint Atom(string name, int only);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_get")] internal static partial nint Clipboard(nint atom);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_wait_for_text")] internal static partial nint WaitText(nint clipboard);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_clear")] internal static partial void Clear(nint clipboard);
    [LibraryImport("libglib-2.0.so.0", EntryPoint = "g_free")] internal static partial void Free(nint pointer);
    [LibraryImport("libgdk_pixbuf-2.0.so.0", EntryPoint = "gdk_pixbuf_new")] internal static partial nint PixbufNew(int colorspace, int alpha, int bits, int width, int height);
    [LibraryImport("libgdk_pixbuf-2.0.so.0", EntryPoint = "gdk_pixbuf_fill")] internal static partial void PixbufFill(nint pixbuf, uint pixel);
    [LibraryImport("libgdk_pixbuf-2.0.so.0", EntryPoint = "gdk_pixbuf_get_width")] internal static partial int PixbufWidth(nint pixbuf);
    [LibraryImport("libgdk_pixbuf-2.0.so.0", EntryPoint = "gdk_pixbuf_get_height")] internal static partial int PixbufHeight(nint pixbuf);
    [LibraryImport("libgdk_pixbuf-2.0.so.0", EntryPoint = "gdk_pixbuf_save_to_bufferv", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SaveToBuffer(nint pixbuf, out nint buffer, out nuint size, string type, nint keys, nint values, out nint error);
    [LibraryImport("libgobject-2.0.so.0", EntryPoint = "g_object_unref")] internal static partial void Unref(nint instance);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_wait_for_targets")] internal static partial int WaitTargets(nint clipboard, out nint targets, out int count);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_wait_for_contents")] internal static partial nint WaitContents(nint clipboard, nint target);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_wait_for_image")] internal static partial nint WaitImage(nint clipboard);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_clipboard_set_text", StringMarshalling = StringMarshalling.Utf8)] internal static partial void SetText(nint clipboard, string text, int length);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_selection_data_get_length")] internal static partial int DataLength(nint selection);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_selection_data_get_data")] internal static partial nint Data(nint selection);
    [LibraryImport("libgtk-3.so.0", EntryPoint = "gtk_selection_data_free")] internal static partial void DataFree(nint selection);
    [LibraryImport("libgdk-3.so.0", EntryPoint = "gdk_atom_name")] internal static partial nint AtomName(nint atom);
}
