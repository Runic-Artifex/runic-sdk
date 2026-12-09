using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RunicArtifex.Application.Views;
using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

/// <summary>
/// The generator runs on Microsoft.NETCore.App only, while the application
/// assembly may need other shared frameworks: Microsoft.WindowsDesktop.App in a
/// single-project WPF application (#269) and Microsoft.AspNetCore.App, which
/// every Runic Artifex Desktop application references through RunicArtifex.Desktop (#270).
/// WPF is simulated with stand-in PresentationFramework, PresentationCore and
/// System.Xaml assemblies that the fixture compiles against but the generator
/// cannot find, as on a build without the Windows Desktop framework.
/// </summary>
internal sealed partial class CodegenDiagnosticsTests
{
    private const string WpfStandInPresentationFramework = """
        namespace System.Windows;
        public enum ResourceDictionaryLocation { None, SourceAssembly, ExternalAssembly }
        [AttributeUsage(AttributeTargets.Assembly)]
        public sealed class ThemeInfoAttribute(ResourceDictionaryLocation themeDictionaryLocation, ResourceDictionaryLocation genericDictionaryLocation) : Attribute
        {
            public ResourceDictionaryLocation ThemeDictionaryLocation { get; } = themeDictionaryLocation;
            public ResourceDictionaryLocation GenericDictionaryLocation { get; } = genericDictionaryLocation;
        }
        public class Window { }
        """;

    private const string WpfStandInPresentationCore = """
        namespace System.Windows.Media;
        public abstract class ImageSource { }
        public abstract class Brush { }
        """;

    private const string WpfStandInSystemXaml = """
        namespace System.Windows.Markup;
        [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
        public sealed class XmlnsDefinitionAttribute(string xmlNamespace, string clrNamespace) : Attribute
        {
            public string XmlNamespace { get; } = xmlNamespace;
            public string ClrNamespace { get; } = clrNamespace;
        }
        """;

    // A single-project WPF application: WPF assembly attributes, a WPF window,
    // and a ViewModel whose bridged surface has no WPF type, beside WPF-typed
    // [RaxIgnore] properties (one inherited by an override) and a private
    // iterator over WPF objects, whose state machine is a nested type that
    // implements IEnumerable<ImageSource>.
    private const string WpfApplication = """
        using System.Collections.Generic;
        using System.ComponentModel;
        using System.Windows.Media;
        using CommunityToolkit.Mvvm.Input;
        using RunicArtifex.Application.Views;

        [assembly: System.Windows.ThemeInfo(System.Windows.ResourceDictionaryLocation.None, System.Windows.ResourceDictionaryLocation.SourceAssembly)]
        [assembly: System.Windows.Markup.XmlnsDefinition("urn:fixture", "Fixture")]

        namespace Fixture;

        public abstract class FixtureModel : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        }

        public sealed class EditorWindow : System.Windows.Window { }

        public abstract class ImageViewModelBase : FixtureModel
        {
            [RaxIgnore] public virtual ImageSource? Icon => null;
        }

        public sealed class EditorViewModel : ImageViewModelBase
        {
            public string Title => "editor";
            [RaxIgnore] public ImageSource? Preview => null;
            public override ImageSource? Icon => null;
            public IRelayCommand SaveCommand { get; } = new RelayCommand(() => { });
            private IEnumerable<ImageSource> Previews() { if (Preview is { } preview) yield return preview; }
            public int Count() { var count = 0; foreach (var _ in Previews()) count++; return count; }
        }

        public sealed partial class EditorView : RaxView<EditorViewModel>;
        """;

