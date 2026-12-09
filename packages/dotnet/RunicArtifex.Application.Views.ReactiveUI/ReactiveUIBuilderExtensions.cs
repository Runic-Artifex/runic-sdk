// Shared by RunicArtifex.Application.Views.ReactiveUI and, compiled with SYSTEM_REACTIVE,
// RunicArtifex.Application.Views.ReactiveUI.Reactive.
#if SYSTEM_REACTIVE
using ReactiveUI.Reactive.Builder;

namespace RunicArtifex.Application.Views.ReactiveUI.Reactive;
#else
using ReactiveUI.Builder;

namespace RunicArtifex.Application.Views.ReactiveUI;
#endif

/// <summary>Configures ReactiveUI's builder for Runic Artifex windows.</summary>
public static class ReactiveUIBuilderExtensions
{
    /// <summary>
    /// Makes ReactiveUI's main-thread scheduler the model-context scheduler that
    /// <see cref="ReactiveServiceCollectionExtensions.AddRaxReactiveModelContext"/> installs, as <c>WithAvalonia()</c>,
    /// <c>WithMaui()</c> and <c>WithWpf()</c> set their platform's scheduler. Use it when the application already
    /// builds ReactiveUI with <c>RxAppBuilder.CreateReactiveUIBuilder()</c>: <c>BuildApp()</c> then keeps Runic Artifex's
    /// scheduler instead of replacing it with ReactiveUI's default.
    /// </summary>
    /// <remarks>
    /// The builder applies the scheduler in <c>BuildApp()</c>, through <c>WithMainThreadScheduler</c>, so a later
    /// <c>WithMainThreadScheduler</c> call on the same builder replaces it. Still call
    /// <see cref="ReactiveServiceCollectionExtensions.AddRaxReactiveModelContext"/>, which registers the model context
    /// and its scheduler; both calls use the same scheduler.
    /// </remarks>
    /// <param name="builder">The ReactiveUI builder.</param>
    /// <returns>The builder, for chaining.</returns>
    public static IReactiveUIBuilder WithRaxModelContext(this IReactiveUIBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMainThreadScheduler(ReactiveSchedulers.BuilderScheduler());
    }
}
