using System.Text;
using System.Text.Json;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing;

/// <summary>A push that <see cref="InMemoryBridgeTransport"/> received from its window.</summary>
/// <param name="Json">The push, one JSON object.</param>
/// <param name="ConnectionKey">The connection a targeted push was sent to, or <see langword="null"/> for a broadcast to every connection.</param>
/// <remarks>
/// <see cref="Kind"/> and <see cref="Route"/> are read from <see cref="Json"/>, so a test can select the pushes of one
/// route: <c>host.Transport.TakeMessages().Where(message =&gt; message.Route == editor.Route)</c>.
/// </remarks>
public sealed record RaxBridgeMessage(string Json, string? ConnectionKey)
{
    /// <summary>
    /// The push's <c>kind</c>, such as <c>state</c>, <c>frame</c>, <c>failure</c> or <c>operation</c>, or
    /// <see langword="null"/> when it names none.
    /// </summary>
    public string? Kind => RaxViewPublication.HeaderOf(Json).Kind;

    /// <summary>The route the push belongs to (its <c>route</c>), or <see langword="null"/> when it names none.</summary>
    public string? Route => RaxViewPublication.HeaderOf(Json).Route;
}

/// <summary>
/// An in-memory <see cref="IBridgeTransport"/> for headless tests: requests run the window's real request handler and
/// generated Bridges, and pushes are recorded instead of reaching a page. No native UI runs.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Request"/> and <see cref="RequestAsync"/> send one Views protocol 5 request as JSON on a connection and
/// return the reply. A connection opens with its first request and stays open until <see cref="CloseConnection"/>;
/// like a page, it sends <c>hello</c> first. <see cref="Messages"/> lists the pushes the window sent, broadcasts and
/// pushes to one connection alike, in order.
/// </para>
/// <para>
/// <see cref="RaxViewDriver{TModel}"/> and <see cref="RaxWindowTestHost{TViewModel}"/> drive Views through this
/// transport by member, as the generated TypeScript clients do.
/// </para>
/// </remarks>
public sealed class InMemoryBridgeTransport : IBridgeConnectionTransport, IDisposable
{
    // RaxTestWindow: why the page takes no input now, such as a window-modal Window that blocks it, or null.
    internal Func<string?>? InputBlocked { get; set; }

    /// <summary>The connection key of requests that name none.</summary>
    public const string DefaultConnectionKey = "connection-1";

    /// <summary>The client key of requests that name none.</summary>
    public const string DefaultClientKey = "client-1";

