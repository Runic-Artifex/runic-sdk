using RunicArtifex.Desktop;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Views.Desktop.Hosting;

// A guest's presentation request applied to its hosted window (host-protocol.md, Presentation), as a platform outcome.
// The requests a Window's presentation also makes go through the window's DesktopWindowPresentation, which presents
// with the host's activation rights; the others call the DesktopWindow and report what it throws as outcomes.
internal static class HostedPresentation
{
    private static readonly PlatformResult<PlatformUnit> Done = new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
    private static readonly PlatformResult<PlatformUnit> Closed = new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.OwnerClosed);
    private static readonly PlatformResult<PlatformUnit> Unsupported = new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable);

    internal static async Task<PlatformResult<PlatformUnit>> ApplyAsync(RaxHostedWindow hosted, RaxHostedPresentationRequest request,
        CancellationToken cancellationToken)
    {
        if (hosted.Adapter is not { } adapter || hosted.PresentationOrNull is not { } window) return Closed;
        try
        {
            return request.Kind switch
            {
                RaxHostedPresentationKind.Present => await adapter.PresentAsync(null, cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.Minimize => await adapter.MinimizeAsync(cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.SetVisible => await adapter.SetVisibleAsync(request.Value ?? true, cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.SetFullScreen => await adapter.SetFullScreenAsync(request.Value ?? false, cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.SetDocumentEdited => await adapter.SetDocumentEditedAsync(request.Value ?? false, cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.SetColorScheme => await adapter.SetColorSchemeAsync(request.ColorScheme ?? DesktopColorScheme.NoPreference, cancellationToken).ConfigureAwait(false),
                RaxHostedPresentationKind.ToggleMaximized => await RunAsync(window, () => window.ToggleMaximizedAsync(cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.Maximize => await RunAsync(window, () => window.MaximizeAsync(cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.Restore => await RunAsync(window, () => window.RestoreAsync(cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.SetPlacement when request.Placement is { } placement =>
                    await RunAsync(window, () => window.SetPlacementAsync(placement, cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.Resize when request is { Width: { } width and >= 1, Height: { } height and >= 1 } =>
                    await RunAsync(window, () => window.ResizeAsync(width, height, cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.Move when request is { X: { } x, Y: { } y } =>
                    await RunAsync(window, () => window.MoveAsync(x, y, cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.SetRepresentedFile =>
                    await RunAsync(window, () => window.SetRepresentedFileAsync(request.Path, cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.SetLayoutDirection =>
                    await RunAsync(window, () => window.SetLayoutDirectionAsync(request.LayoutDirection ?? DesktopLayoutDirection.Default, cancellationToken)).ConfigureAwait(false),
                RaxHostedPresentationKind.Announce when request.Text is { Length: > 0 } text =>
                    await RunAsync(window, () => window.AnnounceAsync(text, request.Priority ?? DesktopAnnouncementPriority.Polite, cancellationToken)).ConfigureAwait(false),
                // A policy's change that left out a member the kind needs.
                _ => new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.InvalidData),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return Closed; }
        catch (ArgumentException error)
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.InvalidData, new PlatformDiagnostic("RunicArtifex.Desktop", 0, error.Message));
        }
    }

    // DesktopWindow throws where a presentation reports results: a window closed meanwhile, a capability it lacks.
    internal static async Task<PlatformResult<PlatformUnit>> RunAsync(DesktopWindow window, Func<ValueTask> request)
    {
        if (!window.IsOpen) return Closed;
        try
        {
            await request().ConfigureAwait(false);
            return Done;
        }
        catch (ObjectDisposedException) { return Closed; }
        catch (DesktopException error) when (error.Code == "window-capability-unavailable") { return Unsupported; }
        // A placement with a position on Wayland (D064.11): nothing changed.
        catch (DesktopException error) when (error.Code == "window-position-unavailable") { return Unsupported; }
        catch (InvalidOperationException) when (!window.IsOpen) { return Closed; }
        catch (InvalidOperationException error)
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.Conflict, new PlatformDiagnostic("RunicArtifex.Desktop", 0, error.Message));
        }
        catch (NotSupportedException) { return Unsupported; }
        catch (DesktopException error)
        {
            return new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.Unknown, new PlatformDiagnostic("RunicArtifex.Desktop", 0, error.Code));
        }
    }
}
