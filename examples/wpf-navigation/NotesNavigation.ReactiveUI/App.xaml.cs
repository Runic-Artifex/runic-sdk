using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using ReactiveUI.Builder;
using RunicArtifex.Navigation.Wpf;

namespace RunicArtifex.Navigation.Examples.Notes;

public partial class App : Application
{
    // ReactiveUI's WPF platform, once per process: commands deliver on the dispatcher, and Views activate.
    static App() => RxAppBuilder.CreateReactiveUIBuilder().WithWpf().BuildApp();

    private ServiceProvider? _services;

    // The tests build the same container.
    public static IServiceCollection AddNotes(IServiceCollection services) => services
        .AddRaxWpfNavigation(options => options.UseViewNamingConvention()) // NotesListViewModel -> NotesListView
        .AddSingleton<NoteStore>()
        .AddSingleton<AppRegions>();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _services = AddNotes(new ServiceCollection()).BuildServiceProvider();
        var regions = _services.GetRequiredService<AppRegions>();
        regions.Main.Start(NavigationTarget.Create<NotesListViewModel>()); // throws if the list can't be created
        new MainWindow { DataContext = regions }.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose(); // starts the navigator's disposal without blocking the UI thread
        base.OnExit(e);
    }
}
