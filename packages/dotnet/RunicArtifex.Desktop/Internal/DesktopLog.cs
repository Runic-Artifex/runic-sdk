using Microsoft.Extensions.Logging;

namespace RunicArtifex.Desktop.Internal;

internal static partial class DesktopLog
{
    internal const string Category = "RunicArtifex.Desktop";

    internal static string ErrorType(Exception error) => error.GetType().FullName ?? error.GetType().Name;

    [LoggerMessage(EventId = 3000, EventName = "WindowCloseCancellationCallbackFailed", Level = LogLevel.Error,
        Message = "A window close cancellation callback failed with {ErrorType}.")]
    internal static partial void CloseCancellationCallbackFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3001, EventName = "WindowCloseConfirmationFailed", Level = LogLevel.Error,
        Message = "Window close confirmation failed with {ErrorType}; the window was kept open.")]
    internal static partial void CloseConfirmationFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3002, EventName = "DesktopConfigurationInvalid", Level = LogLevel.Error,
        Message = "Desktop configuration check {Code} failed for {Option}: {DiagnosticMessage} {Remediation}")]
    internal static partial void ConfigurationInvalid(
        ILogger logger, string code, string option, string diagnosticMessage, string remediation);

    [LoggerMessage(EventId = 3003, EventName = "DesktopConfigurationLimited", Level = LogLevel.Warning,
        Message = "Desktop configuration check {Code} reported {Option}: {DiagnosticMessage} {Remediation}")]
    internal static partial void ConfigurationLimited(
        ILogger logger, string code, string option, string diagnosticMessage, string remediation);

    [LoggerMessage(EventId = 3004, EventName = "BrowserLaunchStalled", Level = LogLevel.Warning,
        Message = "The browser was still running but had requested nothing after {TimeoutSeconds} seconds on launch attempt {Attempt} of {Attempts}; relaunching it.")]
    internal static partial void BrowserLaunchStalled(ILogger logger, int attempt, int attempts, double timeoutSeconds);

    [LoggerMessage(EventId = 3005, EventName = "BridgeHandshakeExpired", Level = LogLevel.Warning,
        Message = "Bridge WebSocket {ConnectionId} sent no token check in {SilentSeconds} seconds and was closed ({Reason}); the page reconnects.")]
    internal static partial void BridgeHandshakeExpired(ILogger logger, ulong connectionId, double silentSeconds, string reason);

    [LoggerMessage(EventId = 3006, EventName = "DesktopShutdownRequested", Level = LogLevel.Information,
        Message = "{Reason} received; closing Desktop windows. Send it again to terminate immediately.")]
    internal static partial void ShutdownRequested(ILogger logger, string reason);

    [LoggerMessage(EventId = 3007, EventName = "DesktopShutdownFailed", Level = LogLevel.Error,
        Message = "Closing Desktop windows for shutdown failed with {ErrorType}.")]
    internal static partial void ShutdownFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3008, EventName = "BrowserProfileNotDeleted", Level = LogLevel.Warning,
        Message = "A generated browser profile could not be deleted; it remains in the temporary folder.")]
    internal static partial void BrowserProfileNotDeleted(ILogger logger);

    [LoggerMessage(EventId = 3009, EventName = "DesktopDiagnosticSinkFailed", Level = LogLevel.Warning,
        Message = "The diagnostic sink failed for {Code} with {ErrorType}.")]
    internal static partial void DiagnosticSinkFailed(ILogger logger, Exception exception, string code, string errorType);

    [LoggerMessage(EventId = 3010, EventName = "EmbeddedWindowDiagnostic",
        Message = "The embedded window reported {Code}: {DiagnosticMessage} {Remediation}")]
    internal static partial void EmbeddedWindowDiagnostic(
        ILogger logger, LogLevel level, string code, string diagnosticMessage, string remediation);

    [LoggerMessage(EventId = 3011, EventName = "WindowStateHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopWindow.StateChanged handler failed with {ErrorType}.")]
    internal static partial void WindowStateHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3012, EventName = "FileDropHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopWindow.FilesDropped handler failed with {ErrorType}.")]
    internal static partial void FileDropHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3013, EventName = "WindowClosedHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopWindow.Closed handler failed with {ErrorType}.")]
    internal static partial void WindowClosedHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3014, EventName = "MenuCommandFailed", Level = LogLevel.Error,
        Message = "The menu command target's {Member} failed for {CommandId} with {ErrorType}.")]
    internal static partial void MenuCommandFailed(ILogger logger, Exception exception, string member, string commandId, string errorType);

    // The Linux global menu: a window's bar moved into the desktop's global menu or back into the window, or the
    // global menu is out of reach of a Flatpak sandbox (old and new placement are then the same).
    [LoggerMessage(EventId = 3015, EventName = "MenuBarPlacementChanged", Level = LogLevel.Information,
        Message = "The window's menu bar placement changed from {OldPlacement} to {NewPlacement}: {Reason}")]
    internal static partial void MenuBarPlacementChanged(ILogger logger, DesktopMenuBarPlacement oldPlacement, DesktopMenuBarPlacement newPlacement, string reason);

    [LoggerMessage(EventId = 3016, EventName = "GlobalMenuFailed", Level = LogLevel.Warning,
        Message = "The window's menu bar could not go into the desktop's global menu and stays in the window: {DiagnosticMessage}")]
    internal static partial void GlobalMenuFailed(ILogger logger, string diagnosticMessage);

    [LoggerMessage(EventId = 3017, EventName = "MenuBarPlacementHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopWindow.MenuBarPlacementChanged handler failed with {ErrorType}.")]
    internal static partial void MenuBarPlacementHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3018, EventName = "DesktopQuitRequested", Level = LogLevel.Information,
        Message = "{Reason} quits the application; closing Desktop windows.")]
    internal static partial void QuitRequested(ILogger logger, string reason);

    [LoggerMessage(EventId = 3019, EventName = "DesktopQuitConfirmationFailed", Level = LogLevel.Error,
        Message = "DesktopHostOptions.ConfirmQuitAsync failed with {ErrorType}; the application keeps running.")]
    internal static partial void QuitConfirmationFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3020, EventName = "DesktopReopenHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopHost.ReopenRequested handler failed with {ErrorType}.")]
    internal static partial void ReopenHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3021, EventName = "EmbeddedConnectionDeadlineExtended", Level = LogLevel.Warning,
        Message = "The embedded WebView had requested nothing after {TimeoutSeconds} seconds but was still making progress ({Progress}); waiting up to {LimitSeconds} seconds for it.")]
    internal static partial void ConnectionDeadlineExtended(ILogger logger, double timeoutSeconds, string progress, double limitSeconds);

    [LoggerMessage(EventId = 3022, EventName = "WindowCloseDrainFailed", Level = LogLevel.Error,
        Message = "A window's close drain (DesktopWindowOptions.CloseDrainAsync) failed with {ErrorType}; the window closes.")]
    internal static partial void CloseDrainFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3023, EventName = "DesktopShutdownDraining", Level = LogLevel.Information,
        Message = "Waiting up to {LimitSeconds} seconds for {Count} Desktop windows to drain before the shutdown closes them.")]
    internal static partial void ShutdownDraining(ILogger logger, int count, double limitSeconds);

    [LoggerMessage(EventId = 3041, EventName = "SidePanelClosedHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopSidePanel.Closed handler failed with {ErrorType}.")]
    internal static partial void SidePanelClosedHandlerFailed(ILogger logger, Exception exception, string errorType);

    [LoggerMessage(EventId = 3040, EventName = "WindowActivityHandlerFailed", Level = LogLevel.Error,
        Message = "A DesktopWindow.ActivityChanged handler failed with {ErrorType}.")]
    internal static partial void WindowActivityHandlerFailed(ILogger logger, Exception exception, string errorType);

    internal static void Diagnostic(ILogger logger, DesktopDiagnostic diagnostic)
    {
        var option = diagnostic.Option ?? "the presentation";
        var remediation = diagnostic.Remediation ?? string.Empty;
        if (diagnostic.Severity == DesktopDiagnosticSeverity.Error)
            ConfigurationInvalid(logger, diagnostic.Code, option, diagnostic.Message, remediation);
        else if (diagnostic.Severity == DesktopDiagnosticSeverity.Information)
            ConfigurationFallbackOnly(logger, diagnostic.Code, option, diagnostic.Message);
        else
            ConfigurationLimited(logger, diagnostic.Code, option, diagnostic.Message, remediation);
    }

    // sdk#1455: an option only a declared fallback ignores; the preferred presentation applies it.
    [LoggerMessage(EventId = 3044, EventName = "DesktopConfigurationFallbackOnly", Level = LogLevel.Debug,
        Message = "Desktop configuration check {Code} noted {Option} for a fallback only: {DiagnosticMessage}")]
    internal static partial void ConfigurationFallbackOnly(ILogger logger, string code, string option, string diagnosticMessage);

    [LoggerMessage(EventId = 3045, EventName = "DesktopPresentationFallbackOpened", Level = LogLevel.Warning,
        Message = "The window opened in {Fallback} instead of {Preferred}; {NotApplied}.")]
    internal static partial void FallbackOpened(ILogger logger, string fallback, string preferred, string notApplied);

    // sdk#1480: the browser is stopped best effort; the window still closes and deletes its profile.
    [LoggerMessage(EventId = 3046, EventName = "BrowserProcessKillFailed", Level = LogLevel.Debug,
        Message = "Stopping the browser's processes failed with {ErrorType} ({Reason}); the window closes regardless.")]
    internal static partial void BrowserProcessKillFailed(ILogger logger, string errorType, string reason);

    [LoggerMessage(EventId = 3042, EventName = "WebUiRemoteDebuggingUnavailable", Level = LogLevel.Warning,
        Message = "The browser's DevTools Protocol endpoint on 127.0.0.1:{Port} is not reported: {Reason}. Do not attach a debugger to that port.")]
    internal static partial void RemoteDebuggingUnavailable(ILogger logger, int port, string reason);

    [LoggerMessage(EventId = 3043, EventName = "WebUiRemoteDebuggingPortTaken", Level = LogLevel.Warning,
        Message = "Port {Port} for the browser's DevTools Protocol endpoint is taken on 127.0.0.1 or [::1]; the browser uses a free port instead.")]
    internal static partial void RemoteDebuggingPortTaken(ILogger logger, int port);
}
