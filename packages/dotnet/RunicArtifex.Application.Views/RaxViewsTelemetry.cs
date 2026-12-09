using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using Microsoft.Extensions.Logging;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Views;

/// <summary>Names of the Views runtime's <see cref="ActivitySource"/>, <see cref="Meter"/> and log category.</summary>
/// <remarks>
/// Subscribe with OpenTelemetry, for example <c>tracing.AddSource(RaxViewsTelemetry.ActivitySourceName)</c>
/// and <c>metrics.AddMeter(RaxViewsTelemetry.MeterName)</c>. The package README lists the spans,
/// instruments and log event IDs.
/// </remarks>
public static class RaxViewsTelemetry
{
    /// <summary>The name of the <see cref="ActivitySource"/> that traces Bridge calls and operations.</summary>
    public const string ActivitySourceName = "RunicArtifex.Application.Views";

    /// <summary>The name of the <see cref="Meter"/> that measures Bridge calls and snapshot delivery.</summary>
    public const string MeterName = "RunicArtifex.Application.Views";

    /// <summary>The category of the Views runtime's log entries.</summary>
    public const string LogCategory = "RunicArtifex.Application.Views";

    /// <summary>
    /// The category of the errors that pages report with <c>installErrorReporting()</c> of <c>@runic-artifex/views</c>
    /// (Views protocol 5 feature <c>client-errors/1</c>): event 1150 <c>PageError</c>, 1151 <c>PageErrorsSuppressed</c> and
    /// 1152 <c>WindowPageErrorsSuppressed</c>.
    /// </summary>
    /// <remarks>
    /// A separate category, so an application can route, filter or forward page errors, for example to a crash reporter,
    /// apart from the runtime's own entries. The reports come from the page and are untrusted: Runic Artifex caps their texts,
    /// removes control and bidirectional formatting characters and URL queries, starts every stack line with
    /// <c>"    | "</c>, and logs at most 10 per connection and 30 per window a minute. A page's text still reaches the
    /// log: a plain-text sink shows it as part of the entry, and a reader must not take it for the host's own output.
    /// </remarks>
    public const string PageLogCategory = "RunicArtifex.Application.Views.Page";
}

// Tags carry generated contract names and exception types only, never argument,
// state or exception message values. Route names of content presentations are
// per-instance ("content12"), so they are span tags but not metric dimensions.
internal static class BridgeTelemetry
{
    internal const string ModelTag = "rax.bridge.model";
    internal const string MemberTag = "rax.bridge.member";
    internal const string RouteTag = "rax.bridge.route";
    internal const string KindTag = "rax.bridge.kind";
    internal const string OutcomeTag = "rax.bridge.outcome";
    internal const string FrameTag = "rax.bridge.frame";
    internal const string ErrorTypeTag = "error.type";

