namespace RunicArtifex.Desktop.Internal;

internal sealed record PresentationSecurityPolicy(
    bool RequireSessionCredential,
    bool AllowMissingOrigin,
    bool AllowMultipleClients,
    bool UseClientCookies,
    IReadOnlySet<string> AdditionalOrigins)
{
    internal static PresentationSecurityPolicy SafeDefault { get; } = new(
        RequireSessionCredential: true,
        AllowMissingOrigin: false,
        AllowMultipleClients: false,
        UseClientCookies: true,
        AdditionalOrigins: new HashSet<string>(StringComparer.Ordinal));

    internal bool AllowsOrigin(Uri surfaceUrl, string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return AllowMissingOrigin;
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var candidate) ||
            candidate.UserInfo.Length != 0 || candidate.PathAndQuery != "/" || candidate.Fragment.Length != 0)
        {
            return false;
        }

        var canonical = CanonicalOrigin(candidate);
        return canonical == CanonicalOrigin(surfaceUrl) || AdditionalOrigins.Contains(canonical);
    }

    internal bool AllowsAdditionalOrigin(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var candidate) &&
        (candidate.Scheme == Uri.UriSchemeHttp || candidate.Scheme == Uri.UriSchemeHttps) &&
        AdditionalOrigins.Contains(CanonicalOrigin(candidate));

    internal static bool IsSameOrigin(Uri origin, string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var candidate) &&
        Uri.Compare(origin, candidate, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;

    internal static string CanonicalOrigin(Uri origin)
    {
        if (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("Only HTTP and HTTPS origins are supported.", nameof(origin));
        }

        var effectivePort = origin.IsDefaultPort
            ? origin.Scheme == Uri.UriSchemeHttps ? 443 : 80
            : origin.Port;
        return $"{origin.Scheme.ToLowerInvariant()}://{origin.IdnHost.ToLowerInvariant()}:{effectivePort}";
    }
}

internal sealed record PresentationSurfaceRuntimeOptions(
    string? RootFolder,
    string? BrowserFolder,
    IWebUiEmbeddedHostFactory EmbeddedHostFactory,
    bool WaitForConnection,
    TimeSpan ConnectionTimeout,
    Action<DesktopDiagnostic>? DiagnosticSink,
    Microsoft.Extensions.Logging.ILogger? Logger = null,
    int BrowserLaunchAttempts = DesktopHostOptions.DefaultBrowserLaunchAttempts)
{
    // The host whose menu bar and application menu commands the surface's windows show and run.
    internal DesktopHost? MenuHost { get; init; }

    // DesktopSurfaceOptions.ContentSecurityPolicy: sent with the HTML of the surface's content.
    internal string? ContentSecurityPolicy { get; init; }

    // LinuxDesktopOptions.GlobalMenu: whether a Native bar may go into the desktop's global menu.
    internal bool GlobalMenu { get; init; } = true;

    // The clock of the connection deadline and the Bridge handshake; tests replace it.
    internal TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    // DesktopSurfaceOptions.ServedThrough: the loopback origin that serves the surface's pages to a browser, whose port
    // the page's Bridge connects to (WebUiWindow.GetBootstrapScript).
    internal Uri? ServedThrough { get; init; }
}
