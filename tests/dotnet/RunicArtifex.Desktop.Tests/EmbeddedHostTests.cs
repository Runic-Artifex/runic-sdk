using TUnit.Core;
using RunicArtifex.Desktop;

namespace RunicArtifex.Desktop.Tests;

public sealed class EmbeddedHostTests
{
    [Test]
    public async Task PresentationCloseWaitsForNativeCallbackCleanup()
    {
        var factory = new RecordingHostFactory();
        WebUiApplication.SetEmbeddedHostFactory(factory);
        WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
        await using var window = new WebUiWindow();
        RecordingHost? host = null;
        try
        {
            await window.ShowWebViewAsync("cleanup");
            host = Assert.IsType<RecordingHost>(factory.Host);
            host.ReleaseDisposal = new(TaskCreationOptions.RunContinuationsAsynchronously);
            host.CloseFromPlatform();
            await host.DisposalEntered.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));

            // Native destruction has cleared the handle, but release still needs the UI loop.
            var close = window.ClosePresentationAsync();
            Assert.False(close.IsCompleted);
            host.ReleaseDisposal.SetResult();
            await close.WaitScaledAsync(TimeSpan.FromSeconds(5));
            await WebUiApplication.WaitAsync().WaitScaledAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, host.DisposalCount);
        }
        finally
        {
            host?.ReleaseDisposal?.TrySetResult();
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
            WebUiApplication.SetEmbeddedHostFactory(null);
        }
    }

    [Test]
    public async Task CustomHostReceivesWindowOptionsAndParticipatesInLifecycle()
    {
        var factory = new RecordingHostFactory();
        WebUiApplication.SetEmbeddedHostFactory(factory);
        WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
        var icon = Path.GetTempFileName();
        try
        {
            Assert.True(WebUiApplication.EmbeddedWebViewExists);
            Assert.True(WebUiApplication.BrowserExists(WebUiBrowser.WebView));
            await using var window = new WebUiWindow();
            window.SetSize(900, 700);
            window.SetMinimumSize(400, 300);
            window.SetPosition(12, 34);
            window.SetResizable(false);
            window.SetFrameless(true);
            window.SetTransparent(true);
            window.SetHidden(true);
            window.SetKiosk(true);
            window.SetHighContrast(true);
            window.SetIconFile(icon);
            window.SetBrowserArguments("--custom=value");

            var firstUrl = await window.ShowWebViewAsync("first");
            var host = Assert.IsType<RecordingHost>(factory.Host);
            Assert.Equal(firstUrl, host.Url);
            Assert.Equal((nint)42, window.NativeWindowHandle);
            Assert.Equal(WebUiBrowser.WebView, window.CurrentBrowser);
            Assert.True(window.IsShown);
            Assert.Equal(900u, host.Options!.Width);
            Assert.Equal(700u, host.Options.Height);
            Assert.Equal(400u, host.Options.MinimumWidth);
            Assert.Equal(300u, host.Options.MinimumHeight);
            Assert.Equal(12, host.Options.X);
            Assert.Equal(34, host.Options.Y);
            Assert.False(host.Options.Resizable);
            Assert.True(host.Options.Frameless);
            Assert.True(host.Options.Transparent);
            Assert.True(host.Options.Hidden);
            Assert.True(host.Options.Kiosk);
            Assert.True(host.Options.HighContrast);
            Assert.Equal(Path.GetFullPath(icon), host.Options.IconFile);
            Assert.Equal("--custom=value", host.Options.BrowserArguments);

            await window.ShowWebViewAsync("second");
            Assert.Equal(1, host.NavigateCount);
            await window.FocusAsync();
            await window.MinimizeAsync();
            await window.MaximizeAsync();
            Assert.Equal(1, host.FocusCount);
            Assert.Equal(1, host.MinimizeCount);
            Assert.Equal(1, host.MaximizeCount);

            window.SetSize(910, 710);
            window.SetPosition(21, 43);
            window.SetHidden(false);
            await host.BeginMoveAsync();
            Assert.Equal((910u, 710u), host.LiveSize);
            Assert.Equal((21, 43), host.LivePosition);
            Assert.True(host.Visible);
            Assert.Equal(1, host.BeginMoveCount);

            host.CloseFromPlatform();
            await WebUiApplication.WaitAsync().WaitScaledAsync(TimeSpan.FromSeconds(5));
            Assert.Null(window.Url);
            Assert.Equal(WebUiBrowser.NoBrowser, window.CurrentBrowser);
        }
        finally
        {
            File.Delete(icon);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
            WebUiApplication.SetEmbeddedHostFactory(null);
        }
    }

    [Test]
    public async Task ReopeningReleasesAClosedHostWhoseCallbackHasNotRun()
    {
        var factory = new RecordingHostFactory();
        WebUiApplication.SetEmbeddedHostFactory(factory);
        WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
        try
        {
            await using var window = new WebUiWindow();
            await window.ShowWebViewAsync("first");
            var first = Assert.IsType<RecordingHost>(factory.Host);
            first.CloseWithoutNotification();

            await window.ShowWebViewAsync("second");

            Assert.NotSame(first, factory.Host);
            Assert.Equal(1, first.DisposalCount);
        }
        finally
        {
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
            WebUiApplication.SetEmbeddedHostFactory(null);
        }
    }

    internal sealed class RecordingHostFactory : IWebUiEmbeddedHostFactory
    {
        internal IWebUiEmbeddedHost? Host { get; private set; }

        public bool IsSupported => true;

        // Runs when a host is shown, as a WebView reporting its startup would.
        internal Action<WebUiEmbeddedHostOptions>? Shown { get; init; }

        public IWebUiEmbeddedHost Create() => Host = new RecordingHost { Shown = Shown };
    }

    internal sealed class RecordingHost : IWebUiEmbeddedHost
    {
        internal TaskCompletionSource DisposalEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? ReleaseDisposal { get; set; }
        internal int DisposalCount { get; private set; }
        public event EventHandler? Closed;

        public bool IsOpen { get; private set; }

        public nint NativeHandle => IsOpen ? 42 : 0;

        // DesktopMenuItem.OpenDevToolsCommandId (#1188): whether the window's developer tools are on, and how often
        // they were opened.
        internal bool DevTools { get; set; }

        internal int DevToolsOpened { get; private set; }

        public bool CanOpenDevTools => DevTools;

        public ValueTask<bool> OpenDevToolsAsync(CancellationToken cancellationToken = default)
        {
            if (!DevTools) return ValueTask.FromResult(false);
            DevToolsOpened++;
            return ValueTask.FromResult(true);
        }

        internal void MarkOpen() => IsOpen = true;

        internal Uri? Url { get; private set; }

        internal WebUiEmbeddedHostOptions? Options { get; private set; }

        internal int NavigateCount { get; private set; }

        internal int FocusCount { get; private set; }

        internal int MinimizeCount { get; private set; }

        internal int MaximizeCount { get; private set; }

        internal int BeginMoveCount { get; private set; }

        internal (uint Width, uint Height)? LiveSize { get; private set; }

        internal (int X, int Y)? LivePosition { get; private set; }

        internal bool? Visible { get; private set; }

        internal Action<WebUiEmbeddedHostOptions>? Shown { get; init; }

        public ValueTask ShowAsync(Uri url, WebUiEmbeddedHostOptions options, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Url = url;
            Options = options;
            IsOpen = true;
            Shown?.Invoke(options);
            return ValueTask.CompletedTask;
        }

        public ValueTask NavigateAsync(Uri url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Url = url;
            NavigateCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CloseFromPlatform();
            return ValueTask.CompletedTask;
        }

        public ValueTask FocusAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FocusCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask MinimizeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MinimizeCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask MaximizeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MaximizeCount++;
            return ValueTask.CompletedTask;
        }

        public ValueTask SetSizeAsync(uint width, uint height, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LiveSize = (width, height);
            return ValueTask.CompletedTask;
        }

        public ValueTask SetPositionAsync(int x, int y, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LivePosition = (x, y);
            return ValueTask.CompletedTask;
        }

        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Visible = visible;
            return ValueTask.CompletedTask;
        }

        public ValueTask BeginMoveAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BeginMoveCount++;
            return ValueTask.CompletedTask;
        }

        public async ValueTask DisposeAsync()
        {
            DisposalCount++;
            IsOpen = false;
            DisposalEntered.TrySetResult();
            if (ReleaseDisposal is { } release) await release.Task;
        }

        // A native window that has closed before its Closed callback was delivered.
        internal void CloseWithoutNotification() => IsOpen = false;

        internal void CloseFromPlatform()
        {
            if (!IsOpen)
            {
                return;
            }
            IsOpen = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
