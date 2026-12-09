using Microsoft.CodeAnalysis;
using TUnit.Core;
using static RunicArtifex.Application.Views.Analyzers.Tests.AnalyzerHarness;

namespace RunicArtifex.Application.Views.Analyzers.Tests;

// The rules that compare a ViewModel or View with the rest of the application, the ReactiveUI adapter rule, and the
// warnings that the generator leaves to the analyzer (RAXBRIDGE013, 028, 034, 039): each with the generator's ID,
// severity and message (tools/RunicArtifex.Application.Views.Codegen).
public sealed class BridgeApplicationAnalyzerTests
{
    [Test]
    [Arguments("[RaxOperationRetirement(RaxOperationRetirement.Cancel)] public IRelayCommand SaveCommand { get; } = null!;",
        "RAXBRIDGE028", "MainViewModel.SaveCommand: RaxOperationRetirement applies only to a Bridge command that starts an operation (an asynchronous CommunityToolkit or ReactiveUI command); it has no effect here.")]
    [Arguments("[RaxOperationRetirement((RaxOperationRetirement)42)] public IAsyncRelayCommand SaveCommand { get; } = null!;",
        "RAXBRIDGE028", "MainViewModel.SaveCommand: 42 is not a RaxOperationRetirement value; the declaration is ignored.")]
    [Arguments("[RaxOperationClose(RaxOperationClose.Durable)] public int Total { get; }",
        "RAXBRIDGE039", "MainViewModel.Total: RaxOperationClose applies only to a Bridge command that starts an operation (an asynchronous CommunityToolkit or ReactiveUI command); it has no effect here.")]
    [Arguments("[RaxOperationClose((RaxOperationClose)9)] public ReactiveUI.ReactiveCommand<string, bool> SaveCommand { get; } = null!;",
        "RAXBRIDGE039", "MainViewModel.SaveCommand: 9 is not a RaxOperationClose value; the declaration is ignored.")]
    [Arguments("[RaxPresentationScoped] public int Total { get; }",
        "RAXBRIDGE034", "MainViewModel.Total: RaxPresentationScoped applies only to a Bridge command property or its CommunityToolkit [RelayCommand] method; it has no effect here.")]
    [Arguments("[RaxPresentationScoped] private void Reset() { }",
        "RAXBRIDGE034", "MainViewModel.Reset: RaxPresentationScoped applies only to a Bridge command property or its CommunityToolkit [RelayCommand] method; it has no effect here.")]
    public async Task ReportsTheGeneratorsWarningAtTheMember(string member, string id, string message)
    {
        var diagnostics = await AnalyzeAsync(AppSource(member));
        Require(diagnostics.Length == 1 && diagnostics[0].Id == id && Message(diagnostics[0]) == message
            && diagnostics[0].Severity == DiagnosticSeverity.Warning,
            $"{member}:{Environment.NewLine}{Describe(diagnostics)}");
        var line = diagnostics[0].Location.GetLineSpan();
        Require(line.Path == "App.cs" && line.StartLinePosition.Line == 15, $"{member}: reported at {line}");
        Require(diagnostics[0].Descriptor.HelpLinkUri.EndsWith("#" + id.ToLowerInvariant(), StringComparison.Ordinal),
            diagnostics[0].Descriptor.HelpLinkUri);
    }

    [Test]
    [Arguments("[RaxOperationRetirement(RaxOperationRetirement.Cancel)] public IAsyncRelayCommand SaveCommand { get; } = null!;")]
    [Arguments("[RaxOperationClose(RaxOperationClose.Durable)] public ReactiveUI.ReactiveCommand<string, bool> SaveCommand { get; } = null!;")]
    [Arguments("[RaxPresentationScoped] public IRelayCommand SaveCommand { get; } = null!;")]
    [Arguments("[RaxPresentationScoped] [RelayCommand] private void Save() { }")]
    [Arguments("public NavigationRegion<IPage> Content { get; } = null!;")]
    public async Task AcceptsDeclarationsThatReachTheirMember(string member)
    {
        var diagnostics = await AnalyzeAsync(AppSource(member), generated: member.Contains("[RelayCommand]", StringComparison.Ordinal)
            ? "partial class MainViewModel { public CommunityToolkit.Mvvm.Input.IRelayCommand SaveCommand => null!; }" : null);
        Require(diagnostics.IsEmpty, $"{member}:{Environment.NewLine}{Describe(diagnostics)}");
    }

