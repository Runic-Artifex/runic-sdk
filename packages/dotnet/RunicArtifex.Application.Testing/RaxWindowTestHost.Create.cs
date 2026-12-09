using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing;

/// <summary>Creates a <see cref="RaxWindowTestHost{TViewModel}"/> from the application's services.</summary>
public static class RaxWindowTestHost
{
    /// <summary>
    /// Resolves the root ViewModel, its generated Bridge attachment, the View locator, the
    /// model context and the logger factory from <paramref name="services"/>, as the Desktop
    /// and CS-WebUI windows do, and creates a test host for them. By default the window uses
    /// a fake clock and sequential ids. Before it resolves the ViewModel it passes the logger factory to the
    /// registered MVVM adapters, as those windows do, so the ReactiveUI model-context scheduler's warnings reach the
    /// test's logs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="services"/> needs what the application's window scope has: the ViewModel itself (for example
    /// <c>services.AddScoped&lt;ShellViewModel&gt;()</c>) and its generated Bridge, which the application's generated
    /// <c>AddRaxViews()</c> registers. Build them with the application's own registration method, so the test runs the
    /// same composition. The View locator, model context (for example from <c>AddRaxReactiveModelContext()</c> or
    /// <c>AddRaxNavigation()</c>) and logger factory are used when registered.
    /// </para>
    /// <para>
    /// For a ViewModel the test builds by hand, pass it to
    /// <see cref="Create{TViewModel}(IServiceProvider, TViewModel, RaxWindowTestHostOptions?)"/> instead of registering it.
    /// </para>
    /// </remarks>
    /// <param name="services">
    /// The window's service scope, such as <c>scope.ServiceProvider</c> of a scope the test
    /// creates. The caller keeps ownership of the scope and the ViewModels it resolves.
    /// </param>
    /// <param name="options">
    /// The root route, clock and id source. A View locator, model context or logger factory
    /// set here is used instead of the registered one.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TViewModel"/> or its generated Bridge is not registered.
    /// </exception>
    public static RaxWindowTestHost<TViewModel> Create<TViewModel>(IServiceProvider services,
        RaxWindowTestHostOptions? options = null) where TViewModel : class
    {
        ArgumentNullException.ThrowIfNull(services);
        options ??= new RaxWindowTestHostOptions();
        var loggerFactory = options.LoggerFactory ?? services.GetService<ILoggerFactory>();
        // As the Desktop and CS-WebUI hosts do, before the ViewModel creates its commands.
        RaxWindowOpeningObservers.Notify(services, loggerFactory);
        var viewModel = services.GetService<TViewModel>()
            ?? throw new InvalidOperationException(
                $"{typeof(TViewModel).FullName} is not registered. Register it as the application does, for example " +
                $"with services.AddScoped<{typeof(TViewModel).Name}>(), or pass a ViewModel you built to " +
                "RaxWindowTestHost.Create(services, viewModel).");
        return Create(services, viewModel, options, loggerFactory);
    }

