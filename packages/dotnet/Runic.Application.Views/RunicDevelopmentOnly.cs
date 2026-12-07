using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Runic.Application.Views;

/// <summary>
/// Marks a ViewModel, or one of its properties or commands, as a development tool, such as a mock-control panel or a
/// diagnostics member: an optimized trimmed or NativeAOT publish leaves it out, together with the generated code only it
/// needs.
/// </summary>
/// <remarks>
/// <para>
/// In builds, <c>dotnet run</c>, the debugger, untrimmed publishes and unoptimized publishes (<c>Optimize</c> not
/// <c>true</c>, as in Debug), everything is as without the attribute. An optimized trimmed or NativeAOT publish, such as
/// a Release one, turns <see cref="RunicDevelopmentOnly.IsSupported"/> off (the MSBuild property
/// <c>RunicDevelopmentOnlyViews</c>, <c>auto</c> by default; <c>true</c> keeps them in every publish):
/// </para>
/// <list type="bullet">
/// <item><description>A marked ViewModel has no Bridge: presenting it, or opening a Window or View of it, throws an
/// <see cref="InvalidOperationException"/> that names it and <c>RunicDevelopmentOnlyViews</c>. Presented as content, the
/// exception goes to the application's log (event 1027, once per window), and the page's read of the presenting View
/// fails with its message.</description></item>
/// <item><description>A marked property is absent from the state, and the page cannot set or write it. A marked command,
/// on its property or on its CommunityToolkit <c>[RelayCommand]</c> method, and its <c>can…</c> and <c>is…Executing</c>
/// state are absent too; calling it is rejected as <c>unavailable</c>.</description></item>
/// </list>
/// <para>
/// The generated client is the same in every configuration, so the page's types describe a marked member as one that
/// may be absent (an optional state member) and a marked command as one that may be unavailable. Marking a member
/// changes the View's contract fingerprint; marking a ViewModel does not.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Method, Inherited = true)]
public sealed class RunicDevelopmentOnlyAttribute : Attribute;

/// <summary>Whether development-only views and members (<see cref="RunicDevelopmentOnlyAttribute"/>) are in this application.</summary>
public static class RunicDevelopmentOnly
{
    /// <summary>
    /// The feature switch that optimized trimmed and NativeAOT publishes turn off (the MSBuild property
    /// <c>RunicDevelopmentOnlyViews</c>).
    /// </summary>
    public const string FeatureSwitch = "Runic.Application.Views.DevelopmentOnlyViews";

    /// <summary>
    /// <see langword="true"/> unless an optimized trimmed or NativeAOT publish turned development-only views and members off. The
    /// trimmer treats it as a constant, so application code that only development needs can test it as well.
    /// </summary>
    [FeatureSwitchDefinition(FeatureSwitch)]
    public static bool IsSupported => !AppContext.TryGetSwitch(FeatureSwitch, out var enabled) || enabled;

    /// <summary>The failure of opening or presenting a development-only ViewModel that this publish left out.</summary>
    /// <param name="viewModel">The ViewModel's type.</param>
    /// <remarks>
    /// For generated code; not part of the application API. Generated Bridges call it, including those of libraries that
    /// an earlier minor release generated, so it stays while the Bridge contract version does. Applications test
    /// <see cref="IsSupported"/> instead.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static InvalidOperationException Removed(Type viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        return new RunicDevelopmentOnlyRemovedException(viewModel);
    }

    // #1459: the Removed exception in a failure, also when a caller wrapped it, so that the window logs it by name and
    // answers the page with its message instead of a bare failure.
    internal static RunicDevelopmentOnlyRemovedException? FindRemoved(Exception? error)
    {
        for (var depth = 0; error is not null && depth < 16; depth++)
        {
            if (error is RunicDevelopmentOnlyRemovedException removed) return removed;
            if (error is AggregateException { InnerExceptions.Count: 1 } aggregate) error = aggregate.InnerExceptions[0];
            else error = error.InnerException;
        }
        return null;
    }
}

// The InvalidOperationException of RunicDevelopmentOnly.Removed. Its message is Runic's own and names only the ViewModel
// type, so a page may show it in every configuration.
internal sealed class RunicDevelopmentOnlyRemovedException(Type viewModel) : InvalidOperationException(
    $"{viewModel.FullName} is development-only ([RunicDevelopmentOnly]), and this build turned development-only views off "
    + $"({RunicDevelopmentOnly.FeatureSwitch}=false; RunicDevelopmentOnlyViews=auto does so in optimized trimmed and NativeAOT publishes), "
    + "so its View is not in the application. Present it only when RunicDevelopmentOnly.IsSupported, or keep it: "
    + "publish with RunicDevelopmentOnlyViews=true, or publish a Debug build (Optimize not true).")
{
    internal Type ViewModel { get; } = viewModel;
}
