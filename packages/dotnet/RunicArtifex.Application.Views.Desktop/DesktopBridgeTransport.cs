using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Desktop;

namespace RunicArtifex.Application.Views.Desktop;

/// <summary>Carries the Views protocol of one window over a Desktop surface.</summary>
/// <remarks>
/// <para>
/// Requests arrive on one capability, <c>__raxViews</c>, which <c>rax-desktop-views.js</c> calls with each
/// request's JSON. Pushes travel as raw data to the page's bridge, to every page of the surface or to one connection,
/// and reach the listeners of <c>__raxBridge.onMessage</c> without evaluating script, so a Content-Security-Policy
/// without <c>'unsafe-eval'</c> receives them. A connection is one authenticated WebSocket: its key is the Desktop
/// connection id, which is also its client key, and a reconnect is a new connection.
/// </para>
/// <para>
/// The requests of one connection are admitted in the order the page sent them. Disposing the transport removes the
/// capability and stops pushes, while the surface itself stays open. A window uses this to close its Views before
/// accepted operations have drained.
/// </para>
/// </remarks>
public sealed class DesktopBridgeTransport : IBridgeConnectionTransport, IBridgeUniqueConnectionKeys, IDisposable
{
    // The capability that rax-desktop-views.js calls with one request.
    internal const string RequestCapability = "__raxViews";

    // The log category of Desktop Bridge delivery failures.
    internal const string LogCategory = "RunicArtifex.Application.Views.Desktop";

    private readonly object _gate = new();
    private readonly DesktopSurface _surface;
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, Task> _broadcast;
    private readonly Func<ulong, ReadOnlyMemory<byte>, CancellationToken, Task<bool>> _send;
    private readonly ILogger? _logger;
    private Serving? _serving;
    private bool _disposed;

    // The surface whose pages this transport serves (DesktopPlatformServices.AttachWindowServices checks it).
    internal DesktopSurface Surface => _surface;

    /// <summary>Creates a transport for <paramref name="surface"/>.</summary>
    public DesktopBridgeTransport(DesktopSurface surface)
        : this(surface ?? throw new ArgumentNullException(nameof(surface)), logger: null)
    {
    }

    // Without a logger, delivery failures are written to System.Diagnostics.Trace.
    internal DesktopBridgeTransport(DesktopSurface surface, ILogger? logger)
        : this(surface ?? throw new ArgumentNullException(nameof(surface)),
            (message, token) => surface.PushViewsMessageAsync(message, token),
            (connection, message, token) => surface.PushViewsMessageAsync(connection, message, token), logger)
    {
    }

    // The push senders are replaceable for headless tests of delivery order.
    internal DesktopBridgeTransport(DesktopSurface surface, Func<ReadOnlyMemory<byte>, CancellationToken, Task> broadcast,
        Func<ulong, ReadOnlyMemory<byte>, CancellationToken, Task<bool>> send, ILogger? logger = null)
    {
        _surface = surface;
        _broadcast = broadcast;
        _send = send;
        _logger = logger;
    }

    internal bool IsServing
    {
        get { lock (_gate) return _serving is not null; }
    }

