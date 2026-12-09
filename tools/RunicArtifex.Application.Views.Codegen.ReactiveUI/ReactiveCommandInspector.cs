using System.Reflection;
using ReactiveUI;
using ReactiveUI.Primitives;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Views.Codegen.ReactiveUI;

/// <summary>
/// Describes ReactiveUI commands from their public contract. Applications can
/// expose an interface, base command, concrete command, or combined command;
/// generation must not depend on the factory that created it.
/// </summary>
public static class ReactiveCommandInspector
{
    /// <summary>
    /// Returns the typed ReactiveUI command contract implemented by a property. ReactiveUI declares
    /// <c>IReactiveCommand&lt;TParam, TResult&gt;</c> once, in ReactiveUI.Core, for both distributions, so a command
    /// does not reveal its flavor: it is <paramref name="declaredFlavor"/>, which the build infers from the Runic Artifex
    /// ReactiveUI adapter the project references.
    /// </summary>
    public static ReactiveCommandContract? InspectContract(PropertyInfo command,
        ReactiveUiFlavor declaredFlavor = ReactiveUiFlavor.Default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var contract = Enumerate(command.PropertyType).FirstOrDefault(candidate => candidate.IsGenericType
            && candidate.GetGenericTypeDefinition().FullName == "ReactiveUI.IReactiveCommand`2");
        if (contract is null) return null;
        if (!command.Name.EndsWith("Command", StringComparison.Ordinal))
            throw new NotSupportedException($"{command.Name}: Bridge commands must end with Command.");
        var arguments = contract.GenericTypeArguments;
        var cardinality = command.CustomAttributes.FirstOrDefault(attribute =>
            attribute.AttributeType.FullName == "RunicArtifex.Application.Views.RaxCommandResultAttribute")
            ?.ConstructorArguments.FirstOrDefault().Value as int? ?? 0;
        if (ReactiveCommandContract.IsVoid(arguments[1]) && cardinality != 0)
            throw new NotSupportedException($"{command.Name}: RxVoid commands cannot select a result cardinality.");
        return new(command.Name[..^"Command".Length], arguments[0], arguments[1], declaredFlavor,
            (RaxCommandResultCardinality)cardinality);
    }

    /// <summary>
    /// Retains the original RxVoid/string lowering for existing generated
    /// bridges. The typed generator path uses <see cref="InspectContract"/>
    /// together with its generated input and result codecs.
    /// </summary>
    public static (bool HasStringArgument, bool IsAsync, string Descriptor)? Inspect(PropertyInfo command, string modelType)
    {
        var contract = InspectContract(command);
        if (contract is null || contract.Result != typeof(RxVoid)
            || (contract.Input != typeof(RxVoid) && contract.Input != typeof(string))) return null;
        var hasStringArgument = contract.Input == typeof(string);
        // The Bridge runtime holds the ViewModel as object (#901), so each lambda casts it.
        var model = $"(({modelType})vm)";
        var execution = hasStringArgument
            ? $"global::RunicArtifex.Application.Views.ReactiveUI.Generated.ReactiveCommandExecution.Execute((global::ReactiveUI.IReactiveCommand<string, global::ReactiveUI.Primitives.RxVoid>){model}.{command.Name}, (string)argument!, token)"
            : $"global::RunicArtifex.Application.Views.ReactiveUI.Generated.ReactiveCommandExecution.Execute((global::ReactiveUI.IReactiveCommand<global::ReactiveUI.Primitives.RxVoid, global::ReactiveUI.Primitives.RxVoid>){model}.{command.Name}, global::ReactiveUI.Primitives.RxVoid.Default, token)";
        var readArgument = hasStringArgument
            ? ", ReadInput: input => global::RunicArtifex.Application.Views.Generated.BridgeWire.ReadString(input)"
            : "";
        var descriptor = $"new global::RunicArtifex.Application.Views.Generated.CommandDescriptor(\"{contract.Name}\", static vm => (global::System.Windows.Input.ICommand)(object){model}.{command.Name}, "
            + $"static async (vm, token, argument) => {{ await {execution}.ConfigureAwait(false); }}{readArgument})";
        return (hasStringArgument, true, descriptor);
    }

    private static IEnumerable<Type> Enumerate(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
            foreach (var candidate in current.GetInterfaces()) yield return candidate;
        }
    }
}

/// <summary>Typed command shape shared by source generation and diagnostics.</summary>
public sealed record ReactiveCommandContract(string Name, Type Input, Type Result, ReactiveUiFlavor Flavor,
    RaxCommandResultCardinality Cardinality)
{
    /// <summary>
    /// Whether <c>TParam</c> is an <see cref="IProgress{T}"/> of <see cref="double"/> that the Bridge binds to the running
    /// operation (RaxOperationProgress.Current): it is no page input.
    /// </summary>
    public bool TakesProgress => Input == typeof(IProgress<double>);
    public bool HasInput => !IsVoid(Input) && !TakesProgress;
    public bool HasResult => !IsVoid(Result);
    internal static bool IsVoid(Type type) => type == typeof(RxVoid) || type.FullName == "System.Reactive.Unit";
}
