using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Runic.Application.Views;
using Runic.Application.Views.Generated;
using TUnit.Core;

namespace Runic.Application.Testing.Tests;

// D072.12/D072.13 (#1109 request 3): development-only views and members. Builds, dotnet run and untrimmed publishes keep
// them; a trimmed or NativeAOT publish turns RunicDevelopmentOnly.IsSupported off, which these tests stand in for with
// the feature switch (the assembly's tests run one at a time). The generated client is the same in both
// (developmentTools.contract.d.ts in CodegenShapeTests' sense: optional state members, notes on the calls).
// Runs alone: it sets an AppContext switch (AssemblyInfo.cs).
[NotInParallel]
internal sealed class DevelopmentOnlyTests
{
    // The development-only members of DevelopmentToolsViewModel, in declaration order.
    private static readonly string[] MarkedMembers = ["Debug", "Traces", "ResetCommand", "InjectCommand"];

    [Test]
    public async Task DevelopmentKeepsDevelopmentOnlyMembersAsync()
    {
        var model = new DevelopmentToolsViewModel();
        DevelopmentToolsBridge? bridge = null;
        using var host = new RunicWindowTestHost<DevelopmentToolsViewModel>(model,
            (transport, content, vm) => bridge = new DevelopmentToolsBridge(transport, vm, content: content),
            new RunicWindowTestHostOptions { RootRoute = "developmentTools", ViewLocator = new TestViewLocator() });
        var driver = host.Root;
        var state = driver.Snapshot();
        foreach (var member in new[] { "title", "debug", "traces", "resets", "canReset", "isInjectExecuting" })
            Require(state.Json.TryGetProperty(member, out _), $"The state lacks {member}: {state.Json}");
        (await driver.ExecuteAsync(vm => vm.ResetCommand)).ThrowIfFailed();
        (await driver.ExecuteAsync(vm => vm.InjectCommand, "\"fault\"")).ThrowIfFailed();
        (await driver.SetAsync(vm => vm.Debug, "noted")).ThrowIfFailed();
        Require(model.Resets == 1 && model.Debug == "noted", "A development-only member did not run.");
        // Marking a member changes the contract, and the generator and the runtime agree on it.
        Require(BridgeContractShape.Compute(typeof(DevelopmentToolsViewModel)) == BridgeRequests.GeneratedShape(bridge!),
            "The generated contract shape differs from BridgeContractShape for development-only members.");
        // The parts cover every ViewModel of the assembly; these are this one's.
        var marked = BridgeContractShape.Parts(typeof(DevelopmentToolsViewModel))
            .Where(part => part.StartsWith($"development-only:{typeof(DevelopmentToolsViewModel).FullName}:", StringComparison.Ordinal)).ToArray();
        Require(marked.SequenceEqual(MarkedMembers.Select(member => $"development-only:{typeof(DevelopmentToolsViewModel).FullName}:{member}")),
            $"The contract does not name exactly the four development-only members: {string.Join(", ", marked)}");
    }

    [Test]
    public async Task APublishLeavesDevelopmentOnlyMembersOutAsync()
    {
        AppContext.SetSwitch(RunicDevelopmentOnly.FeatureSwitch, false);
        try
        {
            var model = new LeftOutToolsViewModel();
            using var host = new RunicWindowTestHost<LeftOutToolsViewModel>(model,
                (transport, content, vm) => new LeftOutToolsBridge(transport, vm, content: content),
                new RunicWindowTestHostOptions { RootRoute = "leftOutTools", ViewLocator = new TestViewLocator() });
            var driver = host.Root;
            var state = driver.Snapshot();
            Require(state.Json.TryGetProperty("title", out _) && state.Json.TryGetProperty("resets", out _),
                $"The state lost a member that is not development-only: {state.Json}");
            foreach (var member in new[] { "debug", "traces", "canReset", "isInjectExecuting" })
                Require(!state.Json.TryGetProperty(member, out _), $"The state has the left-out {member}: {state.Json}");

            // The commands keep their names and are rejected as unavailable without running.
            foreach (var reply in new[] { await driver.ExecuteAsync(vm => vm.ResetCommand), await driver.ExecuteAsync(vm => vm.InjectCommand, "\"fault\"") })
                Require(reply is { ErrorKind: "rejected", ErrorReason: "unavailable" }, $"A left-out command answered {reply}.");
            var operation = await driver.StartAsync(vm => vm.InjectCommand, "\"fault\"");
            Require(operation is { Admission: RunicOperationAdmissionKind.Rejected, Reason: "unavailable" },
                $"A left-out operation was not rejected as unavailable: {operation.AdmissionJson}");
            Require(model.Resets == 0, "A left-out command ran.");
            // A left-out property cannot be set.
            Require((await driver.SetAsync(vm => vm.Debug, "noted")).ErrorKind == "rejected" && model.Debug == "debug",
                "A left-out property was set.");
            // The rest of the ViewModel works.
            (await driver.ExecuteAsync(vm => vm.RenameCommand, "\"renamed\"")).ThrowIfFailed();
            Require(model.Title == "renamed", "A command that is not development-only did not run.");

            // A development-only ViewModel has no Bridge: attaching one throws and names it.
            var error = Catch(() => new DevelopmentPanelWindow().AttachRunicBridge(null!, "developmentPanel", null!));
            Require(error is InvalidOperationException && error.Message.Contains(typeof(DevelopmentPanelViewModel).FullName!, StringComparison.Ordinal),
                $"Attaching a left-out ViewModel did not fail with its name: {error}");
        }
        finally
        {
            AppContext.SetSwitch(RunicDevelopmentOnly.FeatureSwitch, true);
        }
    }