    /// <inheritdoc />
    public IDisposable Serve(IBridgeRequestHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_serving is not null) throw new InvalidOperationException("The transport already serves a request handler.");
            var serving = new Serving(this, handler);
            try
            {
                // Connection events first: a page that connects meanwhile is reported when it disconnects.
                serving.Connections = _surface.SubscribeConnectionEvents(connection =>
                {
                    if (connection.Kind == DesktopConnectionEventKind.Disconnected)
                        handler.ConnectionClosed(connection.SessionId.ToString(CultureInfo.InvariantCulture));
                });
                serving.Capability = _surface.RegisterCapability(RequestCapability,
                    (invocation, token) => HandleAsync(handler, invocation, token));
                // blobs/1: the window's blobs and uploads, below the surface's URL. Not without blobs/1
                // (BridgeBlobs.IsSupported), so a trimmed or NativeAOT publish drops the blob exchange (sdk#1193).
                if (BridgeBlobs.IsSupported && handler is BridgeDispatcher dispatcher)
                {
                    var surface = _surface;
                    dispatcher.Blobs.Attach(BridgeBlobEndpoint.Below(() => surface.CurrentUrl));
                    serving.Blobs = _surface.ServeBlobs((exchange, token) => DesktopBlobExchange.ServeAsync(dispatcher.Blobs, exchange, token));
                    serving.Detach = dispatcher.Blobs.Detach;
                }
            }
            catch
            {
                serving.Release();
                throw;
            }
            _serving = serving;
            return serving;
        }
    }

    /// <inheritdoc />
    public async ValueTask BroadcastAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        lock (_gate) if (_disposed) return;
        cancellationToken.ThrowIfCancellationRequested();
        try { await _broadcast(message, cancellationToken).ConfigureAwait(false); }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed)) { }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ReportDeliveryFailure(error);
        }
    }

    // The origin the page of the Bridge connection connectionKey has in its browser, as the surface admitted it, or null
    // for an unknown or closed connection (region/1: the embedder of a region that the connection declared).
    internal string? ConnectionOrigin(string connectionKey)
    {
        if (!ulong.TryParse(connectionKey, NumberStyles.None, CultureInfo.InvariantCulture, out var connection)) return null;
        try { return _surface.ConnectionOrigin(connection); }
        catch (ObjectDisposedException) { return null; }
    }

    /// <inheritdoc />
    public async ValueTask<bool> SendAsync(string connectionKey, ReadOnlyMemory<byte> message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionKey);
        lock (_gate) if (_disposed) return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (!ulong.TryParse(connectionKey, NumberStyles.None, CultureInfo.InvariantCulture, out var connection)) return false;
        try { return await _send(connection, message, cancellationToken).ConfigureAwait(false); }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed)) { return false; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            ReportDeliveryFailure(error);
            return false;
        }
    }

    /// <summary>Removes the capability and stops pushes; the surface stays open.</summary>
    public void Dispose()
    {
        Serving? serving;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            serving = _serving;
            _serving = null;
        }
        serving?.Release();
    }

    // PresentationSession.Id is WebUiEvent.ConnectionId, allocated for an authenticated WebSocket connection. It is
    // deliberately not the engine's private session GUID. Desktop has one browser client for a connection, so the
    // trusted client and connection identities are the same value; reconnecting receives a different key. The id is a
    // counter of the window's engine that never repeats, so the transport declares IBridgeUniqueConnectionKeys.
    private static async ValueTask<PresentationResult> HandleAsync(IBridgeRequestHandler handler,
        PresentationInvocation invocation, CancellationToken cancellationToken)
    {
        if (invocation.ArgumentCount < 1) return PresentationResult.None;
        var key = invocation.Session.Id.ToString(CultureInfo.InvariantCulture);
        // The request's UTF-8 JSON is a slice of the page's packet, which no other invocation shares and nothing
        // reuses; it stays valid while this capability handler awaits the request. The reply's UTF-8 JSON, which the
        // handler does not reuse, is copied into the reply packet as it is: neither is decoded to a string.
        // The connection's kind comes from the slot its WebSocket was admitted to, by the credential it offered.
        var request = new BridgeRequest(invocation.GetBytes(0), key, key)
        {
            ConnectionKind = invocation.Session.Slot == RunicArtifex.Desktop.Internal.DesktopConnectionSlot.SidePanel
                ? RaxConnectionKind.SidePanel
                : RaxConnectionKind.Page,
        };
        var reply = await handler.HandleAsync(request, cancellationToken).ConfigureAwait(false);
        return PresentationResult.FromUtf8(reply);
    }

    private void ReportDeliveryFailure(Exception error)
    {
        if (_logger is null) Trace.TraceError($"Views push delivery failed: {error}");
        else DesktopLog.PushDeliveryFailed(_logger, error, error.GetType().FullName ?? error.GetType().Name);
    }

    private void Remove(Serving serving)
    {
        lock (_gate)
            if (ReferenceEquals(_serving, serving)) _serving = null;
    }

    private sealed class Serving(DesktopBridgeTransport owner, IBridgeRequestHandler handler) : IDisposable
    {
        private DesktopBridgeTransport? _owner = owner;
        private IDisposable? _connections;
        private IDisposable? _capability;

        public IBridgeRequestHandler Handler { get; } = handler;

        public IDisposable Connections { set => _connections = value; }

        public IDisposable Capability { set => _capability = value; }

        public IDisposable Blobs { set => _blobs = value; }

        public Action? Detach { get; set; }

        private IDisposable? _blobs;

        // The lease: stops serving and removes the capability.
        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.Remove(this);
            Release();
        }

        public void Release()
        {
            Interlocked.Exchange(ref _capability, null)?.Dispose();
            Interlocked.Exchange(ref _connections, null)?.Dispose();
            Interlocked.Exchange(ref _blobs, null)?.Dispose();
            Detach?.Invoke();
        }
    }
}