    // 0.5 ms to 10 s: Bridge calls are interactive, but operations and slow
    // hosts can take seconds. Declared before the histograms that use it.
    private static readonly InstrumentAdvice<double> SecondsAdvice = new()
    {
        HistogramBucketBoundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10],
    };

    internal static readonly ActivitySource Source = new(RaxViewsTelemetry.ActivitySourceName, Version());
    internal static readonly Meter Meter = new(RaxViewsTelemetry.MeterName, Version());

    internal static readonly Counter<long> Calls = Meter.CreateCounter<long>(
        "rax.bridge.calls", "{call}", "Bridge commands, property writes and operations handled, by outcome.");
    internal static readonly Counter<long> Failures = Meter.CreateCounter<long>(
        "rax.bridge.failures", "{failure}", "Bridge calls, snapshot captures and deliveries and View mounts that failed.");
    internal static readonly Histogram<double> CallDuration = Meter.CreateHistogram<double>(
        "rax.bridge.call.duration", "s", "Duration of Bridge commands, property writes and operations.",
        advice: SecondsAdvice);
    internal static readonly Counter<long> SnapshotFrames = Meter.CreateCounter<long>(
        "rax.bridge.snapshot.frames", "{frame}", "State and collection delta frames delivered to a host.");
    internal static readonly Histogram<long> SnapshotSize = Meter.CreateHistogram<long>(
        "rax.bridge.snapshot.size", "By", "UTF-8 size of delivered state and delta frames.",
        advice: new InstrumentAdvice<long>
        {
            // 256 B to 4 MiB in powers of four.
            HistogramBucketBoundaries = [256, 1024, 4096, 16_384, 65_536, 262_144, 1_048_576, 4_194_304],
        });
    internal static readonly Histogram<double> DeliveryDuration = Meter.CreateHistogram<double>(
        "rax.bridge.snapshot.delivery.duration", "s", "Time a host took to accept one delivered frame.",
        advice: SecondsAdvice);
    internal static readonly Counter<long> RecoverySnapshots = Meter.CreateCounter<long>(
        "rax.bridge.snapshot.recoveries", "{snapshot}", "Full states sent because a slow host fell behind its delta frames.");
    // Observed rather than added, so a listener that subscribes late reads the
    // current depth instead of the changes after it subscribed.
    private static long _queuedFrames;
    internal static readonly ObservableUpDownCounter<long> DeliveryQueueDepth = Meter.CreateObservableUpDownCounter(
        "rax.bridge.snapshot.queue.depth", static () => Interlocked.Read(ref _queuedFrames), "{frame}",
        "Frames waiting in snapshot delivery queues.");

    internal static void AddQueuedFrames(long change) => Interlocked.Add(ref _queuedFrames, change);

    internal static string ErrorType(Exception error) => error.GetType().FullName ?? error.GetType().Name;

    internal static void RecordFailure(string kind, string? model, string? member, Exception error)
    {
        if (!Failures.Enabled) return;
        Failures.Add(1, new(KindTag, kind), new(ModelTag, model), new(MemberTag, member), new(ErrorTypeTag, ErrorType(error)));
    }

    internal static void RecordFrame(string model, string frame, string payload, long startedTimestamp) =>
        RecordFrame(model, frame, Encoding.UTF8.GetByteCount(payload), startedTimestamp);

    internal static void RecordFrame(string model, string frame, int byteCount, long startedTimestamp)
    {
        var frameTag = new KeyValuePair<string, object?>(FrameTag, frame);
        var modelTag = new KeyValuePair<string, object?>(ModelTag, model);
        if (SnapshotFrames.Enabled) SnapshotFrames.Add(1, modelTag, frameTag);
        if (SnapshotSize.Enabled) SnapshotSize.Record(byteCount, modelTag, frameTag);
        if (DeliveryDuration.Enabled && startedTimestamp != 0)
            DeliveryDuration.Record(Stopwatch.GetElapsedTime(startedTimestamp).TotalSeconds, modelTag, frameTag);
    }

    internal static long Timestamp() =>
        DeliveryDuration.Enabled || CallDuration.Enabled ? Stopwatch.GetTimestamp() : 0;

    private static string? Version() =>
        typeof(BridgeTelemetry).Assembly.GetName().Version?.ToString();
}

internal static class BridgeCallKind
{
    internal const string Command = "command";
    internal const string Set = "set";
    internal const string Write = "write";
    internal const string OperationStart = "operation.start";
    internal const string Operation = "operation";
}

internal static class BridgeCallOutcome
{
    internal const string Ok = "ok";
    internal const string Rejected = "rejected";
    internal const string Cancelled = "cancelled";
    internal const string Failed = "failed";
    internal const string Released = "released";
    internal const string Unavailable = "unavailable";
    internal const string Capacity = "capacity";
    internal const string Duplicate = "duplicate";
    internal const string Expired = "expired";
    internal const string DeliveryFailed = "delivery_failed";
    // A scoped command whose presentation was renewed (presentation-epoch/1): nothing ran.
    internal const string Superseded = "superseded";
    // A declared failure: an expected outcome, so the span status stays Unset,
    // it has no error.type and rax.bridge.failures does not count it.
    internal const string DomainFailed = "domain_failed";

    // An operation admission names why it did not start; only Accepted is ok.
    internal static string Of(BridgeOperationAdmissionKind kind, string? reason) => kind switch
    {
        BridgeOperationAdmissionKind.Accepted => Ok,
        BridgeOperationAdmissionKind.Duplicate => Duplicate,
        BridgeOperationAdmissionKind.Expired => Expired,
        _ => reason switch
        {
            "unavailable" => Unavailable,
            "capacity" or "stream-capacity" => Capacity,
            _ => Rejected,
        },
    };
}