    // The generated client, its declarations and the Bridge of development-only members. Set RUNIC_UPDATE_GOLDEN=1 to
    // rewrite them after an intended change.
    [Test]
    public void DevelopmentOnlyOutputMatchesTheGoldenFiles()
    {
        var project = Path.Combine(DomainFailureCodegenTests.FindWorkspaceRoot(), "tests", "dotnet", "Runic.Application.Testing.Tests");
        var generated = Path.Combine(project, "obj", "bridge-frontend", "generated");
        var configuration = typeof(DevelopmentOnlyTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        var bridges = Path.Combine(project, "obj", configuration, "net10.0", "runic-bridge");
        DomainFailureCodegenTests.CompareGolden(project, "development-only",
        [
            ("developmentTools.ts", Path.Combine(generated, "developmentTools.ts")),
            ("developmentTools.contract.d.ts", Path.Combine(generated, "developmentTools.contract.d.ts")),
            ("DevelopmentToolsViewModel.Bridge.g.cs", Path.Combine(bridges, typeof(DevelopmentToolsViewModel).FullName + ".Bridge.g.cs")),
            ("DevelopmentPanelWindow.View.g.cs", Path.Combine(bridges, typeof(DevelopmentPanelWindow).FullName + ".View.g.cs")),
        ]);
    }

    // #1459: a shell that presents a development-only ViewModel which the build left out. The window logs the documented
    // InvalidOperationException by name (event 1027, once), and the page's read fails with its message, which names the
    // ViewModel and RunicDevelopmentOnlyViews, instead of a bare "The request failed.".
    [Test]
    public async Task PresentingALeftOutViewModelIsReportedByNameAsync()
    {
        AppContext.SetSwitch(RunicDevelopmentOnly.FeatureSwitch, false);
        try
        {
            var logs = new LogCapture();
            var model = new DevelopmentShellViewModel();
            model.ShowPanel();
            using var host = new RunicWindowTestHost<DevelopmentShellViewModel>(model,
                (transport, content, vm) => new DevelopmentShellBridge(transport, vm, content: content),
                new RunicWindowTestHostOptions { RootRoute = "developmentShell", ViewLocator = new TestViewLocator(), LoggerFactory = logs });
            var panel = typeof(DevelopmentPanelViewModel).FullName!;

            // The page's state read: the reply's error carries the message, which the page's error state shows.
            for (var read = 0; read < 2; read++)
            {
                var error = await CatchAsync(() => Task.FromResult(host.Root.Snapshot()));
                Require(error is InvalidOperationException && error.Message.Contains("\"kind\":\"failed\"", StringComparison.Ordinal)
                    && error.Message.Contains(panel, StringComparison.Ordinal)
                    && error.Message.Contains("RunicDevelopmentOnlyViews=true", StringComparison.Ordinal)
                    && error.Message.Contains("Debug build", StringComparison.Ordinal)
                    && !error.Message.Contains("The request failed.", StringComparison.Ordinal),
                    $"The page's read of the shell did not fail with the named development-only message: {error}");
            }

            // The application's log: the named event once, with the documented exception, and no generic failure. The
            // window's first state, captured in the background when the Bridge attached, may be the failure that writes it.
            using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                while (!logs.Entries.Any(entry => entry.EventId.Id == 1027) && !wait.IsCancellationRequested)
                    await Task.Delay(10);
            var named = logs.Entries.Where(entry => entry.EventId.Id == 1027).ToArray();
            Require(named.Length == 1 && named[0].Level == LogLevel.Error
                && named[0].EventId.Name == "BridgeDevelopmentOnlyViewRemoved"
                && Equals(named[0].State["ViewModel"], panel)
                && named[0].Exception is InvalidOperationException logged && logged.Message.Contains(panel, StringComparison.Ordinal)
                && logged.Message.Contains("RunicDevelopmentOnlyViews", StringComparison.Ordinal)
                && named[0].Message.Contains("RunicDevelopmentOnlyViews", StringComparison.Ordinal),
                $"The log does not have the named development-only event once: {string.Join("; ", logs.Entries.Select(entry => $"{entry.EventId}: {entry.Message}"))}");
            Require(!logs.Entries.Any(entry => entry.EventId.Name is "BridgeRequestFailed" or "BridgeSnapshotCaptureFailed"),
                $"The failure was also logged without its name: {string.Join("; ", logs.Entries.Select(entry => $"{entry.EventId}: {entry.Message}"))}");
        }
        finally
        {
            AppContext.SetSwitch(RunicDevelopmentOnly.FeatureSwitch, true);
        }
    }

    private static async Task<Exception?> CatchAsync(Func<Task> action)
    {
        try { await action(); return null; }
        catch (Exception error) { return error; }
    }

    private sealed record LogEntry(LogLevel Level, EventId EventId, Exception? Exception, string Message,
        IReadOnlyDictionary<string, object?> State);

    private sealed class LogCapture : ILoggerFactory
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();
        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose()
        {
        }

        private sealed class Logger(LogCapture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
                owner.Entries.Enqueue(new(logLevel, eventId, exception, formatter(state, exception),
                    values.ToDictionary(pair => pair.Key, pair => pair.Value)));
            }
        }
    }

    private static Exception? Catch(Action action)
    {
        try { action(); return null; }
        catch (Exception error) { return error; }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
