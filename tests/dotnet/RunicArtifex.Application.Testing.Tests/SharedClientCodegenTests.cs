using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

// [RaxSharedClient] (#839): the generated shared client, and RAXBRIDGE036 when an implementing ViewModel no longer
// publishes the interface's members alike or the interface cannot have a shared client.
internal sealed partial class CodegenDiagnosticsTests
{
    private const string SharedPreamble = Preamble + """
        public sealed record ResultRow(string Id, string Label);

        """;

    [Test]
    public async Task SharedClientsAreGeneratedAndDriftIsReportedAsync()
    {
        var root = FindWorkspaceRoot();
        var configuration = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyConfigurationAttribute>(
            typeof(CodegenDiagnosticsTests).Assembly)?.Configuration ?? "Release";
        var generator = Path.Combine(root, "tools", "RunicArtifex.Application.Views.Codegen", "bin", configuration, "net10.0", "BridgeCodegen.dll");
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-shared-{Guid.NewGuid():N}");
        try
        {
            // The name comes from the interface without its leading I; a get-only interface member has no setter in the
            // shared client even where a ViewModel can set it, and a member only one ViewModel has stays its own.
            var valid = await GenerateValidAsync(generator, temporaryRoot, "SharedValid", SharedPreamble + """
                [RaxSharedClient]
                public interface IResultPage
                {
                    IReadOnlyList<ResultRow> Rows { get; }
                    string Title { get; }
                    IRelayCommand<string> RunActionCommand { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public IReadOnlyList<ResultRow> Rows { get; } = [];
                    public string Title { get; set; } = "";
                    public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });
                    public int Open { get; } = 0;
                }
                public sealed class InvoicesViewModel : FixtureModel, IResultPage
                {
                    public IReadOnlyList<ResultRow> Rows { get; } = [];
                    public string Title => "";
                    public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });
                }
                public sealed class PlainViewModel : FixtureModel
                {
                    public string Title => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                public sealed partial class InvoicesView : RaxView<InvoicesViewModel>;
                public sealed partial class PlainWindow : RaxWindow<PlainViewModel>;
                """).ConfigureAwait(false);
            var typescript = Path.Combine(Path.GetDirectoryName(valid)!, "ts");
            var shared = GeneratedClientSource.Read(typescript, "resultPage");
            var orders = GeneratedClientSource.Read(typescript, "orders");
            var plain = GeneratedClientSource.Read(typescript, "plain");
            Require(shared.Contains("export interface ResultPageState {", StringComparison.Ordinal)
                    && shared.Contains("  readonly rows: readonly ResultRow[];", StringComparison.Ordinal)
                    && shared.Contains("  readonly title: string;", StringComparison.Ordinal)
                    && shared.Contains("export interface ResultPageClient extends ViewClient<ResultPageState> {", StringComparison.Ordinal)
                    && shared.Contains("  runAction(input: string): Promise<ResultPageState>;", StringComparison.Ordinal)
                    && shared.Contains("  canRunAction(input: string): Promise<boolean>;", StringComparison.Ordinal)
                    && shared.Contains("  readonly kind: \"invoices\" | \"orders\";", StringComparison.Ordinal)
                    && shared.Contains("  connect(): Promise<ResultPageClient>;", StringComparison.Ordinal)
                    && shared.Contains("export const resultPageKinds: readonly ResultPagePageReference[\"kind\"][] = [\"invoices\", \"orders\"];", StringComparison.Ordinal)
                    && !shared.Contains("setTitle", StringComparison.Ordinal) && !shared.Contains("readonly open:", StringComparison.Ordinal),
                $"The shared client is not the members the implementing ViewModels share.\n{shared}");
            Require(orders.Contains("export interface OrdersPageReference extends ResultPagePageReference {", StringComparison.Ordinal)
                    && orders.Contains("  readonly [sharedPageReferences]?: ResultPagePageReference;", StringComparison.Ordinal)
                    && orders.Contains("import type { ResultPagePageReference } from \"./resultPage.js\";", StringComparison.Ordinal)
                    && orders.Contains("setTitle(value: string): Promise<OrdersState>;", StringComparison.Ordinal),
                $"An implementing ViewModel's page reference does not extend the shared one.\n{orders}");
            Require(!plain.Contains("sharedPageReferences", StringComparison.Ordinal) && !plain.Contains("resultPage", StringComparison.Ordinal)
                    && plain.Contains("export interface PlainPageReference {", StringComparison.Ordinal),
                $"A ViewModel without a shared client changed.\n{plain}");

            // Three ViewModels implement IResultPage; the one that differs from the other two is reported.
            const string Interface = """
                [RaxSharedClient]
                public interface IResultPage
                {
                    string Title { get; }
                    IRelayCommand<string> RunActionCommand { get; }
                }

                """;
            string Implementer(string name, string title = "public string Title => \"\";",
                string command = "public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });") => $$"""
                public sealed class {{name}}ViewModel : FixtureModel, IResultPage
                {
                    {{title}}
                    {{command}}
                }
                public sealed partial class {{name}}View : RaxView<{{name}}ViewModel>;

                """;
            await RejectSharedAt(generator, temporaryRoot, "SharedWireName", Interface + Implementer("Orders") + Implementer("Invoices")
                + Implementer("Quotes", title: "[System.Text.Json.Serialization.JsonPropertyName(\"heading\")] public string Title => \"\";"),
                "[System.Text.Json.Serialization.JsonPropertyName(\"heading\")] public string Title",
                "QuotesViewModel.Title: every ViewModel that implements IResultPage.Title of the shared client ResultPage must publish it alike, but QuotesViewModel's client has `readonly heading: string;` where InvoicesViewModel and OrdersViewModel's clients have `readonly title: string;`").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedCommandFailure", SharedPreamble.Replace("public sealed record ResultRow", "public sealed record Refused(string Reason);\npublic sealed record ResultRow", StringComparison.Ordinal)
                    + Interface + Implementer("Orders") + Implementer("Invoices")
                    + Implementer("Quotes", command: "[RaxFailure(typeof(Refused))] public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });"),
                "[RaxFailure(typeof(Refused))] public IRelayCommand<string> RunActionCommand",
                "QuotesViewModel's client has `runAction(input: string): Promise<BridgeOutcome<ResultPageState, Refused>>;` where InvoicesViewModel and OrdersViewModel's clients have `runAction(input: string): Promise<ResultPageState>;`",
                prefix: false).ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedExplicit", Interface + Implementer("Orders") + """
                public sealed class InvoicesViewModel : FixtureModel, IResultPage
                {
                    string IResultPage.Title => "";
                    public string Heading => "";
                    public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });
                }
                public sealed partial class InvoicesView : RaxView<InvoicesViewModel>;
                """, "string IResultPage.Title",
                "InvoicesViewModel implements IResultPage.Title of the shared client ResultPage, but implements it explicitly, which the Bridge does not publish; implement it with a public property.").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedIgnored", Interface + Implementer("Orders")
                + Implementer("Invoices", title: "[RaxIgnore] public string Title => \"\";"), "[RaxIgnore] public string Title",
                "InvoicesViewModel implements IResultPage.Title of the shared client ResultPage, but marks Title [RaxIgnore].").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedInherited", Interface + Implementer("Orders") + """
                public abstract class PageBase : FixtureModel
                {
                    public string Title => "";
                }
                public sealed class InvoicesViewModel : PageBase, IResultPage
                {
                    public IRelayCommand<string> RunActionCommand { get; } = new RelayCommand<string>(_ => { });
                }
                public sealed partial class InvoicesView : RaxView<InvoicesViewModel>;
                """, "public sealed class InvoicesViewModel",
                "InvoicesViewModel implements IResultPage.Title of the shared client ResultPage, but inherits it from PageBase, and the Bridge publishes only properties the ViewModel class declares.").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedNullability", """
                [RaxSharedClient]
                public interface IResultPage
                {
                    string? Title { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public string Title => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """, "public string Title",
                "OrdersViewModel.Title is string, but IResultPage.Title of the shared client ResultPage is string?. Declare the same nullability.").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedViewRequest", """
                [RaxSharedClient]
                public interface IResultPage
                {
                    ViewRequest<string> Focus { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public ViewRequest<string> Focus { get; } = new();
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """, "public ViewRequest<string> Focus",
                "OrdersViewModel.Focus: IResultPage.Focus of the shared client ResultPage is a view request, which a shared client does not include. Remove it from the interface.").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedGeneric", """
                [RaxSharedClient]
                public interface IResultPage<T>
                {
                    T Title { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage<string>
                {
                    public string Title => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """, "public interface IResultPage<T>",
                "IResultPage: a [RaxSharedClient] interface cannot be generic").ConfigureAwait(false);
            await RejectSharedAt(generator, temporaryRoot, "SharedName", """
                [RaxSharedClient(Name = "Result-Page")]
                public interface IResultPage
                {
                    string Title { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public string Title => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """, "public interface IResultPage",
                "IResultPage: the shared client name 'Result-Page' must contain only letters and digits and start with a letter.").ConfigureAwait(false);
            // The generator reports what .NET tells (Notes cannot be collected); once it has none, the emitter compares the
            // clients (Quotes differs from the others), at the member that differs (R7 G6).
            var twoDrifts = await GenerateAsync(generator, temporaryRoot, "SharedTwoDrifts", SharedPreamble + Interface + Implementer("Orders")
                + Implementer("Invoices") + Implementer("Quotes", title: "[System.Text.Json.Serialization.JsonPropertyName(\"heading\")] public string Title => \"\";")
                + Implementer("Notes", title: "public string? Title => null;")).ConfigureAwait(false);
            Require(twoDrifts.Contains("NotesViewModel.Title is string?, but IResultPage.Title of the shared client ResultPage is string.", StringComparison.Ordinal),
                $"The build did not report the ViewModel that cannot be collected.\n{twoDrifts}");
            var quotesSource = SharedPreamble + Interface + Implementer("Orders") + Implementer("Invoices")
                + Implementer("Quotes", title: "[System.Text.Json.Serialization.JsonPropertyName(\"heading\")] public string Title => \"\";") + Implementer("Notes");
            var drift = await GenerateAsync(generator, temporaryRoot, "SharedDrift", quotesSource).ConfigureAwait(false);
            var quotesLine = quotesSource[..quotesSource.IndexOf("[System.Text.Json.Serialization.JsonPropertyName(\"heading\")]", StringComparison.Ordinal)]
                .Count(character => character == '\n') + 1;
            Require(drift.Split('\n').Any(text => text.StartsWith($"{Path.Combine(temporaryRoot, "SharedDrift", "Fixture.cs")}({quotesLine},", StringComparison.Ordinal)
                    && text.Contains(": error RAXBRIDGE036: QuotesViewModel.Title: every ViewModel that implements IResultPage.Title of the shared client ResultPage must publish it alike, but QuotesViewModel's client has `readonly heading: string;` where InvoicesViewModel, NotesViewModel and OrdersViewModel's clients have `readonly title: string;`", StringComparison.Ordinal)),
                $"The emitter did not report the drifting ViewModel at its member.\n{drift}");
            // A member of a shared interface that another shared interface extends is reported once, not once per client.
            var extended = await GenerateAsync(generator, temporaryRoot, "SharedExtended", SharedPreamble + """
                [RaxSharedClient]
                public interface ITitled
                {
                    string Title { get; }
                }
                [RaxSharedClient]
                public interface IResultPage : ITitled
                {
                    string Heading { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public string Title => "";
                    public string Heading => "";
                }
                public sealed class InvoicesViewModel : FixtureModel, IResultPage
                {
                    public string Title => "";
                    public string Heading => "";
                }
                public sealed class QuotesViewModel : FixtureModel, IResultPage
                {
                    [System.Text.Json.Serialization.JsonPropertyName("caption")] public string Title => "";
                    public string Heading => "";
                }
                public sealed class NotesViewModel : FixtureModel, IResultPage
                {
                    public string? Title => null;
                    public string Heading => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                public sealed partial class InvoicesView : RaxView<InvoicesViewModel>;
                public sealed partial class QuotesView : RaxView<QuotesViewModel>;
                public sealed partial class NotesView : RaxView<NotesViewModel>;
                """).ConfigureAwait(false);
            static int Count(string text, string part) => text.Split(part).Length - 1;
            // The emitter compares the clients only when the generator reported nothing, and stops at the first drift.
            Require(Count(extended, "NotesViewModel.Title is string?") == 1,
                $"A drift in an extended shared interface was not reported exactly once.\n{extended}");
            // A shared name whose page reference is a kind's: the hint names [RaxSharedClient(Name = …)].
            var kindCollision = await GenerateAsync(generator, temporaryRoot, "SharedKindCollision", Preamble + """
                [RaxSharedClient(Name = "OrdersPage")]
                public interface IResultPage
                {
                    string Title { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IResultPage
                {
                    public string Title => "";
                }
                [RaxViewContract("Page")]
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """).ConfigureAwait(false);
            Require(kindCollision.Contains("error RAXBRIDGE004: IResultPage: the shared client OrdersPage declares OrdersPagePageReference, which is also the page reference of the kind 'ordersPage' of OrdersView. Name the shared client with [RaxSharedClient(Name = \"…\")] on IResultPage.", StringComparison.Ordinal),
                $"A shared name that is a kind's was not RAXBRIDGE004 with the Name hint.\n{kindCollision}");
            // The shared module and a ViewModel's module cannot have the same file, and their page references collide first.
            var collision = await GenerateAsync(generator, temporaryRoot, "SharedFileCollision", Preamble + """
                [RaxSharedClient]
                public interface IOrders
                {
                    string Title { get; }
                }
                public sealed class OrdersViewModel : FixtureModel, IOrders
                {
                    public string Title => "";
                }
                public sealed partial class OrdersView : RaxView<OrdersViewModel>;
                """).ConfigureAwait(false);
            Require(collision.Contains("error RAXBRIDGE004: IOrders: the shared client Orders declares OrdersPageReference, which is also the page reference of the kind 'orders' of OrdersView. Name the shared client with [RaxSharedClient(Name = \"…\")] on IOrders.", StringComparison.Ordinal),
                $"A shared client named like a ViewModel was not RAXBRIDGE004.\n{collision}");
        }
        finally
        {
            if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true);
        }
    }

    // RAXBRIDGE036 at the declaration's line, ending with its help link, with the expected text.
    private static async Task RejectSharedAt(string generator, string temporaryRoot, string name, string members, string declaration,
        string expected, bool prefix = true)
    {
        // Without the prefix, members is the whole source.
        var source = (prefix ? SharedPreamble : "") + members;
        var output = await GenerateAsync(generator, temporaryRoot, name, source).ConfigureAwait(false);
        var line = source[..source.IndexOf(declaration, StringComparison.Ordinal)].Count(character => character == '\n') + 1;
        var location = $"{Path.Combine(temporaryRoot, name, "Fixture.cs")}({line},";
        var errors = output.Split('\n').Where(text => text.Contains(": error RAXBRIDGE036: ", StringComparison.Ordinal)).ToArray();
        Require(errors.Any(text => text.StartsWith(location, StringComparison.Ordinal)),
            $"{name}: expected 'error RAXBRIDGE036' at line {line} of the fixture.\n{output}");
        Require(errors.All(text => text.TrimEnd().EndsWith($" See {HelpLink("RAXBRIDGE036")}", StringComparison.Ordinal)),
            $"{name}: expected RAXBRIDGE036 to end with its help link.\n{output}");
        Require(output.Contains(expected, StringComparison.Ordinal), $"{name}: the generator output did not contain '{expected}'.\n{output}");
    }
}