    // A class declaration applies to the operations; a ViewModel without one is warned about at the class.
    [Test]
    public async Task ReportsAClassDeclarationWithoutOperations()
    {
        var source = AppSource("public IRelayCommand SaveCommand { get; } = null!;")
            .Replace("public sealed partial class MainViewModel", "[RaxOperationRetirement(RaxOperationRetirement.Drain)] public sealed partial class MainViewModel", StringComparison.Ordinal);
        var diagnostics = await AnalyzeAsync(source);
        Require(diagnostics.Length == 1 && diagnostics[0].Id == "RAXBRIDGE028"
            && Message(diagnostics[0]) == "MainViewModel: RaxOperationRetirement on the class applies to its operations (asynchronous Bridge commands), but it has none; it has no effect here.",
            Describe(diagnostics));
    }

    // A CommunityToolkit command that only generated code declares, with an attribute forwarded with [property: ...],
    // is reported at its [RelayCommand] method: the generator leaves the warning to the analyzer.
    [Test]
    public async Task ReportsAGeneratedCommandsWarningAtItsMethod()
    {
        var diagnostics = await AnalyzeAsync(AppSource("[RelayCommand] private void Save() { }"), generated: """
            partial class MainViewModel
            {
                [global::RunicArtifex.Application.Views.RaxOperationClose(global::RunicArtifex.Application.Views.RaxOperationClose.Cancel)]
                public CommunityToolkit.Mvvm.Input.IRelayCommand SaveCommand => null!;
            }
            """);
        Require(diagnostics.Length == 1 && diagnostics[0].Id == "RAXBRIDGE039"
            && Message(diagnostics[0]).StartsWith("MainViewModel.SaveCommand: RaxOperationClose applies only", StringComparison.Ordinal)
            && diagnostics[0].Location.SourceTree!.FilePath == "App.cs" && diagnostics[0].Location.GetLineSpan().StartLinePosition.Line == 15,
            Describe(diagnostics));
    }

    // A base class's declaration is reported for each ViewModel that inherits it, naming the declaring class.
    [Test]
    public async Task ReportsABaseClassDeclarationForTheViewModel()
    {
        var diagnostics = await AnalyzeAsync(AppSource("", """
            public abstract class ScreenBase : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                [RaxPresentationScoped] public virtual IRelayCommand RefreshCommand => null!;
                [RaxPresentationScoped] protected void Reset() { }
            }
            public sealed class ScreenViewModel : ScreenBase
            {
                public override IRelayCommand RefreshCommand => null!;
            }
            public sealed partial class ScreenView : RaxView<ScreenViewModel>;
            """));
        Require(diagnostics.Length == 1 && diagnostics[0].Id == "RAXBRIDGE034"
            && Message(diagnostics[0]) == "ScreenViewModel.Reset: RaxPresentationScoped applies only to a Bridge command property or its CommunityToolkit [RelayCommand] method; ScreenBase declares it on a member the Bridge does not expose; it has no effect here.",
            Describe(diagnostics));
    }

