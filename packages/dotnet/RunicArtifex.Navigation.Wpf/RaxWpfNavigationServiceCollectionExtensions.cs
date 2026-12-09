using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace RunicArtifex.Navigation.Wpf;

/// <summary>Registers window navigation on the WPF dispatcher.</summary>
public static class RaxWpfNavigationServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="RaxNavigationServiceCollectionExtensions.AddRaxNavigation"/>, then replaces the model context
    /// with one singleton <see cref="DispatcherModelContext"/> and the navigator with one of
    /// <see cref="RaxWpfNavigationOptions.NavigatorLifetime"/>. With <see cref="RaxWpfNavigationOptions.MapView{TViewModel, TView}"/>
    /// or <see cref="RaxWpfNavigationOptions.UseViewNamingConvention"/>, it also registers a singleton
    /// <see cref="INavigationViewLocator"/>, replacing an earlier one.
    /// </summary>
    /// <remarks>
    /// The package assumes one UI thread. Without a configured <see cref="RaxWpfNavigationOptions.Dispatcher"/> and without
    /// <see cref="Application.Current"/>, resolving the model context throws <see cref="InvalidOperationException"/>.
    /// Dispose the provider asynchronously after the dispatcher stops; a synchronous dispose starts the navigator's
    /// disposal without waiting for it.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures the options.</param>
    /// <returns><paramref name="services"/>.</returns>
    /// <exception cref="ArgumentException">
    /// The navigator lifetime is <see cref="ServiceLifetime.Transient"/>, or it is <see cref="ServiceLifetime.Scoped"/> with
    /// <see cref="RaxWpfNavigationOptions.CreateEntryScopes"/> set.
    /// </exception>
    public static IServiceCollection AddRaxWpfNavigation(this IServiceCollection services,
        Action<RaxWpfNavigationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new RaxWpfNavigationOptions();
        configure?.Invoke(options);
        var lifetime = options.NavigatorLifetime;
        if (lifetime is not (ServiceLifetime.Singleton or ServiceLifetime.Scoped))
            throw new ArgumentException("The navigator lifetime must be Singleton or Scoped.", nameof(configure));
        var entryScopes = options.CreateEntryScopes ?? lifetime == ServiceLifetime.Singleton;
        if (entryScopes && lifetime == ServiceLifetime.Scoped)
            throw new ArgumentException(
                "A scoped navigator can't create entry scopes: entry scopes are created from the root provider. Use a singleton navigator, or leave CreateEntryScopes off.",
                nameof(configure));

        var dispatcher = options.Dispatcher;
        var priority = options.Priority;
        services.AddRaxNavigation();
        services.Replace(ServiceDescriptor.Singleton<IRaxModelContext>(provider => new DispatcherModelContext(
            dispatcher ?? Application.Current?.Dispatcher ?? throw new InvalidOperationException(
                "AddRaxWpfNavigation needs Application.Current or RaxWpfNavigationOptions.Dispatcher when the model context is resolved."),
            priority, provider.GetService<ILogger<DispatcherModelContext>>())));
        services.Replace(new ServiceDescriptor(typeof(RaxNavigator), provider => new RaxNavigator(new RaxNavigatorOptions
        {
            ModelContext = provider.GetRequiredService<IRaxModelContext>(),
            Services = provider,
            CreateEntryScopes = entryScopes,
            LoggerFactory = provider.GetService<ILoggerFactory>(),
            TimeProvider = provider.GetService<TimeProvider>(),
        }), lifetime));
        if (options.Views.Count > 0 || options.ViewNamingConvention)
        {
            var locator = new NavigationViewLocator(new Dictionary<Type, Type>(options.Views), options.ViewNamingConvention, [.. options.ViewAssemblies]);
            services.Replace(ServiceDescriptor.Singleton<INavigationViewLocator>(locator));
        }
        return services;
    }
}
