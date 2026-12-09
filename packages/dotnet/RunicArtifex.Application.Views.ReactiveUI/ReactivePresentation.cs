// Shared by RunicArtifex.Application.Views.ReactiveUI and, compiled with SYSTEM_REACTIVE,
// RunicArtifex.Application.Views.ReactiveUI.Reactive.
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
#if SYSTEM_REACTIVE
using ReactiveUI.Binding.Reactive;
using ReactiveUI.Reactive;
#else
using ReactiveUI;
using ReactiveUI.Primitives;
#endif
using RunicArtifex.Application.Views;

#if SYSTEM_REACTIVE
namespace RunicArtifex.Application.Views.ReactiveUI.Reactive;
#else
namespace RunicArtifex.Application.Views.ReactiveUI;
#endif

/// <summary>
/// A logical Runic Artifex View with ReactiveUI's typed ViewModel and mount activation.
/// Each instance owns one activation lease, so a presentation-aware content
/// session can resolve several Views for the same ViewModel safely.
/// </summary>
public abstract class ReactiveRaxView<TViewModel> : RaxView<TViewModel>,
    IViewFor<TViewModel>, IRaxViewLifetime, IRaxWebMountLifetime where TViewModel : class
{
    private readonly ReactiveMount<TViewModel> _mount = new();

    /// <summary>The typed ViewModel; assigning it rebinds ReactiveUI activation.</summary>
    public override TViewModel? DataContext
    {
        get => base.DataContext;
        set
        {
            base.DataContext = value;
            _mount.Bind(value);
        }
    }

    /// <summary>The same as <see cref="DataContext"/>, as required by <see cref="IViewFor{T}"/>.</summary>
    public TViewModel? ViewModel { get => DataContext; set => DataContext = value; }
    object? IViewFor.ViewModel
    {
        get => ViewModel;
        set => ViewModel = value is null ? null : value as TViewModel
            ?? throw new ArgumentException($"Expected {typeof(TViewModel).FullName}.", nameof(value));
    }

    // The framework callbacks always do the activation work, so an override of a hook below cannot leave a
    // ViewModel activated by forgetting to call the base method.
    void IRaxViewLifetime.OnAttached() => OnAttached();

    void IRaxViewLifetime.OnDetached()
    {
        _mount.Unmount();
        OnDetached();
    }

    void IRaxWebMountLifetime.OnWebMounted()
    {
        _mount.Mount();
        OnWebMounted();
    }

    void IRaxWebMountLifetime.OnWebUnmounted()
    {
        _mount.Unmount();
        OnWebUnmounted();
    }

    /// <summary>
    /// Called when the View starts being presented, before its web component mounts. It runs in the window's model
    /// turn. The default does nothing; an override does not need to call it.
    /// </summary>
    protected virtual void OnAttached() { }

    /// <summary>
    /// Called when the View stops being presented, after the ViewModel was deactivated. It runs in the window's model
    /// turn. The default does nothing; an override does not need to call it.
    /// </summary>
    protected virtual void OnDetached() { }

    /// <summary>
    /// Called after the web component mounted and an <see cref="IActivatableViewModel"/> was activated. The default does
    /// nothing; an override does not need to call it.
    /// </summary>
    protected virtual void OnWebMounted() { }

    /// <summary>
    /// Called after the web component unmounted and the ViewModel was deactivated. The default does nothing; an override
    /// does not need to call it.
    /// </summary>
    protected virtual void OnWebUnmounted() { }
}

internal sealed class ReactiveMount<TViewModel> where TViewModel : class
{
    private TViewModel? _viewModel;
    private IDisposable? _activation;
    private bool _mounted;

    public void Bind(TViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel)) return;
        _activation?.Dispose();
        _activation = null;
        _viewModel = viewModel;
        if (_mounted) Activate();
    }

    public void Mount()
    {
        if (_mounted) return;
        // A failed activation leaves the View unmounted, so a later mount can
        // retry instead of being ignored.
        Activate();
        _mounted = true;
    }

    public void Unmount()
    {
        if (!_mounted) return;
        _mounted = false;
        _activation?.Dispose();
        _activation = null;
    }

    private void Activate()
    {
        if (_viewModel is IActivatableViewModel activatable)
            _activation = activatable.Activator.Activate();
    }
}

/// <summary>Adapts ReactiveUI's AOT-safe typed view lookup to Runic Artifex presentation.</summary>
public sealed class ReactiveRaxViewLocator(IViewLocator locator) : IRaxViewLocator
{
    /// <inheritdoc />
    public TView Locate<TView, TViewModel>()
        where TView : class, IRaxView
        where TViewModel : class => Locate<TView, TViewModel>(null);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">No matching view is registered.</exception>
    public TView Locate<TView, TViewModel>(string? contract)
        where TView : class, IRaxView
        where TViewModel : class =>
        locator.ResolveView<TViewModel>(contract) as TView
        ?? throw new InvalidOperationException($"No {typeof(TView).Name} is registered for {typeof(TViewModel).Name} with contract '{contract ?? "default"}'.");
}