    [Test]
    public async Task ReportsAViewModelThatASlotAdmitsWithoutAView()
    {
        var diagnostics = await AnalyzeAsync(AppSource("""
                public NavigationRegion<IPage> Content { get; } = null!;
                [RaxViewContract("Side")] public IPage? Side { get; private set; }
            """, """
            public sealed class OrphanViewModel : IPage
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                public string Title { get; } = "";
            }
            // Derives from a ViewModel with a View, so that View presents it.
            public class BasePageViewModel : IPage { public event PropertyChangedEventHandler? PropertyChanged; public int Value { get; } }
            public sealed partial class BasePageView : RaxView<BasePageViewModel>;
            public sealed class DerivedPageViewModel : BasePageViewModel;
            // The Side slot's contract: each ViewModel it admits has a View of it (RAXBRIDGE006 otherwise).
            [RaxViewContract("Side")] public sealed partial class SidePageView : RaxView<PageViewModel>;
            [RaxViewContract("Side")] public sealed partial class SideBasePageView : RaxView<BasePageViewModel>;
            """));
        Require(diagnostics.Select(Message).Order(StringComparer.Ordinal).SequenceEqual([
                "MainViewModel.Content: App.OrphanViewModel is assignable to IPage but has no Runic Artifex View, so pushing it to this navigation region throws NotSupportedException at runtime. Add 'public sealed partial class OrphanView : RaxView<OrphanViewModel>;', or suppress RAXBRIDGE013 with NoWarn if it is never presented here.",
                "MainViewModel.Side: App.OrphanViewModel is assignable to IPage but has no Runic Artifex View with contract 'Side', so presenting it in this slot throws NotSupportedException at runtime. Add 'public sealed partial class OrphanView : RaxView<OrphanViewModel>;' with [RaxViewContract(\"Side\")], or suppress RAXBRIDGE013 with NoWarn if it is never presented here.",
            ]) && diagnostics.All(diagnostic => diagnostic.Id == "RAXBRIDGE013" && diagnostic.Severity == DiagnosticSeverity.Warning
                && diagnostic.Location.SourceTree!.GetText().ToString().Substring(diagnostic.Location.SourceSpan.Start).StartsWith("OrphanViewModel", StringComparison.Ordinal)),
            Describe(diagnostics));
    }

    // A slot type that the Window's ViewModel also implements, or that admits more than eight ViewModels without a View,
    // names no ViewModel meant for it.
    [Test]
    [Arguments(2, "public IPage? Page { get; private set; }", true)]
    [Arguments(9, "public IPage? Page { get; private set; }", false)]
    public async Task ReportsOnlySlotsMeantForTheViewModel(int orphans, string member, bool reported)
    {
        var types = string.Concat(Enumerable.Range(0, orphans).Select(index =>
            $"public sealed class Orphan{index}ViewModel : IPage {{ public event PropertyChangedEventHandler? PropertyChanged; public string Title {{ get; }} = \"\"; }}\n"));
        var diagnostics = await AnalyzeAsync(AppSource(member, types));
        Require(diagnostics.Length == (reported ? orphans : 0) && diagnostics.All(diagnostic => diagnostic.Id == "RAXBRIDGE013"), Describe(diagnostics));
        var window = await AnalyzeAsync(AppSource(member, types)
            .Replace("public sealed partial class MainViewModel : INotifyPropertyChanged", "public sealed partial class MainViewModel : IPage", StringComparison.Ordinal)
            .Replace("public int Count { get; set; }", "public int Count { get; set; } public string Title { get; } = \"\";", StringComparison.Ordinal));
        Require(window.IsEmpty, Describe(window));
    }

    [Test]
    public async Task ASuppressedWarningIsNotReported()
    {
        var diagnostics = await AnalyzeAsync(AppSource("""
            #pragma warning disable RAXBRIDGE034
                [RaxPresentationScoped] public int Total { get; }
            #pragma warning restore RAXBRIDGE034
            """));
        Require(diagnostics.IsEmpty, Describe(diagnostics));
    }