    /// <summary>
    /// Creates a test host for a ViewModel the test built, with its generated Bridge attachment, the View locator, the
    /// model context and the logger factory from <paramref name="services"/>, as
    /// <see cref="Create{TViewModel}(IServiceProvider, RaxWindowTestHostOptions?)"/> does. The ViewModel does not need
    /// to be registered.
    /// </summary>
    /// <remarks>
    /// <code>
    /// await using var services = new ServiceCollection().AddRaxViews().BuildServiceProvider();
    /// var shell = new ShellViewModel(new InMemoryNotes());
    /// using var host = RaxWindowTestHost.Create(services, shell);
    /// </code>
    /// The MVVM adapters receive the logger factory before this call returns, but after the test built the ViewModel,
    /// so a ReactiveUI command it created earlier does not report a scheduler that is not Runic Artifex's.
    /// </remarks>
    /// <param name="services">The services with the application's generated <c>AddRaxViews()</c> registrations.</param>
    /// <param name="viewModel">The root ViewModel; the caller keeps ownership.</param>
    /// <param name="options">The root route, clock and id source, as for the other overload.</param>
    /// <exception cref="InvalidOperationException">No generated Bridge is registered for <typeparamref name="TViewModel"/>.</exception>
    public static RaxWindowTestHost<TViewModel> Create<TViewModel>(IServiceProvider services, TViewModel viewModel,
        RaxWindowTestHostOptions? options = null) where TViewModel : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(viewModel);
        options ??= new RaxWindowTestHostOptions();
        var loggerFactory = options.LoggerFactory ?? services.GetService<ILoggerFactory>();
        RaxWindowOpeningObservers.Notify(services, loggerFactory);
        return Create(services, viewModel, options, loggerFactory);
    }

    /// <summary>
    /// Opens <typeparamref name="TWindow"/> headless, as a host opens it: in a new scope of <paramref name="services"/>,
    /// with its close guard, and with the application's <see cref="IRaxWindowService"/> bound to the test, so the
    /// Windows its ViewModels open, find, activate and open for a result are test Windows too.
    /// </summary>
    /// <remarks>
    /// <code>
    /// await using var services = new ServiceCollection().AddMyApplication().BuildServiceProvider();
    /// var editor = await RaxWindowTestHost.CreateWindowAsync&lt;EditorWindow&gt;(services);
    /// await editor.Root&lt;EditorViewModel&gt;().SetAsync(x =&gt; x.Text, "unsaved");
    /// Assert.False(await editor.RequestUserCloseAsync());   // CanCloseAsync kept it open
    /// </code>
    /// <para>
    /// <paramref name="services"/> is the application's root provider, built with its own registration method: the
    /// Windows' ViewModels, the generated <c>AddRaxViews()</c> and <c>AddRaxWindowService()</c>. Each Window opens
    /// in its own scope, which the test host releases when the Window is released. Every Window shares one clock (a
    /// <see cref="Microsoft.Extensions.Time.Testing.FakeTimeProvider"/> unless <paramref name="hostOptions"/> name another)
    /// and one id source. Each Window gets a <see cref="RaxTestWindowPresentation"/>, or the one its scope registers.
    /// </para>
    /// <para>
    /// Dispose the result to close and release every Window. <see cref="RaxTestWindow.OpenedWindows"/> lists the
    /// Windows opened after it and <see cref="RaxTestWindow.WaitForOpenedWindowAsync{TWindow}"/> waits for one.
    /// </para>
    /// </remarks>
    /// <param name="services">The application's root services.</param>
    /// <param name="options">The Window's options, as for <c>OpenWindowAsync</c>.</param>
    /// <param name="hostOptions">
    /// The clock, id source, View locator, model context and logger factory of every Window, and each Window's own
    /// <see cref="RaxWindowTestHostOptions.Locale"/>. <see cref="RaxWindowTestHostOptions.ApplicationLocale"/> sets the
    /// registered <see cref="IRaxApplicationLocale"/> of <paramref name="services"/>, a singleton that outlives the
    /// Windows; disposing the returned Window sets it back.
    /// </param>
    /// <param name="cancellationToken">Cancels opening.</param>
    /// <returns>The open Window.</returns>
    /// <exception cref="RaxWindowConfigurationException">The Window's ViewModel or Bridge is not registered.</exception>
    public static async Task<RaxTestWindow> CreateWindowAsync<TWindow>(IServiceProvider services, RaxWindowOptions? options = null,
        RaxWindowTestHostOptions? hostOptions = null, CancellationToken cancellationToken = default)
        where TWindow : class, IRaxWindow, new()
    {
        ArgumentNullException.ThrowIfNull(services);
        var application = new RaxTestWindowApplication(services, hostOptions ?? new RaxWindowTestHostOptions());
        try
        {
            // The application's language at start, as the application sets it before its first Window opens.
            if (hostOptions?.ApplicationLocale is { } applicationLocale)
                await application.StartApplicationLocaleAsync(applicationLocale, cancellationToken).ConfigureAwait(false);
            var window = await RaxWindowHostExtensions.OpenWindowAsync<TWindow>(application, options, cancellationToken)
                .ConfigureAwait(false);
            return application.Find(window);
        }
        catch
        {
            await application.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static RaxWindowTestHost<TViewModel> Create<TViewModel>(IServiceProvider services, TViewModel viewModel,
        RaxWindowTestHostOptions options, ILoggerFactory? loggerFactory) where TViewModel : class
    {
        var attach = services.GetService<Func<IBridgeTransport, WindowContentSession, TViewModel, IDisposable>>()
            ?? throw new InvalidOperationException(
                $"No generated Bridge is registered for {typeof(TViewModel).FullName}. Call the application's " +
                "generated AddRaxViews() on the services, and declare a Runic Artifex Window for the ViewModel.");
        // RaxWindowTestHostOptions.ApplicationLocale: the registered application locale before the window opens, as the
        // application sets it at start; Dispose sets it back. Without one, the host's own starts in it.
        (IRaxApplicationLocale Locale, string? Previous)? restore = null;
        if (options.ApplicationLocale is { } applicationLocale && services.GetService<IRaxApplicationLocale>() is { } registered)
        {
            restore = (registered, registered.Locale);
            try { Wait(registered.SetLocaleAsync(applicationLocale)); }
            catch { Wait(RestoreApplicationLocaleAsync(restore.Value)); throw; }
        }
        RaxWindowTestHost<TViewModel> host;
        try
        {
            host = new RaxWindowTestHost<TViewModel>(viewModel, attach, new RaxWindowTestHostOptions
            {
                RootRoute = options.RootRoute,
                ViewLocator = options.ViewLocator ?? services.GetService<IRaxViewLocator>(),
                OperationShutdown = options.OperationShutdown,
                ModelContext = options.ModelContext ?? services.GetService<IRaxModelContext>(),
                LoggerFactory = loggerFactory,
                TimeProvider = options.TimeProvider,
                CreateId = options.CreateId,
                IncludeFailureDetail = options.IncludeFailureDetail,
                Validation = options.Validation ?? services.GetService<RaxValidationOptions>(),
                FlowCultureFromLocale = options.FlowCultureFromLocale,
                Locale = options.Locale,
                MaximumInputBytes = options.MaximumInputBytes,
                MaximumUploadBytes = options.MaximumUploadBytes,
                MaximumPendingUploadBytes = options.MaximumPendingUploadBytes,
                MaximumPendingUploads = options.MaximumPendingUploads,
                PublicationTimeout = options.PublicationTimeout,
            }) { Services = services, Platform = services.GetService<RaxTestPlatform>(), RestoreApplicationLocale = restore };
        }
        catch
        {
            if (restore is { } failed) Wait(RestoreApplicationLocaleAsync(failed));
            throw;
        }
        if (restore is null && options.ApplicationLocale is { } ownLocale)
        {
            try { host.StartOwnApplicationLocale(ownLocale); }
            catch { host.Dispose(); throw; }
        }
        // IRaxConnections of these services follows the test window, as OpenWindowAsync binds a Window scope's.
        // A root provider that validates scopes refuses the scoped service; such services have no window scope to bind.
        try { (services.GetService(typeof(RaxConnections)) as RaxConnections)?.Bind(host.Content); }
        catch (InvalidOperationException) { }
        // IRaxWindowLocale of the window's scope sets the window's locale, as in a Window that OpenWindowAsync opened.
        WindowLocale(services)?.AttachContent(host.Content);
        return host;
    }

    // Waits for a locale switch in the synchronous hosts.
    internal static void Wait(ValueTask switching)
    {
        if (switching.IsCompletedSuccessfully) return;
        switching.AsTask().GetAwaiter().GetResult();
    }

    // Sets the application's locale back after a test host or test application set it. The locale changes even when a
    // Window or LocaleChanged handler fails (AggregateException), and the test that set it is over.
    internal static async ValueTask RestoreApplicationLocaleAsync((IRaxApplicationLocale Locale, string? Previous) restore)
    {
        try { await restore.Locale.SetLocaleAsync(restore.Previous).ConfigureAwait(false); }
        catch (AggregateException) { }
    }

    // The scope's window context, when the services register it. A root provider that validates scopes refuses it.
    private static RaxWindowContext? WindowLocale(IServiceProvider services)
    {
        try { return services.GetService<IRaxWindowLocale>() as RaxWindowContext; }
        catch (InvalidOperationException) { return null; }
    }
}