    [Test]
    public async Task GeneratorInspectsViewModelsBesideUnloadableFrameworkTypesAsync()
    {
        var root = FindWorkspaceRoot();
        var configuration = typeof(CodegenDiagnosticsTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Release";
        var generator = Path.Combine(root, "tools", "RunicArtifex.Application.Views.Codegen", "bin", configuration, "net10.0", "BridgeCodegen.dll");
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-frameworks-{Guid.NewGuid():N}");
        try
        {
            // Image references have no file, so the fixture directory gets no
            // copy: the generator cannot load them.
            var wpf = new[]
            {
                StandIn("PresentationFramework", WpfStandInPresentationFramework),
                StandIn("PresentationCore", WpfStandInPresentationCore),
                StandIn("System.Xaml", WpfStandInSystemXaml),
            };

            // #269: the ViewModels of a WPF application assembly generate.
            var (wpfExit, wpfOutput, wpfDirectory) = await RunGeneratorFixtureAsync(generator, temporaryRoot, "WpfApplication",
                WpfApplication, wpf).ConfigureAwait(false);
            Require(wpfExit == 0, $"A WPF application's ViewModel without WPF types in its Bridge did not generate.\n{wpfOutput}");
            // The window and the iterator's state machine do not load.
            Require(wpfOutput.Contains("skipped 2 types that depend on PresentationCore, PresentationFramework.", StringComparison.Ordinal),
                $"The WPF window and iterator were not reported as skipped.\n{wpfOutput}");
            var editorBridge = File.ReadAllText(Path.Combine(wpfDirectory, "cs", "Fixture.EditorViewModel.Bridge.g.cs"));
            Require(editorBridge.Contains("vm.Title", StringComparison.Ordinal) && editorBridge.Contains("SaveCommand", StringComparison.Ordinal)
                    && !editorBridge.Contains("Preview", StringComparison.Ordinal) && !editorBridge.Contains("Icon", StringComparison.Ordinal),
                $"The Bridge does not expose exactly the ViewModel's non-ignored members.\n{editorBridge}");
            // Hot Reload computes the same contract in a process without WPF.
            var fixture = Assembly.LoadFrom(Path.Combine(wpfDirectory, "FixtureWpfApplication.dll"));
            var fingerprint = BridgeContractShape.Compute(fixture.GetType("Fixture.EditorViewModel", throwOnError: true)!);
            Require(editorBridge.Contains($"ContractShape = \"{fingerprint}\";", StringComparison.Ordinal),
                $"The contract computed without WPF differs from the generated one ({fingerprint}).\n{editorBridge}");

            // A ViewModel that does expose a WPF type is reported at that member,
            // also inside a DTO; the application's other ViewModels are not.
            const string Exposed = """
                public sealed class CanvasViewModel : FixtureModel
                {
                    public string Title => "";
                    public System.Windows.Media.ImageSource? Cover => null;
                }
                public sealed partial class CanvasView : RaxView<CanvasViewModel>;
                public sealed class Row
                {
                    public string Name { get; init; } = "";
                    public System.Windows.Media.Brush? Fill { get; init; }
                }
                public sealed class RowsViewModel : FixtureModel { public IReadOnlyList<Row> Rows { get; } = []; }
                public sealed partial class RowsView : RaxView<RowsViewModel>;
                public sealed class NotesViewModel : FixtureModel { public string Text => ""; }
                public sealed partial class NotesView : RaxView<NotesViewModel>;
                // A union case crosses the Bridge; a custom codec's members do not.
                [RaxUnion(typeof(Circle))] public abstract class Shape { }
                [RaxUnionCase("circle")] public sealed class Circle : Shape { public System.Windows.Media.Brush? Stroke { get; init; } }
                public sealed class ShapesViewModel : FixtureModel { public Shape? Current { get; } }
                public sealed partial class ShapesView : RaxView<ShapesViewModel>;
                public sealed class SwatchCodec { }
                [RaxCodec(typeof(SwatchCodec))] public sealed class Swatch { public System.Windows.Media.Brush? Paint { get; init; } }
                public sealed class SwatchViewModel : FixtureModel { public Swatch Current { get; } = new(); }
                public sealed partial class SwatchView : RaxView<SwatchViewModel>;
                // A command's failure value crosses the Bridge.
                public sealed class SaveError { public System.Windows.Media.Brush? Highlight { get; init; } }
                public sealed class SaveViewModel : FixtureModel
                {
                    [RaxFailure(typeof(SaveError))] public IRelayCommand SaveCommand { get; } = new RelayCommand(() => { });
                }
                public sealed partial class SaveView : RaxView<SaveViewModel>;
                """;
            var exposedSource = Preamble + Exposed;
            var (exposedExit, exposedOutput, exposedDirectory) = await RunGeneratorFixtureAsync(generator, temporaryRoot, "WpfExposed",
                exposedSource, wpf).ConfigureAwait(false);
            var errors = exposedOutput.Split('\n').Where(line => line.Contains(": error ", StringComparison.Ordinal)).ToArray();
            string At(string declaration) =>
                $"{Path.Combine(exposedDirectory, "Fixture.cs")}({exposedSource[..exposedSource.IndexOf(declaration, StringComparison.Ordinal)].Count(character => character == '\n') + 1},";
            Require(exposedExit != 0 && errors.Length == 4
                    && errors.Any(line => line.StartsWith(At("public System.Windows.Media.ImageSource? Cover"), StringComparison.Ordinal)
                        && line.Contains("error RAXBRIDGE005: CanvasViewModel.Cover: its type needs the assembly PresentationCore", StringComparison.Ordinal)
                        && line.Contains("cannot depend on Windows Desktop (WPF or Windows Forms) types", StringComparison.Ordinal)
                        && line.Contains("[RaxIgnore]", StringComparison.Ordinal))
                    && errors.Any(line => line.StartsWith(At("public System.Windows.Media.Brush? Fill"), StringComparison.Ordinal)
                        && line.Contains("error RAXBRIDGE005: RowsViewModel.Rows.Fill: its type needs the assembly PresentationCore", StringComparison.Ordinal))
                    && errors.Any(line => line.StartsWith(At("public System.Windows.Media.Brush? Stroke"), StringComparison.Ordinal)
                        && line.Contains("error RAXBRIDGE005: ShapesViewModel.Current.Stroke:", StringComparison.Ordinal))
                    && errors.Any(line => line.StartsWith(At("public System.Windows.Media.Brush? Highlight"), StringComparison.Ordinal)
                        && line.Contains("error RAXBRIDGE005: SaveViewModel.SaveCommand.failure.Highlight:", StringComparison.Ordinal))
                    && !exposedOutput.Contains("NotesViewModel", StringComparison.Ordinal)
                    && !exposedOutput.Contains("SwatchViewModel", StringComparison.Ordinal),
                $"Expected one RAXBRIDGE005 at each WPF-typed member that crosses the Bridge, and none for NotesViewModel or the custom codec.\n{exposedOutput}");

            // A View that does not load because of a WPF type is reported by name.
            var (viewExit, viewOutput, _) = await RunGeneratorFixtureAsync(generator, temporaryRoot, "WpfView", Preamble + """
                public class DialogViewModel : System.Windows.Window, INotifyPropertyChanged
                {
                    public string Title => "";
                    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
                }
                public sealed partial class DialogView : RaxView<DialogViewModel>;
                public sealed class NotesViewModel : FixtureModel { public string Text => ""; }
                public sealed partial class NotesView : RaxView<NotesViewModel>;
                """, wpf).ConfigureAwait(false);
            Require(viewExit != 0 && viewOutput.Contains("error RAXBRIDGE005: FixtureWpfView: the Runic Artifex View Fixture.DialogView could not be loaded because the assembly PresentationFramework could not be loaded.", StringComparison.Ordinal),
                $"A View that needs WPF was not reported by name.\n{viewOutput}");

            // A type whose base class is in a missing assembly that may declare a
            // View base (not a Windows Desktop or shared framework assembly) may be
            // a View: it is reported instead of skipped.
            var shared = StandIn("Fixture.Shared", "namespace Shared; public abstract class PageBase { }");
            var (possibleExit, possibleOutput, _) = await RunGeneratorFixtureAsync(generator, temporaryRoot, "PossibleView", Preamble + """
                public sealed class SettingsPage : Shared.PageBase { }
                public sealed class NotesViewModel : FixtureModel { public string Text => ""; }
                public sealed partial class NotesView : RaxView<NotesViewModel>;
                """, [shared]).ConfigureAwait(false);
            Require(possibleExit != 0 && possibleOutput.Contains("error RAXBRIDGE005: FixturePossibleView: Fixture.SettingsPage could not be loaded because the assembly Fixture.Shared could not be loaded", StringComparison.Ordinal)
                    && possibleOutput.Contains("cannot tell whether it is a Runic Artifex View", StringComparison.Ordinal),
                $"A type whose base class could not be loaded was skipped.\n{possibleOutput}");

        }
        finally
        {
            // This process loaded FixtureWpfApplication.dll, which Windows does
            // not let it delete; the system cleans the temporary directory then.
            try { if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // #270 for each .NET version that applications target (D088.1): the fixture is compiled against that version's
    // shared frameworks, and the generator runs on that version's runtime, as the build runs it for such an application
    // (#1457). BackgroundService's assembly, Microsoft.Extensions.Hosting.Abstractions, is in Microsoft.AspNetCore.App
    // on .NET 10 and in Microsoft.NETCore.App on .NET 11 (#1494); a SignalR hub's is in Microsoft.AspNetCore.App on both.
    [Test]
    [Arguments(10)]
    [Arguments(11)]
    public async Task GeneratorLoadsTheApplicationsSharedFrameworksAsync(int major)
    {
        if (SharedFramework("Microsoft.NETCore.App", major) is not { } netCoreDirectory
            || SharedFramework("Microsoft.AspNetCore.App", major, Path.GetFileName(netCoreDirectory)) is not { } aspNetCoreDirectory)
        {
            var missing = $"The .NET {major} runtime and its ASP.NET Core runtime (Microsoft.NETCore.App and Microsoft.AspNetCore.App {major}.x) are not both installed in DOTNET_ROOT or beside this .NET runtime.";
            // CI installs both SDKs, with their runtimes (setup-sdk): there the case must run, not pass unchecked.
            if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{missing} CI installs both, so the case must run there.");
            Skip.Test(missing);
            return;
        }
        var root = FindWorkspaceRoot();
        var configuration = typeof(CodegenDiagnosticsTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Release";
        var generator = Path.Combine(root, "tools", "RunicArtifex.Application.Views.Codegen", "bin", configuration, "net10.0", "BridgeCodegen.dll");
        var temporaryRoot = Path.Combine(Path.GetTempPath(), $"rax-codegen-aspnetcore-{major}-{Guid.NewGuid():N}");
        try
        {
            // An application on Microsoft.AspNetCore.App gets each assembly from whichever of its shared frameworks
            // ships it, in framework order. Image references: the fixture directory gets no copy of them.
            var hosting = new[] { netCoreDirectory, aspNetCoreDirectory }
                .Select(directory => Path.Combine(directory, "Microsoft.Extensions.Hosting.Abstractions.dll")).FirstOrDefault(File.Exists);
            Require(hosting is not null, $"Neither {netCoreDirectory} nor {aspNetCoreDirectory} has Microsoft.Extensions.Hosting.Abstractions.");
            var hostingInNetCore = Path.GetDirectoryName(hosting) == netCoreDirectory;
            var aspNetCore = new[] { hosting!, Path.Combine(aspNetCoreDirectory, "Microsoft.AspNetCore.SignalR.Core.dll") }
                .Select(path => MetadataReference.CreateFromImage(File.ReadAllBytes(path))).ToArray();
            const string Hosted = """
                public sealed class Heartbeat : Microsoft.Extensions.Hosting.BackgroundService
                {
                    protected override System.Threading.Tasks.Task ExecuteAsync(System.Threading.CancellationToken stoppingToken) =>
                        System.Threading.Tasks.Task.CompletedTask;
                }
                public sealed class StatusHub : Microsoft.AspNetCore.SignalR.Hub { }

                """;
            const string View = """
                public sealed class StatusViewModel : FixtureModel { public string Text => ""; }
                public sealed partial class StatusView : RaxView<StatusViewModel>;
                """;
            // The build passes the application's shared frameworks; the types load.
            var (hostedExit, hostedOutput, hostedDirectory) = await RunGeneratorFixtureOnRuntimeAsync(netCoreDirectory, generator, temporaryRoot,
                "HostedService", Preamble + Hosted + View, aspNetCore, "--framework", "Microsoft.NETCore.App", "--framework", "Microsoft.AspNetCore.App").ConfigureAwait(false);
            Require(hostedExit == 0 && !hostedOutput.Contains("skipped", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(hostedDirectory, "cs", "Fixture.StatusViewModel.Bridge.g.cs")),
                $"A .NET {major} application with a BackgroundService and a SignalR hub on Microsoft.AspNetCore.App did not generate.\n{hostedOutput}");
            // Without Microsoft.AspNetCore.App, the types that need it are skipped, not the generation. On .NET 11 the
            // hosted service is not one of them: its assembly is in Microsoft.NETCore.App, which the generator runs on.
            string[] unloaded = hostingInNetCore ? ["Microsoft.AspNetCore.SignalR.Core"]
                : ["Microsoft.AspNetCore.SignalR.Core", "Microsoft.Extensions.Hosting.Abstractions"];
            var (unresolvedExit, unresolvedOutput, unresolvedDirectory) = await RunGeneratorFixtureOnRuntimeAsync(netCoreDirectory, generator, temporaryRoot,
                "HostedServiceWithoutFramework", Preamble + Hosted + View, aspNetCore).ConfigureAwait(false);
            // It is a warning: the assembly may be missing at run time too.
            Require(unresolvedExit == 0
                    && unresolvedOutput.Split('\n').Any(line => line.StartsWith($"warning RAXBRIDGE020: FixtureHostedServiceWithoutFramework: skipped {unloaded.Length} types that depend on {string.Join(", ", unloaded)}, which the Bridge generator could not load. None of them is a Runic Artifex View", StringComparison.Ordinal)
                        && line.TrimEnd().EndsWith($" See {HelpLink("RAXBRIDGE020")}", StringComparison.Ordinal))
                    && File.Exists(Path.Combine(unresolvedDirectory, "cs", "Fixture.StatusViewModel.Bridge.g.cs")),
                $"On .NET {major}, a type that needs a framework the generator lacks failed the generation or was not reported as RAXBRIDGE020 for {string.Join(", ", unloaded)}.\n{unresolvedOutput}");
            // Optional generation without Views keeps the previous output when
            // types were skipped: they may have been the Views.
            var (optionalExit, optionalOutput, optionalDirectory) = await RunGeneratorFixtureOnRuntimeAsync(netCoreDirectory, generator, temporaryRoot,
                "HostedServiceWithoutFramework", Preamble + Hosted, aspNetCore, "--optional").ConfigureAwait(false);
            Require(optionalExit != 0 && optionalOutput.Contains($"error RAXBRIDGE005: FixtureHostedServiceWithoutFramework: no Runic Artifex Window/View classes were found, but types were skipped because {string.Join(", ", unloaded)} could not be loaded", StringComparison.Ordinal)
                    && File.Exists(Path.Combine(optionalDirectory, "cs", "Fixture.StatusViewModel.Bridge.g.cs"))
                    && !File.Exists(Path.Combine(optionalDirectory, "cs", "RaxBridge.NoViews.marker")),
                $"Optional generation removed the output of an assembly whose types were skipped.\n{optionalOutput}");
        }
        finally
        {
            // A cleanup failure must not replace the case's own failure (#348).
            try { if (Directory.Exists(temporaryRoot)) Directory.Delete(temporaryRoot, recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>A fixture compilation against this process's assemblies, named <paramref name="name"/>.</summary>
    internal static CSharpCompilation CompileFixture(string name, string source, IEnumerable<MetadataReference> references) =>
        Compile(name, source, additionalReferences: references).WithAssemblyName(name);

    private static PortableExecutableReference StandIn(string name, string source)
    {
        using var image = new MemoryStream();
        var emitted = CompileFixture(name, source, []).Emit(image);
        Require(emitted.Success, $"The {name} stand-in did not compile.\n{string.Join('\n', emitted.Diagnostics)}");
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    // The installed version of a shared framework for a .NET major version, or null: its highest patch, of the minor
    // version of `runtime` (the Microsoft.NETCore.App version the generator runs on) when given, as the generator picks
    // it (BridgeLoading.FrameworkDirectory). A runtime patch need not have an ASP.NET Core runtime of the same patch
    // (setup-dotnet installs the newest .NET 10 runtime, 10.0.16, beside the SDK's ASP.NET Core 10.0.15), and another
    // major version is never used: ASP.NET Core 11 lacks assemblies that 10 has (#1494). Looked up where the dotnet that
    // runs the generator looks: DOTNET_ROOT, which setup-dotnet and the Nix toolchain set (there, this runtime's own
    // shared folder is its SDK's store path, without the other version), else beside this runtime.
    private static string? SharedFramework(string name, int major, string? runtime = null)
    {
        static Version? VersionOf(string directory) => Version.TryParse(directory.Split('-', '+')[0], out var version) ? version : null;
        var minor = runtime is null ? null : VersionOf(runtime)?.Minor;
        var roots = new[]
        {
            Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root ? Path.Combine(root, "shared") : null,
            Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(typeof(object).Assembly.Location))),
        };
        return roots.OfType<string>().Select(root => Path.Combine(root, name)).Where(Directory.Exists)
            .Select(framework => Directory.GetDirectories(framework)
                .Select(path => (Path: path, Version: VersionOf(Path.GetFileName(path))))
                .Where(candidate => candidate.Version is { } version && version.Major == major && (minor is null || version.Minor == minor))
                .OrderByDescending(candidate => candidate.Version)
                .Select(candidate => candidate.Path).FirstOrDefault())
            .FirstOrDefault(directory => directory is not null);
    }
}