    [Test]
    public async Task ReportsAReactiveUiMemberWithoutItsAdapter()
    {
        const string members = """
                public ReactiveUI.ReactiveCommand<string, bool> SaveCommand { get; } = null!;
                public ReactiveUI.Binding.Reactive.Interaction<string, bool> Confirm { get; } = new();
            """;
        var none = await AnalyzeAsync(AppSource(members), adapter: null);
        Require(none.Select(Message).Order(StringComparer.Ordinal).SequenceEqual([
                "MainViewModel.Confirm is a ReactiveUI interaction, but the project references no Runic Artifex ReactiveUI adapter, whose helpers the generated Bridge calls. Reference RunicArtifex.Application.Views.ReactiveUI.Reactive.",
                "MainViewModel.SaveCommand is a ReactiveUI command, but the project references no Runic Artifex ReactiveUI adapter, whose helpers the generated Bridge calls. Reference RunicArtifex.Application.Views.ReactiveUI, or RunicArtifex.Application.Views.ReactiveUI.Reactive for ReactiveUI's System.Reactive flavor.",
            ]) && none.All(diagnostic => diagnostic.Id == "RAXBRIDGE025" && diagnostic.Severity == DiagnosticSeverity.Error),
            Describe(none));
        var other = await AnalyzeAsync(AppSource(members));
        Require(other.Length == 1 && Message(other[0]) == "MainViewModel.Confirm is a System.Reactive ReactiveUI interaction, but the project references RunicArtifex.Application.Views.ReactiveUI, which uses ReactiveUI.Primitives. Use one ReactiveUI flavor: reference RunicArtifex.Application.Views.ReactiveUI.Reactive instead, or declare the interaction with the ReactiveUI.Primitives ReactiveUI.Binding interface.",
            Describe(other));
        var same = await AnalyzeAsync(AppSource(members), adapter: ReactiveAdapter);
        Require(same.IsEmpty, Describe(same));
    }

    [Test]
    public async Task ReportsASecondViewWithTheSameContract()
    {
        var diagnostics = await AnalyzeAsync(AppSource("", """
            [RaxViewContract("Compact")] public sealed partial class CompactPageView : RaxView<PageViewModel>;
            [RaxViewContract("compact")] public sealed partial class SmallPageView : RaxView<PageViewModel>;
            public sealed partial class OtherPageView : RaxView<PageViewModel>;
            """));
        Require(diagnostics.Select(Message).Order(StringComparer.Ordinal).SequenceEqual([
                "App.OtherPageView: App.PageViewModel already has a Runic Artifex View with contract 'default'.",
                "App.SmallPageView: App.PageViewModel already has a Runic Artifex View with contract 'compact'.",
            ]) && diagnostics.All(diagnostic => diagnostic.Id == "RAXBRIDGE006"),
            Describe(diagnostics));
    }

    [Test]
    public async Task ReportsViewModelNamesThatCollide()
    {
        var diagnostics = await AnalyzeAsync(AppSource("", """
            namespace Other
            {
                public sealed class PageViewModel : INotifyPropertyChanged
                {
                    public event PropertyChangedEventHandler? PropertyChanged;
                    public int Value { get; }
                }
                public sealed partial class OtherPageView : RaxView<PageViewModel>;
            }
            """).Replace("namespace App;", "namespace App {", StringComparison.Ordinal)
            .Replace("public sealed record Row(string Id, string Name);", "public sealed record Row(string Id, string Name); }", StringComparison.Ordinal));
        Require(diagnostics.Length == 1 && diagnostics[0].Id == "RAXBRIDGE004"
            && Message(diagnostics[0]) == "Bridge ViewModel names must be unique within an application: App.PageViewModel and Other.PageViewModel both use 'Page'.",
            Describe(diagnostics));
    }

    // The generated files are unique ignoring case: a ViewModel's types.ts is the named types' module, and two Views
    // whose full names differ only in case write the same View partial.
    [Test]
    public async Task ReportsGeneratedFilesThatCollide()
    {
        var types = await AnalyzeAsync(AppSource("", """
            public sealed class TypesViewModel : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                public int Value { get; }
            }
            public sealed partial class TypesView : RaxView<TypesViewModel>;
            """));
        Require(types.Length == 1 && types[0].Id == "RAXBRIDGE004"
            && Message(types[0]) == "generated file 'types.ts' would be written by App.TypesViewModel and the generated named types. Rename one type.",
            Describe(types));
        var views = await AnalyzeAsync(AppSource("", "[RaxViewContract(\"Compact\")] public sealed partial class pageView : RaxView<PageViewModel>;"));
        Require(views.Length == 1 && views[0].Id == "RAXBRIDGE004"
            && Message(views[0]) == "generated file 'App.PageView.View.g.cs' would be written by App.PageView and App.pageView. Rename one type.",
            Describe(views));
    }

