using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

// #1320: explicit publication ([RaxPublication(RaxPublicationMode.Explicit)]) on an assembly or a ViewModel class, the
// class's declaration winning over the assembly's, [RaxSharedClient] members counting as included, RAXBRIDGE077 and
// RAXBRIDGE078, and the default contract unchanged. PublicationTests drives a generated explicit Bridge.
internal sealed partial class CodegenDiagnosticsTests
{
    // Members the generator rejects when it publishes them: an unsupported collection (RAXBRIDGE003) and a command whose
    // client member is reserved (RAXBRIDGE004). Unpublished, they are never inspected.
    private const string UnpublishableMembers = """
            public HashSet<string> Tags { get; } = [];
            public IRelayCommand NewCommand { get; } = new RelayCommand(() => { });
        """;

    [Test]
    public async Task ExplicitPublicationPublishesOnlyIncludedMembersAsync()
    {
        var generator = GeneratorPath();
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-publication-{Guid.NewGuid():N}");
        try
        {
            // The assembly is explicit; Imports follows it, Legacy returns to the default, Results implements a shared
            // client, and Panel is explicit on its own base class.
            var (exitCode, output, directory) = await RunGeneratorAsync(generator, temporaryRoot, "ExplicitAssembly", Preamble.Replace(
                "namespace Fixture;", "[assembly: RaxPublication(RaxPublicationMode.Explicit)]\nnamespace Fixture;", StringComparison.Ordinal) + $$"""
                public sealed class ImportsViewModel : FixtureModel
                {
                    [RaxInclude] public string Title { get; set; } = "";
                    [RaxInclude] public IRelayCommand<string> RenameCommand { get; } = new RelayCommand<string>(_ => { });
                    public IReadOnlyList<string> Imported { get; } = [];
                    public bool ShowSkipped => false;
                    public IRelayCommand ShowHelpCommand { get; } = new RelayCommand(() => { });
                {{UnpublishableMembers}}
                }
                [RaxPublication(RaxPublicationMode.Implicit)]
                public sealed class LegacyViewModel : FixtureModel
                {
                    public int Count { get; set; }
                    public IReadOnlyList<string> Imported { get; } = [];
                }
                [RaxSharedClient]
                public interface IResultPage { string Heading { get; } IRelayCommand RefreshCommand { get; } }
                public sealed class ResultsViewModel : FixtureModel, IResultPage
                {
                    public string Heading => "";
                    public IRelayCommand RefreshCommand { get; } = new RelayCommand(() => { });
                    public string Footer => "";
                }
                [RaxPublication(RaxPublicationMode.Explicit)]
                public abstract class ExplicitModel : FixtureModel;
                public sealed class PanelViewModel : ExplicitModel
                {
                    [RaxInclude] public string Caption => "";
                    public string Hidden => "";
                }
                public sealed partial class ImportsWindow : RaxWindow<ImportsViewModel>;
                public sealed partial class LegacyView : RaxView<LegacyViewModel>;
                public sealed partial class ResultsView : RaxView<ResultsViewModel>;
                public sealed partial class PanelView : RaxView<PanelViewModel>;
                """).ConfigureAwait(false);
            Require(exitCode == 0 && !output.Contains("RAXBRIDGE", StringComparison.Ordinal),
                $"The generator did not accept explicit publication without diagnostics.\n{output}");
            var typescript = Path.Combine(directory, "ts");
            var imports = GeneratedClientSource.Read(typescript, "imports");
            Require(imports.Contains("  readonly title: string;", StringComparison.Ordinal)
                    && imports.Contains("setTitle(value: string)", StringComparison.Ordinal)
                    && imports.Contains("rename(input: string)", StringComparison.Ordinal)
                    && imports.Contains("canRename(input: string)", StringComparison.Ordinal)
                    && Lacks(imports, "imported", "showSkipped", "showHelp", "ShowHelp", "tags", "new("),
                $"An explicit ViewModel's client is not its [RaxInclude] members.\n{imports}");
            var bridge = File.ReadAllText(Path.Combine(directory, "cs", "Fixture.ImportsViewModel.Bridge.g.cs"));
            Require(bridge.Contains("Title", StringComparison.Ordinal) && bridge.Contains("RenameCommand", StringComparison.Ordinal)
                    && Lacks(bridge, "Imported", "ShowSkipped", "ShowHelpCommand", "Tags", "NewCommand"),
                $"An explicit ViewModel's Bridge reads a member its contract omits.\n{bridge}");
            var legacy = GeneratedClientSource.Read(typescript, "legacy");
            Require(legacy.Contains("  readonly count: number;", StringComparison.Ordinal) && legacy.Contains("  readonly imported: readonly string[];", StringComparison.Ordinal),
                $"[RaxPublication(Implicit)] on the class did not win over the assembly's explicit mode.\n{legacy}");
            var results = GeneratedClientSource.Read(typescript, "results");
            var shared = GeneratedClientSource.Read(typescript, "resultPage");
            Require(results.Contains("  readonly heading: string;", StringComparison.Ordinal) && results.Contains("refresh()", StringComparison.Ordinal)
                    && !results.Contains("footer", StringComparison.Ordinal)
                    && shared.Contains("  readonly heading: string;", StringComparison.Ordinal) && shared.Contains("refresh()", StringComparison.Ordinal),
                $"A [RaxSharedClient] interface's members were not published in explicit mode.\n{results}\n{shared}");
            var panel = GeneratedClientSource.Read(typescript, "panel");
            Require(panel.Contains("  readonly caption: string;", StringComparison.Ordinal) && !panel.Contains("hidden", StringComparison.Ordinal),
                $"[RaxPublication] on a base class did not apply to the ViewModel deriving from it.\n{panel}");
        }
        finally
        {
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    // The default mode generates what it generated before the attribute existed: the same ViewModel without a declaration,
    // with [RaxPublication(Implicit)], and in explicit mode with every member included, has one client and one Bridge.
    [Test]
    public async Task PublicationModesKeepTheDefaultContractAsync()
    {
        var generator = GeneratorPath();
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-publication-default-{Guid.NewGuid():N}");
        try
        {
            async Task<(string Client, string Bridge)> Generate(string name, string attribute, string include, string? includeLines = null)
            {
                var cs = await GenerateValidAsync(generator, temporaryRoot, name, Preamble + $$"""
                    {{attribute}}
                    public sealed class EditorViewModel : FixtureModel
                    {
                        {{include}} public string Title { get; set; } = "";
                        {{includeLines ?? include}} public IReadOnlyList<string> Lines { get; } = [];
                        {{include}} public IRelayCommand<string> RenameCommand { get; } = new RelayCommand<string>(_ => { });
                        {{include}} public IAsyncRelayCommand SaveCommand { get; } = new AsyncRelayCommand(() => System.Threading.Tasks.Task.CompletedTask);
                        [RaxIgnore] public object? NativeOnly { get; set; }
                    }
                    public sealed partial class EditorWindow : RaxWindow<EditorViewModel>;
                    """).ConfigureAwait(false);
                return (GeneratedClientSource.Read(Path.Combine(Path.GetDirectoryName(cs)!, "ts"), "editor"),
                    File.ReadAllText(Path.Combine(cs, "Fixture.EditorViewModel.Bridge.g.cs")));
            }
            var unmarked = await Generate("PublicationUnmarked", "", "").ConfigureAwait(false);
            var implicitMode = await Generate("PublicationImplicit", "[RaxPublication(RaxPublicationMode.Implicit)]", "").ConfigureAwait(false);
            var explicitMode = await Generate("PublicationExplicit", "[RaxPublication(RaxPublicationMode.Explicit)]", "[RaxInclude]").ConfigureAwait(false);
            // Leaving one member out changes the contract fingerprint, which the client and the Bridge carry.
            var fewer = await Generate("PublicationExplicitFewer", "[RaxPublication(RaxPublicationMode.Explicit)]", "[RaxInclude]", "").ConfigureAwait(false);
            Require(unmarked.Client.Contains("  readonly title: string;", StringComparison.Ordinal) && !unmarked.Client.Contains("nativeOnly", StringComparison.Ordinal),
                $"The default ViewModel's client is not its public members.\n{unmarked.Client}");
            Require(unmarked == implicitMode, "[RaxPublication(Implicit)] changed the generated client or Bridge.");
            Require(unmarked == explicitMode, "Explicit publication with every member included differs from the default.");
            static string Fingerprint(string client) =>
                System.Text.RegularExpressions.Regex.Match(client, "const bridgeContract = \"Fixture.EditorViewModel:([0-9A-F]{64})\"").Groups[1].Value;
            Require(Fingerprint(explicitMode.Client).Length == 64 && Fingerprint(fewer.Client).Length == 64
                    && Fingerprint(fewer.Client) != Fingerprint(explicitMode.Client)
                    && fewer.Bridge.Contains(Fingerprint(fewer.Client), StringComparison.Ordinal) && !fewer.Client.Contains("readonly lines", StringComparison.Ordinal),
                $"Leaving a member out of explicit publication did not change the contract fingerprint.\n{fewer.Client}");
        }
        finally
        {
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    // RAXBRIDGE077: [RaxInclude] with [RaxIgnore], also through an overridden property, is a located error in either
    // mode. RAXBRIDGE078: [RaxInclude] where the Bridge publishes nothing is a located warning that leaves the contract
    // as it is.
    [Test]
    public async Task PublicationDeclarationsAreReportedAsync()
    {
        var generator = GeneratorPath();
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-publication-diagnostics-{Guid.NewGuid():N}");
        try
        {
            const string Contradiction = Preamble + """
                public abstract class IgnoringModel : FixtureModel
                {
                    [RaxIgnore] public virtual string Note { get; set; } = "";
                }
                public sealed class ContradictionViewModel : IgnoringModel
                {
                    [RaxInclude, RaxIgnore] public string Title { get; set; } = "";
                    [RaxInclude] public override string Note { get; set; } = "";
                    public int Count { get; set; }
                }
                public sealed partial class ContradictionWindow : RaxWindow<ContradictionViewModel>;
                [RaxPublication(RaxPublicationMode.Explicit)]
                public sealed class ExplicitContradictionViewModel : FixtureModel
                {
                    [RaxInclude] public int Count { get; set; }
                    [RaxIgnore, RaxInclude] public string Title { get; set; } = "";
                }
                public sealed partial class ExplicitContradictionView : RaxView<ExplicitContradictionViewModel>;
                """;
            var (exitCode, output, directory) = await RunGeneratorAsync(generator, temporaryRoot, "IncludeIgnored", Contradiction).ConfigureAwait(false);
            int Line(string source, string declaration) => source[..source.IndexOf(declaration, StringComparison.Ordinal)].Count(character => character == '\n') + 1;
            bool ErrorAt(string declaration, string message) => output.Split('\n').Any(text =>
                text.StartsWith($"{Path.Combine(directory, "Fixture.cs")}({Line(Contradiction, declaration)},", StringComparison.Ordinal)
                && text.Contains(": error RAXBRIDGE077: " + message, StringComparison.Ordinal)
                && text.TrimEnd().EndsWith($" See {HelpLink("RAXBRIDGE077")}", StringComparison.Ordinal));
            // Each ViewModel reports its first problem.
            Require(exitCode != 0
                    && ErrorAt("[RaxInclude, RaxIgnore] public string Title", "ContradictionViewModel.Title: [RaxInclude] and [RaxIgnore] contradict each other")
                    && ErrorAt("[RaxIgnore, RaxInclude] public string Title", "ExplicitContradictionViewModel.Title: [RaxInclude] and [RaxIgnore] contradict each other"),
                $"[RaxInclude] with [RaxIgnore] was not reported as located RAXBRIDGE077 errors.\n{output}");
            var (_, overridden, _) = await RunGeneratorAsync(generator, temporaryRoot, "IncludeIgnoredOverride", Contradiction
                .Replace("[RaxInclude, RaxIgnore] public string Title", "public string Title", StringComparison.Ordinal)
                .Replace("[RaxIgnore, RaxInclude] public string Title", "public string Title", StringComparison.Ordinal)).ConfigureAwait(false);
            Require(overridden.Contains("error RAXBRIDGE077: ContradictionViewModel.Note: [RaxInclude] and [RaxIgnore]", StringComparison.Ordinal),
                $"[RaxInclude] on an override of a [RaxIgnore] property was not RAXBRIDGE077.\n{overridden}");

            const string Unpublishable = Preamble + """
                public abstract class SharedModel : FixtureModel
                {
                    [RaxInclude] public string Inherited { get; set; } = "";
                    [RaxInclude] public virtual string Overridden { get; set; } = "";
                }
                [RaxPublication(RaxPublicationMode.Explicit)]
                public sealed class UnpublishableViewModel : SharedModel
                {
                    [RaxInclude] public string Title { get; set; } = "";
                    public override string Overridden { get; set; } = "";
                    [RaxInclude] public static string Shared { get; set; } = "";
                    [RaxInclude] private string Secret { get; set; } = "";
                    [RaxInclude] public string this[int index] => "";
                    [RaxInclude] public string Field = "";
                    public string Read() => Secret;
                }
                public sealed partial class UnpublishableWindow : RaxWindow<UnpublishableViewModel>;
                """;
            var (published, warningsOutput, warningsDirectory) = await RunGeneratorAsync(generator, temporaryRoot, "IncludeUnpublishable", Unpublishable).ConfigureAwait(false);
            var warnings = warningsOutput.Split('\n').Where(text => text.Contains("warning RAXBRIDGE078:", StringComparison.Ordinal)).ToArray();
            bool WarningAt(string declaration, string message) => warnings.Any(text =>
                text.StartsWith($"{Path.Combine(warningsDirectory, "Fixture.cs")}({Line(Unpublishable, declaration)},", StringComparison.Ordinal)
                && text.Contains(message, StringComparison.Ordinal)
                && text.TrimEnd().EndsWith($" See {HelpLink("RAXBRIDGE078")}", StringComparison.Ordinal));
            Require(published == 0 && warnings.Length == 5
                    && WarningAt("[RaxInclude] public static string Shared", "UnpublishableViewModel.Shared: [RaxInclude] has no effect here: only a public instance property is published.")
                    && WarningAt("[RaxInclude] private string Secret", "UnpublishableViewModel.Secret: [RaxInclude] has no effect here: only a public instance property is published.")
                    && WarningAt("[RaxInclude] public string this[int index]", "UnpublishableViewModel.Item: [RaxInclude] has no effect here: an indexer is not published.")
                    // A PDB has no location for a field, so its warning points at the class.
                    && WarningAt("public sealed class UnpublishableViewModel", "UnpublishableViewModel.Field: [RaxInclude] has no effect here: a field is not published")
                    && WarningAt("[RaxInclude] public string Inherited", "UnpublishableViewModel.Inherited: [RaxInclude] has no effect here: SharedModel declares it"),
                $"[RaxInclude] where the Bridge publishes nothing was not reported as five located RAXBRIDGE078 warnings.\n{warningsOutput}");
            // The override inherits the base property's [RaxInclude]; the warnings leave the contract as it is.
            var client = GeneratedClientSource.Read(Path.Combine(warningsDirectory, "ts"), "unpublishable");
            Require(client.Contains("  readonly title: string;", StringComparison.Ordinal) && client.Contains("  readonly overridden: string;", StringComparison.Ordinal)
                    && Lacks(client, "readonly inherited", "readonly shared", "readonly secret", "readonly field"),
                $"The explicit ViewModel's client is not its published members.\n{client}");
        }
        finally
        {
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    private static bool Lacks(string text, params string[] members) =>
        members.All(member => !text.Contains(member, StringComparison.Ordinal));

    private static string GeneratorPath()
    {
        var configuration = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>(
            typeof(CodegenDiagnosticsTests).Assembly)?.Configuration ?? "Release";
        return Path.Combine(FindWorkspaceRoot(), "tools", "RunicArtifex.Application.Views.Codegen", "bin", configuration, "net10.0", "BridgeCodegen.dll");
    }
}
