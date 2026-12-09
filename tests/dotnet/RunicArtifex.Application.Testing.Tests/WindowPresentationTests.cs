using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Platform;
using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

// B1: IRaxWindowPresentation in a Window's scope forwards to the host's presentation and raises its changes in the
// Window's model turns; the recording fake of RunicArtifex.Application.Testing drives a ViewModel test.
internal sealed class WindowPresentationTests
{
    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddRaxReactiveModelContext();
        services.AddScoped<WindowPresentationViewModel>();
        services.AddScoped<Func<IBridgeTransport, WindowContentSession, WindowPresentationViewModel, IDisposable>>(
            _ => (transport, content, vm) => new WindowPresentationBridge(transport, vm, content: content));
        services.AddRaxWindowService();
        return services;
    }

    [Test]
    public async Task TheScopeAndTheWindowShareThePresentationOfTheHostAsync()
    {
        await using var provider = Services().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var backend = new RaxTestWindowPresentation();
        await using var window = await new PresentingHost(provider, backend).OpenWindowAsync<WindowPresentationWindow>();
        var presentation = window.ViewModel.Window;
        Require(ReferenceEquals(presentation, window.Presentation), "The Window and its ViewModel received different presentations.");
        Require(ReferenceEquals(presentation, window.Services.GetRequiredService<IRaxWindowPresentation>()),
            "The scope resolved another presentation.");
        Require(presentation.Features == RaxTestWindowPresentation.AllFeatures, $"Features: {presentation.Features}");

        var hidden = await presentation.SetVisibleAsync(false);
        Require(hidden is PlatformResult<PlatformUnit>.Success, $"Hiding reported {hidden}.");
        Require(backend.Requests is [var only] && only == new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetVisible) { Value = false },
            "The request did not reach the host.");
        await WaitUntilAsync(() => window.ViewModel.Changes is [.., var last] && !last.Activity.IsVisible);
        var change = window.ViewModel.Changes[^1];
        Require(change.Activity == RaxWindowActivity.Closed && change.InTurn,
            $"The change {change} was not raised in a model turn.");

        var activation = new DesktopActivationContext(activationToken: "token");
        Require(await presentation.PresentAsync(activation) is PlatformResult<PlatformUnit>.Success, "Presenting failed.");
        Require(backend.Requests[^1].Activation == activation, "The activation context did not reach the host.");
        await WaitUntilAsync(() => presentation.IsActive && presentation.IsVisible);

        Require(await presentation.SetColorSchemeAsync(DesktopColorScheme.Dark) is PlatformResult<PlatformUnit>.Success, "The scheme failed.");
        Require(presentation.ColorScheme == DesktopColorScheme.Dark, "The Window does not report the host's scheme.");

        await window.DisposeAsync();
        Require(await presentation.MinimizeAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed },
            "A released Window still forwards requests.");
        Require(presentation.Features == RaxWindowPresentationFeatures.None, "A released Window still reports features.");
        await WaitUntilAsync(() => presentation.Activity == RaxWindowActivity.Closed);
    }

    [Test]
    public async Task PropertyChangesFollowTheActivityAsync()
    {
        await using var provider = Services().BuildServiceProvider();
        var backend = new RaxTestWindowPresentation();
        await using var window = await new PresentingHost(provider, backend).OpenWindowAsync<WindowPresentationWindow>();
        var changed = new List<string?>();
        // The window's first placement, which the Window reports once its host attached, is not part of the activity.
        window.Presentation.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(IRaxWindowPresentation.Placement)) lock (changed) changed.Add(args.PropertyName);
        };
        backend.SetActive(false);
        await WaitUntilAsync(() => { lock (changed) return changed.Count >= 2; });
        lock (changed) Require(changed.SequenceEqual([nameof(IRaxWindowPresentation.IsActive), nameof(IRaxWindowPresentation.Activity)]),
            $"Raised: {string.Join(", ", changed)}");

        var observed = new List<RaxWindowActivity>();
        using (window.Presentation.ObserveActivity().Subscribe(new Observer(observed)))
        {
            Require(observed is [var first] && first == window.Presentation.Activity, "ObserveActivity did not start with the current activity.");
            backend.SetActivity(new RaxWindowActivity(false, true, false));
            await WaitUntilAsync(() => { lock (observed) return observed.Count == 2; });
        }
        backend.SetActive(true);
        await WaitUntilAsync(() => window.Presentation.IsActive);
        Require(observed.Count == 2, "A disposed subscription still observes.");
    }

    [Test]
    public async Task WithoutAHostPresentationRequestsReportTheOwnerUnavailableAsync()
    {
        await using var provider = Services().BuildServiceProvider();
        // TestWindowHost attaches no presentation, as a serve-only host does.
        await using var window = await new TestWindowHost(provider).OpenWindowAsync<WindowPresentationWindow>();
        var presentation = window.ViewModel.Window;
        Require(presentation.Activity == RaxWindowActivity.Assumed, "A Window without a presentation is not assumed active.");
        Require(await presentation.PresentAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerUnavailable },
            "Presenting without a host presentation did not report OwnerUnavailable.");

        // A scope that no Window opened.
        await using var scope = provider.CreateAsyncScope();
        var unbound = scope.ServiceProvider.GetRequiredService<IRaxWindowPresentation>();
        Require(ReferenceEquals(unbound, scope.ServiceProvider.GetRequiredService<IRaxWindowPresentation>()), "The scope has two presentations.");
        Require(await unbound.SetVisibleAsync(false) is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerUnavailable },
            "An unbound presentation did not report OwnerUnavailable.");
        await Catch<ArgumentOutOfRangeException>(() => unbound.SetColorSchemeAsync((DesktopColorScheme)7).AsTask());
    }

    [Test]
    public async Task TheFakeRecordsRequestsAndDrivesTheViewModelInATurnAsync()
    {
        var services = Services();
        services.AddRaxTestWindowPresentation();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        using var host = RaxWindowTestHost.Create<WindowPresentationViewModel>(scope.ServiceProvider);
        var fake = host.Presentation ?? throw new InvalidOperationException("The host has no recording presentation.");
        // The ViewModel gets the per-Window presentation an application gets, with the fake as its host.
        Require(host.ViewModel.Window is not RaxTestWindowPresentation, "The ViewModel received the fake itself.");

        await host.SetWindowActivityAsync(new RaxWindowActivity(IsActive: false, IsMinimized: false, IsVisible: true));
        var change = host.ViewModel.Changes is [var single] ? single : throw new InvalidOperationException("Expected one change.");
        Require(!change.Activity.IsActive && change.InTurn, $"The fake's change {change} did not run in a turn.");

        Require(await fake.MinimizeAsync() is PlatformResult<PlatformUnit>.Success && fake.IsMinimized && !fake.IsVisible,
            "Minimizing did not minimize the fake.");
        Require(await fake.PresentAsync() is PlatformResult<PlatformUnit>.Success && fake.IsActive && fake.PresentCount == 1,
            "Presenting did not activate the fake.");
        Require(await fake.SetDocumentEditedAsync(true) is PlatformResult<PlatformUnit>.Success && fake.IsDocumentEdited, "Not edited.");
        Require(await fake.SetFullScreenAsync(true) is PlatformResult<PlatformUnit>.Success && fake.IsFullScreen, "Not full-screen.");

        fake.Features = RaxWindowPresentationFeatures.Present;
        Require(await fake.SetVisibleAsync(false) is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable }
            && fake.IsVisible, "A request without its feature changed the fake.");
        fake.Respond = request => new PlatformResult<PlatformUnit>.Failed(PlatformFailureCode.PermissionDenied);
        Require(await fake.PresentAsync() is PlatformResult<PlatformUnit>.Failed { Code: PlatformFailureCode.PermissionDenied },
            "Respond did not choose the result.");
        Require(fake.Requests.Count == 6 && fake.PresentCount == 2, $"Recorded {fake.Requests.Count} requests.");
        fake.ClearRequests();
        Require(fake.Requests.Count == 0, "The requests were not cleared.");

        // Once the scope ends, the Window's presentation reports the owner closed, as an application's does.
        var presentation = host.ViewModel.Window;
        await scope.DisposeAsync();
        Require(await presentation.PresentAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed },
            "The fake's presentation did not report the owner closed after its scope.");
    }

    [Test]
    public async Task TheFakeShowsWithoutRestoringAndPostsItsChangesAfterTheRequestAsync()
    {
        var services = Services();
        services.AddRaxTestWindowPresentation();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        using var host = RaxWindowTestHost.Create<WindowPresentationViewModel>(scope.ServiceProvider);
        var fake = host.Presentation!;
        var window = host.ViewModel.Window;
        await fake.SetVisibleAsync(false);
        await fake.MinimizeAsync();
        await fake.SetVisibleAsync(true);
        // SW_SHOW: shown again, still minimized.
        Require(fake.Activity == new RaxWindowActivity(IsActive: false, IsMinimized: true, IsVisible: false), $"Showing restored the fake: {fake.Activity}.");
        await fake.PresentAsync();
        Require(fake.Activity == new RaxWindowActivity(true, false, true), $"Presenting did not restore the fake: {fake.Activity}.");

        // A request made in a turn, as a command makes it: the ViewModel sees the change in a later turn, not inside it.
        var context = scope.ServiceProvider.GetRequiredService<RunicArtifex.Navigation.IRaxModelContext>();
        var seenInside = true;
        await context.InvokeAsync(() =>
        {
            _ = fake.SetVisibleAsync(false).AsTask();
            seenInside = !window.IsVisible;
        });
        Require(!seenInside, "The change reached the ViewModel inside the request's turn.");
        await host.FlushWindowPresentationAsync();
        Require(!window.IsVisible, "The change did not reach the ViewModel after the request.");

        // immediate: true is the fake itself, which raises at once.
        await using var immediateProvider = Services().AddRaxTestWindowPresentation(immediate: true).BuildServiceProvider();
        await using var immediateScope = immediateProvider.CreateAsyncScope();
        var immediate = immediateScope.ServiceProvider.GetRequiredService<IRaxWindowPresentation>();
        Require(immediate is RaxTestWindowPresentation, "immediate: true did not register the fake itself.");
    }

    [Test]
    public async Task HandlerFailuresAreLoggedAndNestedChangesWaitAsync()
    {
        var log = new LogCapture();
        var services = Services();
        services.AddSingleton<ILoggerFactory>(log);
        await using var provider = services.BuildServiceProvider();
        var backend = new RaxTestWindowPresentation();
        await using var window = await new PresentingHost(provider, backend).OpenWindowAsync<WindowPresentationWindow>();
        var presentation = window.Presentation;
        List<string> order = [];
        presentation.ActivityChanged += (_, _) => throw new InvalidOperationException("handler failure");
        presentation.ActivityChanged += (_, e) =>
        {
            lock (order) order.Add($"start {e.Activity.IsActive}");
            // A change a handler causes runs after this handler, in a turn of its own.
            if (!e.Activity.IsActive) backend.SetActive(true);
            lock (order) order.Add($"end {e.Activity.IsActive}");
        };
        backend.SetActive(false);
        await WaitUntilAsync(() => { lock (order) return order.Count == 4; });
        lock (order) Require(order.SequenceEqual(["start False", "end False", "start True", "end True"]), $"Order: {string.Join(", ", order)}");
        Require(log.Events.Count(static id => id == 1130) == 2, $"Logged: {string.Join(", ", log.Events)}");

        // The fake by itself queues a change its own handlers cause in the same way.
        var direct = new RaxTestWindowPresentation();
        List<bool> seen = [];
        direct.ActivityChanged += (_, e) =>
        {
            seen.Add(e.Activity.IsActive);
            if (!e.Activity.IsActive) direct.SetActive(true);
            seen.Add(e.Activity.IsActive);
        };
        direct.SetActive(false);
        Require(seen.SequenceEqual([false, false, true, true]), $"The fake raised re-entrantly: {string.Join(", ", seen)}");
    }

    [Test]
    public async Task AWindowWithoutAHostPresentationReportsItClosedAsync()
    {
        await using var provider = Services().BuildServiceProvider();
        var window = await new TestWindowHost(provider).OpenWindowAsync<WindowPresentationWindow>();
        var presentation = window.Presentation;
        await window.DisposeAsync();
        await WaitUntilAsync(() => presentation.Activity == RaxWindowActivity.Closed);
        Require(await presentation.PresentAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed },
            "A released Window without a host presentation did not report the owner closed.");
    }

    private sealed class LogCapture : ILoggerFactory
    {
        private readonly List<int> _events = [];
        public IReadOnlyList<int> Events { get { lock (_events) return [.. _events]; } }
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }

        private sealed class Logger(LogCapture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._events) owner._events.Add(eventId.Id);
            }
        }
    }

    // Opens Windows on RaxWindowTestHost, as TestWindowHost does, with the application's logger factory, and gives each
    // the presentation of its native window.
    private sealed class PresentingHost(IServiceProvider services, IRaxWindowPresentation presentation) : IRaxWindowHost
    {
        public IServiceProvider Services { get; } = services;

        public IReadOnlyList<RaxWindowDiagnostic> Validate(RaxWindowOptions options) => [];

        public ValueTask<IBridgeWindow> OpenAsync<TViewModel>(RaxWindowOpening<TViewModel> opening, CancellationToken cancellationToken)
            where TViewModel : class
        {
            var host = new RaxWindowTestHost<TViewModel>(opening.ViewModel,
                (transport, content, _) => opening.AttachBridge(transport, content),
                new RaxWindowTestHostOptions
                {
                    ModelContext = opening.Scope.ServiceProvider.GetRequiredService<RunicArtifex.Navigation.IRaxModelContext>(),
                    LoggerFactory = opening.Scope.ServiceProvider.GetService<ILoggerFactory>(),
                });
            opening.UsePresentation(presentation);
            return ValueTask.FromResult<IBridgeWindow>(new TestWindow<TViewModel>(opening.Scope, host, opening.CloseGuard));
        }
    }

    private sealed class Observer(List<RaxWindowActivity> observed) : IObserver<RaxWindowActivity>
    {
        public void OnNext(RaxWindowActivity value) { lock (observed) observed.Add(value); }
        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var waited = 0; !condition(); waited += 10)
        {
            if (waited > 5000) throw new TimeoutException("The condition did not become true.");
            await Task.Delay(10);
        }
    }

    private static async Task<T?> Catch<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T error) { return error; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