// One traced and measured Bridge call. Start before the work and Complete it
// once; a mutable local, so a second Complete is ignored. The first call of a
// request that carries a trace context or asks for handler timing
// (BridgeRequestTrace) takes the page's span as its parent and records its
// duration for the reply.
internal struct BridgeCall
{
    private readonly string _kind;
    private readonly string _model;
    private readonly string _member;
    private readonly Activity? _activity;
    private readonly long _started;
    private readonly BridgeRequestTrace? _request;
    private readonly long _handlerStarted;
    private bool _completed;

    private BridgeCall(string kind, string model, string member, Activity? activity, long started,
        BridgeRequestTrace? request, long handlerStarted)
    {
        _kind = kind;
        _model = model;
        _member = member;
        _activity = activity;
        _started = started;
        _request = request;
        _handlerStarted = handlerStarted;
        _completed = false;
    }

    internal static BridgeCall Start(string kind, string model, string route, string member)
    {
        var request = BridgeRequestTrace.Claim();
        Activity? activity = null;
        if (BridgeTelemetry.Source.HasListeners())
        {
            // The page's span is remote, so this span is the server side of the page's call.
            activity = request is { HasParent: true }
                ? BridgeTelemetry.Source.StartActivity("rax.bridge." + kind, ActivityKind.Server, request.Parent)
                : BridgeTelemetry.Source.StartActivity("rax.bridge." + kind);
        }
        if (activity is not null)
        {
            activity.DisplayName = $"{kind} {model}.{member}";
            if (activity.IsAllDataRequested)
            {
                activity.SetTag(BridgeTelemetry.KindTag, kind);
                activity.SetTag(BridgeTelemetry.ModelTag, model);
                activity.SetTag(BridgeTelemetry.RouteTag, route);
                activity.SetTag(BridgeTelemetry.MemberTag, member);
            }
        }
        var started = BridgeTelemetry.Calls.Enabled || BridgeTelemetry.CallDuration.Enabled ? Stopwatch.GetTimestamp() : 0;
        var handlerStarted = request is { Timing: true } ? (started != 0 ? started : Stopwatch.GetTimestamp()) : 0;
        return new(kind, model, member, activity, started, request?.Timing == true ? request : null, handlerStarted);
    }

    internal void Complete(string outcome, Exception? error = null)
    {
        if (_kind is null || _completed) return;
        _completed = true;
        // handler-timing/1 (Development only): the reply names the handler and how long it took.
        _request?.RecordHandler($"{_model}.{_member}", Stopwatch.GetElapsedTime(_handlerStarted).TotalMilliseconds);
        if (_activity is not null)
        {
            _activity.SetTag(BridgeTelemetry.OutcomeTag, outcome);
            if (error is not null)
            {
                _activity.SetTag(BridgeTelemetry.ErrorTypeTag, BridgeTelemetry.ErrorType(error));
                _activity.SetStatus(ActivityStatusCode.Error);
            }
            _activity.Dispose();
        }
        if (error is not null) BridgeTelemetry.RecordFailure(_kind, _model, _member, error);
        if (_started == 0) return;
        var tags = new TagList
        {
            { BridgeTelemetry.KindTag, _kind },
            { BridgeTelemetry.ModelTag, _model },
            { BridgeTelemetry.MemberTag, _member },
            { BridgeTelemetry.OutcomeTag, outcome },
        };
        if (error is not null) tags.Add(BridgeTelemetry.ErrorTypeTag, BridgeTelemetry.ErrorType(error));
        BridgeTelemetry.Calls.Add(1, tags);
        BridgeTelemetry.CallDuration.Record(Stopwatch.GetElapsedTime(_started).TotalSeconds, tags);
    }
}