    private readonly object _gate = new();
    private readonly HashSet<string> _connections = new(StringComparer.Ordinal);
    private readonly List<RaxBridgeMessage> _messages = [];
    private readonly List<(string Route, string Json)> _publications = [];
    // Connections that a test marked as a side panel's page (MarkSidePanel).
    private readonly HashSet<string> _sidePanels = new(StringComparer.Ordinal);
    // The hello the drivers sent on each connection, completed when it was answered.
    private readonly Dictionary<string, Task> _greeted = new(StringComparer.Ordinal);
    private TaskCompletionSource _published = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _messaged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IBridgeRequestHandler? _handler;
    private bool _disposed;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The transport already serves a handler.</exception>
    /// <exception cref="ObjectDisposedException">The transport was disposed.</exception>
    public IDisposable Serve(IBridgeRequestHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            ThrowIfDisposed();
            if (_handler is not null) throw new InvalidOperationException("The transport already serves a request handler.");
            _handler = handler;
        }
        return new ServeLease(this, handler);
    }

    /// <summary>Records a push to every connection.</summary>
    public ValueTask BroadcastAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Record(new(Encoding.UTF8.GetString(message.Span), null));
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The field drafts of the test's pages (<c>field-flush/1</c>). When it is set before a connection's first request,
    /// the connection lists <c>field-flush/1</c> in its hello and answers each <c>flush</c> push as a page does: it
    /// awaits this function with the connection's key, in which the test writes what the page would (for example
    /// <c>driver.Set(vm =&gt; vm.Title, "typed")</c>), and then sends <c>flush-reply</c>. A departure that the window
    /// starts, such as a navigation with a departure guard or <c>RequestCloseAsync</c>, waits for it up to 1 second.
    /// </summary>
    public Func<string, ValueTask>? FieldFlush { get; set; }

    /// <summary>Records a push to one open connection.</summary>
    public ValueTask<bool> SendAsync(string connectionKey, ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionKey);
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
            if (_disposed || !_connections.Contains(connectionKey)) return ValueTask.FromResult(false);
        var json = Encoding.UTF8.GetString(message.Span);
        Record(new(json, connectionKey));
        if (FieldFlush is { } flush && RaxViewPublication.HeaderOf(json).Kind == "flush") _ = AnswerFlushAsync(flush, json, connectionKey);
        return ValueTask.FromResult(true);
    }

    // field-flush/1: the page writes its drafts, then answers the flush.
    private async Task AnswerFlushAsync(Func<string, ValueTask> flush, string json, string connectionKey)
    {
        await Task.Yield();
        string id;
        using (var push = JsonDocument.Parse(json)) id = push.RootElement.GetProperty("id").GetString()!;
        try { await flush(connectionKey).ConfigureAwait(false); }
        finally
        {
            await RequestAsync(RaxJson.Write(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("kind", "flush-reply");
                writer.WriteString("id", id);
                writer.WriteEndObject();
            }), connectionKey, null, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Sends one request on a connection and blocks the calling thread until its reply.</summary>
    /// <param name="json">The request, one JSON object.</param>
    /// <param name="connectionKey">The connection; it opens with its first request.</param>
    /// <param name="clientKey">The client of a connection's first request; by default <see cref="DefaultClientKey"/>.</param>
    /// <returns>The reply's JSON.</returns>
    /// <remarks>
    /// The calling thread waits while the window handles the request, and the window's own asynchronous work, such as
    /// a model turn or an awaited command, continues on thread-pool threads. A suite that runs many tests in parallel on
    /// thread-pool threads can starve the pool this way: each blocked test holds a thread that the replies it waits for
    /// need. Use <see cref="RequestAsync"/> in such suites; it never blocks.
    /// </remarks>
    /// <exception cref="InvalidOperationException">No window serves the transport.</exception>
    public string Request(string json, string connectionKey = DefaultConnectionKey, string? clientKey = null) =>
        RequestAsync(json, connectionKey, clientKey).AsTask().GetAwaiter().GetResult();

    /// <summary>Sends one request on a connection and returns its reply when it arrives, without blocking a thread.</summary>
    /// <param name="json">The request, one JSON object.</param>
    /// <param name="connectionKey">The connection; it opens with its first request.</param>
    /// <param name="clientKey">The client of a connection's first request; by default <see cref="DefaultClientKey"/>.</param>
    /// <param name="cancellationToken">Cancels the request, as a closing page does.</param>
    /// <returns>The reply's JSON.</returns>
    /// <exception cref="InvalidOperationException">No window serves the transport.</exception>
    public async ValueTask<string> RequestAsync(string json, string connectionKey = DefaultConnectionKey,
        string? clientKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrEmpty(connectionKey);
        IBridgeRequestHandler handler;
        RaxConnectionKind kind;
        lock (_gate)
        {
            ThrowIfDisposed();
            handler = _handler ?? throw new InvalidOperationException("No window serves this transport.");
            _connections.Add(connectionKey);
            kind = _sidePanels.Contains(connectionKey) ? RaxConnectionKind.SidePanel : RaxConnectionKind.Page;
        }
        var reply = await handler.HandleAsync(
            new BridgeRequest(Encoding.UTF8.GetBytes(json), clientKey ?? DefaultClientKey, connectionKey) { ConnectionKind = kind },
            cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(reply.Span);
    }

    // Marks a connection as a side panel's page of the window (RaxConnectionKind.SidePanel), as Runic Artifex Desktop's panel
    // slot admits it (sdk#864). Mark it before its first request.
    internal void MarkSidePanel(string connectionKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionKey);
        lock (_gate) _sidePanels.Add(connectionKey);
    }

    /// <summary>
    /// Sets the languages a test connection reports in its <c>hello</c> (feature <c>client-languages/1</c>), as a
    /// browser reports its <c>navigator.languages</c>. Set them before the connection's first request; the window then
    /// lists them as the connection's <see cref="RaxConnection.Languages"/>. A connection without languages set reports
    /// none.
    /// </summary>
    /// <remarks>
    /// <code>
    /// host.Transport.SetLanguages("bob-tab", ["de-CH", "de", "en"]);
    /// var bob = host.Root.ForConnection("bob-tab", clientKey: "bob");
    /// </code>
    /// </remarks>
    /// <param name="connectionKey">The connection.</param>
    /// <param name="languages">BCP 47 tags, most preferred first; at most 16.</param>
    public void SetLanguages(string connectionKey, IReadOnlyList<string> languages)
    {
        ArgumentException.ThrowIfNullOrEmpty(connectionKey);
        ArgumentNullException.ThrowIfNull(languages);
        lock (_gate) _languages[connectionKey] = [.. languages];
    }

    private readonly Dictionary<string, string[]> _languages = new(StringComparer.Ordinal);

    /// <summary>Closes a connection, as a page that reloads or loses its connection does, and reports it to the window.</summary>
    /// <param name="connectionKey">The connection to close.</param>
    public void CloseConnection(string connectionKey = DefaultConnectionKey)
    {
        ArgumentNullException.ThrowIfNull(connectionKey);
        IBridgeRequestHandler? handler;
        lock (_gate)
        {
            if (!_connections.Remove(connectionKey)) return;
            _greeted.Remove(connectionKey);
            handler = _handler;
        }
        handler?.ConnectionClosed(connectionKey);
    }

    /// <summary>The pushes the window sent, in order, that <see cref="TakeMessages"/> has not taken.</summary>
    public IReadOnlyList<RaxBridgeMessage> Messages
    {
        get { lock (_gate) return [.. _messages]; }
    }

    /// <summary>Returns and removes the pushes the window sent since the previous call, in order.</summary>
    public IReadOnlyList<RaxBridgeMessage> TakeMessages()
    {
        lock (_gate)
        {
            RaxBridgeMessage[] messages = [.. _messages];
            _messages.Clear();
            return messages;
        }
    }

    // Completes at the next publication. Drivers wait on it instead of polling.
    internal Task NextPublication
    {
        get { lock (_gate) return _published.Task; }
    }

    // Completes at the next push.
    internal Task NextMessage
    {
        get { lock (_gate) return _messaged.Task; }
    }

    // Test presentations that answer the pushes to their connection (RaxTestPresentation).
    private readonly List<Action<RaxBridgeMessage>> _pushListeners = [];
    private Task _listened = Task.CompletedTask;

    // Calls listener with each push to one connection, on the thread pool, until the lease is disposed.
    internal IDisposable OnTargetedPush(Action<RaxBridgeMessage> listener)
    {
        lock (_gate) _pushListeners.Add(listener);
        return new PushListenerLease(this, listener);
    }

    private sealed class PushListenerLease(InMemoryBridgeTransport owner, Action<RaxBridgeMessage> listener) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate) owner._pushListeners.Remove(listener);
        }
    }

    private readonly Dictionary<(string Connection, string Route, string Member), int> _edits = [];

    // The next edit number of a member on a connection, as a generated setter numbers its edits.
    internal int NextEdit(string connectionKey, string route, string member)
    {
        lock (_gate)
        {
            var next = _edits.GetValueOrDefault((connectionKey, route, member)) + 1;
            _edits[(connectionKey, route, member)] = next;
            return next;
        }
    }

    // Whether the window serves the route.
    internal bool Serves(string route)
    {
        lock (_gate) return _handler is BridgeDispatcher dispatcher && dispatcher.Serves(route);
    }

    // Whether a window serves the transport: false once its window stopped serving it or the transport was disposed, after
    // which RequestAsync throws.
    internal bool Served
    {
        get { lock (_gate) return _handler is not null; }
    }

    private int _sessions;

    // Sends the hello of a connection the drivers use, once; concurrent requests on the connection wait for the same
    // hello. Each hello names a new session "{key}-session{n}": a reconnected connection cannot reuse the session of the
    // one that closed.
    internal async ValueTask EnsureHelloAsync(string connectionKey, string? clientKey = null,
        CancellationToken cancellationToken = default)
    {
        TaskCompletionSource? hello = null;
        Task pending;
        int session = 0;
        string[] languages = [];
        lock (_gate)
        {
            if (_languages.TryGetValue(connectionKey, out var set)) languages = set;
            if (!_greeted.TryGetValue(connectionKey, out pending!))
            {
                hello = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _greeted.Add(connectionKey, pending = hello.Task);
                session = ++_sessions;
            }
        }
        if (hello is null)
        {
            await pending.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        try
        {
            // Not cancelled by this caller: other requests on the connection wait for the same hello.
            var reply = await RequestAsync(RaxJson.Write(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("kind", "hello");
                writer.WriteNumber("protocol", global::RunicArtifex.Application.Views.Generated.BridgeProtocol.Version);
                writer.WriteString("session", $"{connectionKey}-session{session}");
                writer.WriteStartObject("client");
                writer.WriteString("name", "RunicArtifex.Application.Testing");
                writer.WriteString("version", "1.0.0");
                writer.WriteEndObject();
                // Test presentations take view requests (RaxTestPresentation); a connection that registers none
                // receives none, so the feature changes nothing else. The drivers' region requests (SelectRegionAsync,
                // CloseRegionAsync) need region-collections/1, which adds a request kind only, and the request kinds of
                // query collections (RaxViewDriver.QueryRowsAsync) need query-collections/1; no feature changes a push.
                writer.WriteStartArray("features");
                writer.WriteStringValue("view-requests/1");
                writer.WriteStringValue("region-collections/1");
                writer.WriteStringValue("query-collections/1");
                // field-paths/1: RaxViewDriver.WritePath writes field paths below a member.
                writer.WriteStringValue("field-paths/1");
                if (FieldFlush is not null) writer.WriteStringValue("field-flush/1");
                // The host's Back and route path requests (NavigateBackAsync, OpenNavigationPathAsync). A window without a
                // path region pushes nothing for it.
                writer.WriteStringValue("navigation-path/1");
                // The window's appearance (WindowContentSession.Appearance, RaxWindowTestHost.AppearancePushes). A window
                // without one pushes nothing.
                writer.WriteStringValue("appearance/1");
                // client-languages/1: the languages SetLanguages gave the connection, none by default.
                writer.WriteStringValue("client-languages/1");
                // hosted-regions/1: a test page may declare hosted regions; a connection that declares none receives no push
                // of the feature.
                writer.WriteStringValue("hosted-regions/1");
                // hosted-region-loading/1: as a current page, a test page learns when a region's guest page connected and
                // when the host gave a region up.
                writer.WriteStringValue("hosted-region-loading/1");
                // open-ended-interactions/1: an interaction without a deadline arrives without expiresAt, as a current page
                // receives it.
                writer.WriteStringValue("open-ended-interactions/1");
                writer.WriteEndArray();
                writer.WriteStartArray("languages");
                foreach (var language in languages) writer.WriteStringValue(language);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }), connectionKey, clientKey, CancellationToken.None).ConfigureAwait(false);
            // A test may have sent the connection's hello itself.
            if (!reply.StartsWith("{\"ok\":true", StringComparison.Ordinal)
                && !reply.Contains("already completed a hello", StringComparison.Ordinal))
                throw new InvalidOperationException($"The window refused the test connection's hello: {reply}");
            hello.SetResult();
        }
        catch (Exception error)
        {
            lock (_gate)
                if (_greeted.TryGetValue(connectionKey, out var current) && ReferenceEquals(current, hello.Task))
                    _greeted.Remove(connectionKey);
            hello.SetException(error);
            // Observed: the waiting requests rethrow it.
            _ = hello.Task.Exception;
            throw;
        }
    }

    // Unparsed frames, so the drivers' log parses each route's frames only when that route takes them.
    internal (string Route, string Json)[] TakeFrames()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            var result = _publications.ToArray();
            _publications.Clear();
            return result;
        }
    }

    /// <summary>Stops serving the window and removes all recorded pushes and publications.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _handler = null;
            _connections.Clear();
            _messages.Clear();
            _publications.Clear();
        }
    }

    private void Record(RaxBridgeMessage message)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _messages.Add(message);
            // Broadcast states, frames and failures also reach the drivers' publication log.
            if (message.ConnectionKey is null && RaxViewPublication.HeaderOf(message.Json) is ("state" or "frame" or "failure", { } route))
            {
                _publications.Add((route, message.Json));
                _published.TrySetResult();
                _published = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            _messaged.TrySetResult();
            _messaged = new(TaskCreationOptions.RunContinuationsAsynchronously);
            // The window pushes while it holds its own locks: listeners, which may answer with a request, run later.
            if (message.ConnectionKey is not null && _pushListeners.Count > 0)
            {
                Action<RaxBridgeMessage>[] listeners = [.. _pushListeners];
                // In push order, one at a time.
                _listened = _listened.ContinueWith(_ => { foreach (var listener in listeners) listener(message); },
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private sealed class ServeLease(InMemoryBridgeTransport owner, IBridgeRequestHandler handler) : IDisposable
    {
        private InMemoryBridgeTransport? _owner = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is not { } transport) return;
            lock (transport._gate)
                if (ReferenceEquals(transport._handler, handler)) transport._handler = null;
        }
    }
}
