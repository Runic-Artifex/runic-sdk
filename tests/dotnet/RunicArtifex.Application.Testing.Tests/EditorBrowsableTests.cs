using System.ComponentModel;
using System.Reflection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Application.Views.ReactiveUI.Generated;
using TUnit.Core;
using PropertyDescriptor = RunicArtifex.Application.Views.Generated.PropertyDescriptor;

namespace RunicArtifex.Application.Testing.Tests;

// Types that only generated bridges call stay public, because generated code
// in application assemblies calls them, but stay out of completion lists and out
// of the application namespaces (D02: RunicArtifex.Application.Views.Generated).
internal sealed class EditorBrowsableTests
{
    private static readonly Type[] GeneratedCodeOnly =
    [
        typeof(PropertyDescriptor),
        typeof(CheckedPropertyDescriptor),
        typeof(CheckedFieldValueKind),
        typeof(CommandDescriptor),
        typeof(BridgeProtocol),
        typeof(ViewModelBridge),
        typeof(BridgeStateMember),
        typeof(BridgeJson),
        typeof(BridgeWire),
        typeof(BridgeValueCodec<>),
        typeof(BridgeDataSubscriptionMember),
        typeof(BridgeCollectionDescriptor),
        typeof(BridgeInteractionDescriptor),
        typeof(BridgeValidation),
        typeof(BridgeValidationChild),
        typeof(BridgeContractShape),
        typeof(BridgeOperationResult),
        typeof(BridgeOperationResultKind),
        typeof(BridgeOperationDeliveryFailure),
        typeof(BridgeOperationDeliveryFailureKind),
        typeof(BridgeOperationStream),
        typeof(BridgeOperationStreamItem),
        typeof(BridgeOperationStreamRead),
        typeof(BridgeOperationExecution),
        typeof(ReactiveCommandExecution),
        typeof(ReactiveInteractionDescriptor),
        typeof(BridgeGeneratedCode),
    ];

    [Test]
    public void GeneratedCodeOnlyTypesAreHiddenFromEditors()
    {
        foreach (var type in GeneratedCodeOnly)
            Require(type.IsPublic && type.GetCustomAttribute<EditorBrowsableAttribute>(false)?.State == EditorBrowsableState.Never,
                $"{type.FullName} must stay public and carry [EditorBrowsable(EditorBrowsableState.Never)].");
    }

    [Test]
    public void GeneratedCodeOnlyTypesLiveInTheGeneratedNamespaces()
    {
        foreach (var type in GeneratedCodeOnly)
            Require(type.Namespace is { } ns && ns.EndsWith(".Generated", StringComparison.Ordinal),
                $"{type.FullName} must be in a .Generated namespace.");
        // Every other [EditorBrowsable(Never)] type of the core package is host-adapter API, not generated-code support.
        var hidden = typeof(WindowContentSession).Assembly.GetExportedTypes()
            .Where(type => type.GetCustomAttribute<EditorBrowsableAttribute>(false)?.State == EditorBrowsableState.Never
                && type.Namespace == "RunicArtifex.Application.Views")
            .Select(type => type.Name).Order(StringComparer.Ordinal);
        Require(hidden.SequenceEqual(["IRaxWindowOpeningObserver", "RaxWindowOpening`1"]),
            $"Unexpected hidden types in RunicArtifex.Application.Views: {string.Join(", ", hidden)}");
    }

    // D46 c: the descriptor grows through init properties, not a positional constructor.
    [Test]
    public void CommandDescriptorTakesOnlyTheNameAndGetter()
    {
        var constructor = typeof(CommandDescriptor).GetConstructors().Single();
        Require(constructor.GetParameters().Select(parameter => parameter.Name).SequenceEqual(["name", "get"]),
            "CommandDescriptor must take only the command name and getter.");
        Require(typeof(CommandDescriptor).GetMethod("<Clone>$") is null, "CommandDescriptor must not be a record.");
        foreach (var property in typeof(CommandDescriptor).GetProperties().Where(property => property.Name is not ("Name" or "Get")))
            Require(property.SetMethod?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)) == true,
                $"CommandDescriptor.{property.Name} must be an init property.");
        Require(typeof(CheckedPropertyDescriptor).GetConstructors().Single().GetParameters()
                .All(parameter => char.IsLower(parameter.Name![0])), "CheckedPropertyDescriptor parameters must be camelCase.");
        Require(typeof(ViewModelBridge).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
                .Count(constructor => constructor.IsFamily) == 1, "ViewModelBridge must have one protected constructor.");
        Require(typeof(BridgeOperationResult).GetProperty("Empty") is null, "BridgeOperationResult.Empty must be gone.");
    }

    // D46 d: one options constructor (and the transport-only shorthand), no CancellationToken in the middle.
    [Test]
    public void WindowContentSessionHasTheOptionsConstructorsOnly()
    {
        var constructors = typeof(WindowContentSession).GetConstructors()
            .Select(constructor => string.Join(",", constructor.GetParameters().Select(parameter => parameter.ParameterType.Name)))
            .Order(StringComparer.Ordinal);
        Require(constructors.SequenceEqual(["IBridgeTransport", "IBridgeTransport,WindowContentSessionOptions"]),
            $"Unexpected WindowContentSession constructors: {string.Join("; ", constructors)}");
    }

    // D35 e: presentation bookkeeping and test-only session members are internal.
    [Test]
    public void SessionBookkeepingIsInternal()
    {
        Require(typeof(WindowContentSession).Assembly.GetType("RunicArtifex.Application.Views.IRaxWebPresentationLifetime") is { IsPublic: false },
            "IRaxWebPresentationLifetime must be internal.");
        foreach (var name in new[] { "Expose", "Suspend", "Forget", "BeginCloseAsync" })
            Require(typeof(WindowContentSession).GetMethod(name, BindingFlags.Instance | BindingFlags.Public) is null,
                $"WindowContentSession.{name} must not be public.");
        var drain = typeof(WindowContentSession).GetMethod(nameof(WindowContentSession.DrainAsync))!;
        Require(drain.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual([typeof(TimeSpan), typeof(CancellationToken)]),
            "DrainAsync must take a timeout and a cancellation token.");
    }

    // D30 Views-11: severity grows with its value, as LogLevel does.
    [Test]
    public void WindowDiagnosticSeverityGrowsWithItsValue()
    {
        Require((int)RaxWindowDiagnosticSeverity.Information == 0 && (int)RaxWindowDiagnosticSeverity.Warning == 1
            && (int)RaxWindowDiagnosticSeverity.Error == 2, "RaxWindowDiagnosticSeverity must be Information, Warning, Error.");
        Require(new RaxWindowDiagnostic("code", "message").Severity == RaxWindowDiagnosticSeverity.Error,
            "A Window diagnostic must still default to Error.");
    }

    // D38 Views-10 and D21: the hot-reload notification is a standard event on a Runic Artifex* type.
    [Test]
    public void HotReloadRestartIsAnEventHandler()
    {
        var restart = typeof(RaxViewsHotReload).GetEvent(nameof(RaxViewsHotReload.RestartRequired))!;
        Require(restart.EventHandlerType == typeof(EventHandler<RaxHotReloadRestartEventArgs>),
            $"RestartRequired is {restart.EventHandlerType}.");
        Require(new RaxHotReloadRestartEventArgs("Counter").Mismatch == "Counter", "The event data lost its mismatch.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