    [Test]
    public async Task ReportsPresentationKindsThatCollide()
    {
        var diagnostics = await AnalyzeAsync(AppSource("", """
            [RaxViewContract("Side")] public sealed partial class SidePageView : RaxView<PageViewModel>;
            public sealed class PageSideViewModel : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                public int Value { get; }
            }
            public sealed partial class PageSideView : RaxView<PageSideViewModel>;
            """));
        Require(diagnostics.Length == 1 && diagnostics[0].Id == "RAXBRIDGE004"
            && Message(diagnostics[0]) == "Bridge presentation kinds must be unique across ViewModels and View contracts: 'pageSide' is used by SidePageView and PageSideView.",
            Describe(diagnostics));
    }

    [Test]
    [Arguments("public NavigationRegion<IOther> Content { get; } = null!;",
        "RAXBRIDGE008", "MainViewModel.Content: no ViewModel with a registered View is a IOther, so the NavigationRegion slot can present nothing.")]
    [Arguments("[RaxRegionCollection(typeof(IOther))] public NavigationSelection Documents { get; } = null!;",
        "RAXBRIDGE070", "MainViewModel.Documents: no ViewModel with a registered View is a IOther, so the region collection can present nothing.")]
    [Arguments("public IReadOnlyList<IOther> Others { get; } = [];",
        "RAXBRIDGE008", "MainViewModel.Others: a ViewModel collection needs a specific item interface or base class with a registered View.")]
    [Arguments("public IReadOnlyList<object> Items { get; } = [];",
        "RAXBRIDGE008", "MainViewModel.Items: a ViewModel collection needs a specific item interface or base class with a registered View.")]
    [Arguments("[RaxViewContract(\"Wide\")] public IPage? Page { get; private set; }",
        "RAXBRIDGE006", "MainViewModel.Page: no PageViewModel View has contract 'Wide'.")]
    [Arguments("[RaxViewContract(\"wide-page\")] public IPage? Page { get; private set; }",
        "RAXBRIDGE006", "MainViewModel.Page: a View contract must contain only letters and digits and start with a letter.")]
    public async Task ReportsContentThatNoViewPresents(string member, string id, string message)
    {
        var diagnostics = await AnalyzeAsync(AppSource(member, "public interface IOther : INotifyPropertyChanged;"));
        Require(diagnostics.Length == 1 && diagnostics[0].Id == id && Message(diagnostics[0]) == message
            && diagnostics[0].Severity == DiagnosticSeverity.Error, $"{member}:{Environment.NewLine}{Describe(diagnostics)}");
    }
}

// The generator leaves BridgeDiagnosticCodes.AnalyzerWarnings to the analyzer (--analyzer-warnings), so the analyzer
// reports exactly those warnings: one more there would be reported by no one, one more here twice.
public sealed class AnalyzerWarningOwnershipTests
{
    [Test]
    public async Task TheAnalyzerReportsTheWarningsTheGeneratorLeavesToIt()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RunicArtifexSdk.Core.slnx"))) directory = directory.Parent;
        Require(directory is not null, "The repository root was not found.");
        var program = await File.ReadAllTextAsync(Path.Combine(directory!.FullName, "tools", "RunicArtifex.Application.Views.Codegen", "Program.cs"));
        var constants = System.Text.RegularExpressions.Regex.Matches(program, @"internal const string (\w+) = ""(RAXBRIDGE\d+)"";")
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        var owned = System.Text.RegularExpressions.Regex.Match(program, @"AnalyzerWarnings = \[([^\]]*)\]").Groups[1].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(name => constants[name]).Order().ToArray();
        var warnings = new BridgeShapeAnalyzer().SupportedDiagnostics.Where(rule => rule.DefaultSeverity == DiagnosticSeverity.Warning)
            .Select(rule => rule.Id).Order().ToArray();
        Require(owned.Length > 0 && owned.SequenceEqual(warnings), $"Generator: {string.Join(", ", owned)}; analyzer: {string.Join(", ", warnings)}");
    }
}