// Event IDs are part of the documented diagnostics surface (README, Telemetry).
internal static partial class ViewsLog
{
    [LoggerMessage(EventId = 1000, EventName = "BridgeCommandFailed", Level = LogLevel.Error,
        Message = "Bridge command {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void CommandFailed(ILogger logger, Exception? exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1001, EventName = "BridgeSetterFailed", Level = LogLevel.Error,
        Message = "Bridge setter {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void SetterFailed(ILogger logger, Exception? exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1002, EventName = "BridgeFieldWriteFailed", Level = LogLevel.Error,
        Message = "Bridge checked field write {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void FieldWriteFailed(ILogger logger, Exception? exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1003, EventName = "BridgeOperationAdmissionFailed", Level = LogLevel.Error,
        Message = "Bridge operation {Model}.{Member} on route {Route} could not start: {ErrorType}.")]
    internal static partial void OperationAdmissionFailed(ILogger logger, Exception? exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1004, EventName = "BridgeOperationFailed", Level = LogLevel.Error,
        Message = "Bridge operation {Member} failed with {ErrorType}.")]
    internal static partial void OperationFailed(ILogger logger, Exception? exception, string member, string errorType);

    [LoggerMessage(EventId = 1005, EventName = "BridgeOperationCancellationCallbackFailed", Level = LogLevel.Warning,
        Message = "A Bridge operation cancellation callback failed with {ErrorType}.")]
    internal static partial void OperationCancellationCallbackFailed(ILogger logger, Exception? exception, string errorType);

    [LoggerMessage(EventId = 1006, EventName = "BridgeCommandDomainFailed", Level = LogLevel.Debug,
        Message = "Bridge command {Model}.{Member} on route {Route} failed with its declared failure {FailureType}.")]
    internal static partial void CommandDomainFailed(ILogger logger, Exception? exception, string model, string member, string route, string failureType);

    [LoggerMessage(EventId = 1007, EventName = "BridgeOperationDomainFailed", Level = LogLevel.Debug,
        Message = "Bridge operation {Member} failed with its declared failure {FailureType}.")]
    internal static partial void OperationDomainFailed(ILogger logger, Exception? exception, string member, string failureType);

    [LoggerMessage(EventId = 1008, EventName = "BridgeDomainFailureNotEncoded", Level = LogLevel.Error,
        Message = "Bridge member {Model}.{Member} on route {Route} threw a RaxFailureException with {FailureType} that was reported as failed: {Reason}.")]
    internal static partial void DomainFailureNotEncoded(ILogger logger, Exception? exception, string model, string member, string route,
        string failureType, string reason);

    [LoggerMessage(EventId = 1025, EventName = "BridgeCollectionChangedOutsideModelTurn", Level = LogLevel.Warning,
        Message = "{Model}.{Field} on route {Route} changed outside the window's model turn, so the change waited for a turn and can race the window. "
            + "Change the collection in a model turn: for DynamicData, ObserveOn the window's scheduler (ReactiveSchedulers.For) before Bind.")]
    internal static partial void CollectionChangedOutsideModelTurn(ILogger logger, string model, string field, string route);

    // query-collections/1 (1190-1199).
    [LoggerMessage(EventId = 1190, EventName = "BridgeQueryRowsFailed", Level = LogLevel.Error,
        Message = "Loading rows {Start} to {End} of query collection {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void QueryRowsFailed(ILogger logger, Exception exception, string model, string member, string route,
        int start, int end, string errorType);

    [LoggerMessage(EventId = 1191, EventName = "BridgeQueryIndexFailed", Level = LogLevel.Error,
        Message = "Finding a row of query collection {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void QueryIndexFailed(ILogger logger, Exception exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1192, EventName = "BridgeQuerySetFailed", Level = LogLevel.Error,
        Message = "Setting the query of query collection {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void QuerySetFailed(ILogger logger, Exception exception, string model, string member, string route, string errorType);

    [LoggerMessage(EventId = 1193, EventName = "QueryCollectionWithoutModelContext", Level = LogLevel.Warning,
        Message = "A query collection of {Row} rows raised a change outside any model context, on the thread its load completed on. "
            + "Present it through a generated Bridge, which binds the ViewModel's model context, or set RaxQueryCollectionOptions.ModelContext.")]
    internal static partial void QueryCollectionWithoutModelContext(ILogger logger, string row);

    [LoggerMessage(EventId = 1026, EventName = "WindowCloseUnacknowledged", Level = LogLevel.Debug,
        Message = "The window closed before {Pages} of its pages acknowledged the close.")]
    internal static partial void CloseUnacknowledged(ILogger logger, int pages);

    [LoggerMessage(EventId = 1120, EventName = "ViewRequestDropped", Level = LogLevel.Debug,
        Message = "The view request {Name} was dropped: {Reason}.")]
    internal static partial void ViewRequestDropped(ILogger logger, string name, string reason);

    [LoggerMessage(EventId = 1121, EventName = "ViewRequestKept", Level = LogLevel.Debug,
        Message = "The view request {Name} is kept for the next presentation that handles it.")]
    internal static partial void ViewRequestKept(ILogger logger, string name);

    [LoggerMessage(EventId = 1140, EventName = "FieldFlushUnanswered", Level = LogLevel.Debug,
        Message = "A departure was decided before {Pages} of the window's pages answered the field flush.")]
    internal static partial void FieldFlushUnanswered(ILogger logger, int pages);

    [LoggerMessage(EventId = 1230, EventName = "ConnectionHandlerFailed", Level = LogLevel.Error,
        Message = "A handler of IRaxConnections.{Event} threw {ErrorType}; the other handlers still ran.")]
    internal static partial void ConnectionHandlerFailed(ILogger logger, Exception? exception, string @event, string errorType);

    [LoggerMessage(EventId = 1240, EventName = "RenamedEnvironmentVariableSet", Level = LogLevel.Error,
        Message = "The environment variable {Variable} is set, but 0.25 renamed it to {NewName}, and the former name no longer applies; the application runs without it. Set {NewName} instead and remove {Variable} from the environment ({DiagnosticId}).")]
    internal static partial void RenamedEnvironmentVariableSet(ILogger logger, string variable, string newName, string diagnosticId);

    [LoggerMessage(EventId = 1231, EventName = "ConnectionStateDisposeFailed", Level = LogLevel.Error,
        Message = "Disposing the {ValueType} of a connection in a RaxConnectionState threw {ErrorType}; the other values were still disposed.")]
    internal static partial void ConnectionStateDisposeFailed(ILogger logger, Exception? exception, string valueType, string errorType);

    [LoggerMessage(EventId = 1010, EventName = "BridgeSnapshotCaptureFailed", Level = LogLevel.Error,
        Message = "Bridge snapshot capture for {Model} on route {Route} failed with {ErrorType}.")]
    internal static partial void SnapshotCaptureFailed(ILogger logger, Exception? exception, string model, string route, string errorType);

    [LoggerMessage(EventId = 1011, EventName = "BridgeSnapshotDeliveryFailed", Level = LogLevel.Error,
        Message = "Bridge snapshot delivery for {Model} on route {Route} failed with {ErrorType}.")]
    internal static partial void SnapshotDeliveryFailed(ILogger logger, Exception? exception, string model, string route, string errorType);

    [LoggerMessage(EventId = 1012, EventName = "BridgeCollectionKeysRejected", Level = LogLevel.Error,
        Message = "Bridge collection {Model}.{Field} on route {Route} has an invalid key {Key}; the route publishes no state until the keys are valid.")]
    internal static partial void CollectionKeysRejected(ILogger logger, Exception? exception, string model, string field, string key, string route);

    [LoggerMessage(EventId = 1013, EventName = "AcceptedWorkFailed", Level = LogLevel.Error,
        Message = "Accepted application work failed with {ErrorType}.")]
    internal static partial void AcceptedWorkFailed(ILogger logger, Exception? exception, string errorType);

    [LoggerMessage(EventId = 1014, EventName = "AcceptedWorkDomainFailed", Level = LogLevel.Debug,
        Message = "Accepted application work failed with its declared failure {FailureType}.")]
    internal static partial void AcceptedWorkDomainFailed(ILogger logger, Exception? exception, string failureType);

    // A RaxPathWatcher started without a failed callback works around a problem by polling or reading again.
    [LoggerMessage(EventId = 1015, EventName = "PathWatchProblem", Level = LogLevel.Warning,
        Message = "Path watcher: {Problem}")]
    internal static partial void PathWatchProblem(ILogger logger, Exception? exception, string problem);

    // A missing directory is a state the watcher expects, such as a state directory an application creates on its
    // first start: it polls and reports the directory once it appears (#312).
    [LoggerMessage(EventId = 1016, EventName = "PathWatchPolling", Level = LogLevel.Debug,
        Message = "Path watcher: {Problem}")]
    internal static partial void PathWatchPolling(ILogger logger, RaxPathWatchError problem);

    [LoggerMessage(EventId = 1017, EventName = "BridgeOperationRetired", Level = LogLevel.Debug,
        Message = "The navigation entry that started Bridge operation {Member} on route {Route} retired; its retirement policy is {Policy}.")]
    internal static partial void OperationRetired(ILogger logger, string member, RaxOperationRetirement policy, string route);

    // Views protocol 5 dispatcher (BridgeDispatcher): logged once per connection.
    [LoggerMessage(EventId = 1018, EventName = "BridgeProtocolMismatch", Level = LogLevel.Warning,
        Message = "A page on connection {Connection} implements Views protocol {ClientProtocol}, and this host implements protocol {HostProtocol}; the page was refused. Use the Runic Artifex packages of one release and rebuild the frontend.")]
    internal static partial void ProtocolMismatch(ILogger logger, long clientProtocol, int hostProtocol, string connection);

    [LoggerMessage(EventId = 1019, EventName = "BridgeRequestBeforeHello", Level = LogLevel.Debug,
        Message = "A {Kind} request on connection {Connection} was answered no-hello: the connection had not completed a hello.")]
    internal static partial void RequestBeforeHello(ILogger logger, string kind, string connection);

    [LoggerMessage(EventId = 1022, EventName = "BridgeRequestFailed", Level = LogLevel.Error,
        Message = "A Bridge request failed with {ErrorType}.")]
    internal static partial void RequestFailed(ILogger logger, Exception? exception, string errorType);

    // #1459: a window presents a development-only ViewModel ([RaxDevelopmentOnly]) that this build left out. Once per
    // window and ViewModel; the exception's message says how to keep it.
    [LoggerMessage(EventId = 1027, EventName = "BridgeDevelopmentOnlyViewRemoved", Level = LogLevel.Error,
        Message = "{ViewModel} is development-only ([RaxDevelopmentOnly]), and this build left its View out (RaxDevelopmentOnlyViews), so the window cannot present it. Present it only when RaxDevelopmentOnly.IsSupported, or keep it with RaxDevelopmentOnlyViews=true or a Debug build.")]
    internal static partial void DevelopmentOnlyViewRemoved(ILogger logger, Exception exception, string viewModel);

    [LoggerMessage(EventId = 1023, EventName = "BridgeMailboxOverflowed", Level = LogLevel.Warning,
        Message = "The mailbox of connection {Connection} overflowed: {Dropped} older pushes were dropped. The page does not receive its targeted pushes.")]
    internal static partial void MailboxOverflowed(ILogger logger, string connection, int dropped);

    // BridgeReplyOrder: logged once per window.
    [LoggerMessage(EventId = 1024, EventName = "BridgeReplyWaitExceeded", Level = LogLevel.Warning,
        Message = "A reply on route {Route} waited {LimitSeconds} s for the window's pushes and was sent before them; routes with pushes still to deliver: {Pending}. The page did not take pushes, or code blocked a route's delivery. Logged once per window.")]
    internal static partial void ReplyWaitExceeded(ILogger logger, string route, double limitSeconds, string pending);

    [LoggerMessage(EventId = 1020, EventName = "ViewMountFailed", Level = LogLevel.Error,
        Message = "Runic Artifex View mount on route {Route} failed with {ErrorType}.")]
    internal static partial void MountFailed(ILogger logger, Exception? exception, string route, string errorType);

    [LoggerMessage(EventId = 1021, EventName = "ViewRemountFailed", Level = LogLevel.Error,
        Message = "Runic Artifex View remount on route {Route} failed with {ErrorType}.")]
    internal static partial void RemountFailed(ILogger logger, Exception? exception, string route, string errorType);

    // A window session's own model context failed to shut down in the background.
    // RunicArtifex.Navigation logs the same event for RaxModelContext and the registry.
    [LoggerMessage(EventId = 1033, EventName = "ModelContextReleaseFailed", Level = LogLevel.Error,
        Message = "Releasing a model context failed with {ErrorType}.")]
    internal static partial void ModelContextReleaseFailed(ILogger logger, Exception? exception, string errorType);

    // OpenWindowAsync or ValidateWindow found a missing registration, on any host.
    [LoggerMessage(EventId = 1050, EventName = "WindowRegistrationMissing", Level = LogLevel.Error,
        Message = "Window check {Code} failed: {DiagnosticMessage} {Remediation}")]
    internal static partial void WindowRegistrationMissing(ILogger logger, string code, string diagnosticMessage, string remediation);

    // IRaxWindowService releases each Window it opened once it closes; nothing awaits that release.
    [LoggerMessage(EventId = 1051, EventName = "WindowReleaseFailed", Level = LogLevel.Error,
        Message = "Releasing the closed Window {Window} failed with {ErrorType}.")]
    internal static partial void WindowReleaseFailed(ILogger logger, Exception? exception, string window, string errorType);
    // RaxWindow.CanCloseAsync threw for a close the user started, on any host that can keep its window open.
    [LoggerMessage(EventId = 1052, EventName = "WindowCloseGuardFailed", Level = LogLevel.Error,
        Message = "The close guard of {Window} failed with {ErrorType}; the window stays open.")]
    internal static partial void WindowCloseGuardFailed(ILogger logger, Exception? exception, string window, string errorType);

    // IRaxFileDropTarget.OnFilesDroppedAsync threw for a drop onto a native presentation.
    [LoggerMessage(EventId = 1054, EventName = "WindowFileDropFailed", Level = LogLevel.Error,
        Message = "{ViewModel} failed with {ErrorType} to handle {FileCount} dropped files.")]
    internal static partial void WindowFileDropFailed(ILogger logger, Exception? exception, string viewModel, int fileCount, string errorType);

    // A Window with GuardClose opened on a presentation that cannot keep its window open.
    [LoggerMessage(EventId = 1053, EventName = "WindowCloseGuardUnavailable", Level = LogLevel.Warning,
        Message = "{Window} guards its close, but {Presentation} cannot keep its window open, so a user close does not ask CanCloseAsync.")]
    internal static partial void WindowCloseGuardUnavailable(ILogger logger, string window, string presentation);

    // A Window with a close drain (RaxWindowOptions.CloseDrain) opened on a presentation that cannot keep its window open.
    [LoggerMessage(EventId = 1055, EventName = "WindowCloseDrainUnavailable", Level = LogLevel.Warning,
        Message = "{Window} drains its close, but {Presentation} cannot keep its window open, so the window closes at once and the work drains without it.")]
    internal static partial void WindowCloseDrainUnavailable(ILogger logger, string window, string presentation);

    // region-collections/1: SelectAsync or RemoveAsync of a region collection threw for a page's region request.
    [LoggerMessage(EventId = 1210, EventName = "BridgeRegionRequestFailed", Level = LogLevel.Error,
        Message = "A region request of {Model}.{Member} on route {Route} failed with {ErrorType}.")]
    internal static partial void RegionRequestFailed(ILogger logger, Exception exception, string model, string member, string route, string errorType);

    // region-collections/1: a page's region request named a key that the collection no longer has, such as a tab that
    // closed before the request arrived. The request is rejected with unresolved-key.
    [LoggerMessage(EventId = 1211, EventName = "BridgeRegionRequestUnresolved", Level = LogLevel.Debug,
        Message = "A region request of {Model}.{Member} on route {Route} named the key {Key}, which no region of the collection has.")]
    internal static partial void RegionRequestUnresolved(ILogger logger, string model, string member, string route, string key);

    // Hot Reload applied an edit that changed a generated Bridge contract. The message is the IDE line that
    // RaxViewsHotReload also writes to standard error.
    [LoggerMessage(EventId = 1100, EventName = "HotReloadRestartRequired", Level = LogLevel.Error,
        Message = "RAX_IDE_CONTRACT_RESTART_REQUIRED|{Mismatch}")]
    internal static partial void HotReloadRestartRequired(ILogger logger, string mismatch);

    [LoggerMessage(EventId = 1101, EventName = "HotReloadRestartNotificationFailed", Level = LogLevel.Warning,
        Message = "A RaxViewsHotReload.RestartRequired handler failed with {ErrorType}.")]
    internal static partial void HotReloadRestartNotificationFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 1102, EventName = "HotReloadRefreshFailed", Level = LogLevel.Warning,
        Message = "Refreshing {Model} after a Hot Reload update failed with {ErrorType}.")]
    internal static partial void HotReloadRefreshFailed(ILogger logger, Exception exception, string model, string errorType);

    [LoggerMessage(EventId = 1130, EventName = "WindowPresentationHandlerFailed", Level = LogLevel.Error,
        Message = "An IRaxWindowPresentation.{Handler} handler failed with {ErrorType}.")]
    internal static partial void WindowPresentationHandlerFailed(ILogger logger, Exception exception, string handler, string errorType);

    // client-errors/1, in the category RaxViewsTelemetry.PageLogCategory. Every value comes from the page, capped and
    // without control or bidirectional formatting characters (BridgeClientErrors); the stack keeps its line breaks,
    // each line starting with "    | ", and comes last.
    [LoggerMessage(EventId = 1150, EventName = "PageError", Level = LogLevel.Error,
        Message = "The page at {PageUrl} reported an {Source}: {ErrorName}: {ErrorMessage} (route {Route}, {Dropped} more not reported, client {Client})\n{ErrorStack}")]
    internal static partial void PageError(ILogger logger, string source, string errorName, string errorMessage, string pageUrl,
        string route, long dropped, string client, string errorStack);

    [LoggerMessage(EventId = 1151, EventName = "PageErrorsSuppressed", Level = LogLevel.Warning,
        Message = "A page reports more than {Limit} errors a minute; further reports this minute are counted, and the count is logged with the next report.")]
    internal static partial void PageErrorsSuppressed(ILogger logger, int limit);

    [LoggerMessage(EventId = 1152, EventName = "WindowPageErrorsSuppressed", Level = LogLevel.Warning,
        Message = "A window's pages report more than {Limit} errors a minute across their connections; further reports this minute are counted, and the count is logged with the next report.")]
    internal static partial void WindowPageErrorsSuppressed(ILogger logger, int limit);

    // translation-text/1: the application set the window's locale, which its pages follow (null: they keep their own).
    [LoggerMessage(EventId = 1170, EventName = "WindowLocaleChanged", Level = LogLevel.Debug,
        Message = "The window's locale is now {Locale}.")]
    internal static partial void WindowLocaleChanged(ILogger logger, string? locale);

    // translation-text/1: a validation message's text reference is larger than an error carries; the error shows its
    // message.
    [LoggerMessage(EventId = 1171, EventName = "ValidationTextTooLarge", Level = LogLevel.Warning,
        Message = "The text reference {Key} of a validation message has {Bytes} bytes, more than the {Limit} an error carries, so the page shows the message.")]
    internal static partial void ValidationTextTooLarge(ILogger logger, string key, int bytes, int limit);

    // translation-text/1: RaxValidationOptions.TextFor threw for a validation attribute's message; the error shows
    // its message.
    [LoggerMessage(EventId = 1176, EventName = "ValidationTextForFailed", Level = LogLevel.Warning,
        Message = "RaxValidationOptions.TextFor failed for the {Attribute} of {Model}.{Member}, so the page shows its message.")]
    internal static partial void ValidationTextForFailed(ILogger logger, string model, string member, string attribute, Exception exception);

    // translation-text/1: the validation attributes of a member could not be read or evaluated, such as an attribute
    // whose constructor or IsValid throws; its errors show their messages. Logged once per member.
    [LoggerMessage(EventId = 1177, EventName = "ValidationAttributesFailed", Level = LogLevel.Warning,
        Message = "The validation attributes of {Model}.{Member} could not be evaluated for RaxValidationOptions.TextFor, so its errors show their messages.")]
    internal static partial void ValidationAttributesFailed(ILogger logger, string model, string member, Exception exception);

    // RaxWindowOptions.Owner that the host cannot apply: the Window opens on its own.
    [LoggerMessage(EventId = 1180, EventName = "WindowOwnerIgnored", Level = LogLevel.Warning,
        Message = "The Window {Window} opens without its owner {Owner}: {Reason}.")]
    internal static partial void WindowOwnerIgnored(ILogger logger, string window, string owner, string reason);

    [LoggerMessage(EventId = 1181, EventName = "WindowsChangedHandlerFailed", Level = LogLevel.Error,
        Message = "An IRaxWindowService.WindowsChanged handler failed with {ErrorType}.")]
    internal static partial void WindowsChangedHandlerFailed(ILogger logger, Exception exception, string errorType);
}

// Without an ILoggerFactory the runtime keeps its earlier System.Diagnostics.Trace
// output, so a failure stays visible to a debugger or trace listener. RunicArtifex.Navigation's
// logger does the writing, so an application compiles one Log<TState> for both packages.
internal static class TraceFallbackLogger
{
    internal static readonly ILogger Instance = RunicArtifex.Navigation.TraceFallbackLogger.Instance;
}
