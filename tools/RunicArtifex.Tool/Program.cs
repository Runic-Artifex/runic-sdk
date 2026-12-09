using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;
using RunicArtifex.CommandLine.Spectre;
using RunicArtifex.CommandLine.Generated;

// --format selects the output; --output, its former spelling, stays a hidden alias until 2.0. The generated catalog
// declares the selector from this attribute (Command Line 0.11).
[assembly: OutputSelector(RunicArtifex.Application.Tool.Program.FormatOptionName, RunicArtifex.Application.Tool.Program.FormerFormatOptionName)]

namespace RunicArtifex.Application.Tool;

internal static partial class Program
{

    internal const int Success = 0;
    internal const int DevelopmentFailure = 1;
    internal const int UsageFailure = 2;
    internal const int InternalFailure = 3;
    /// <summary>The command was cancelled, for example with Ctrl+C: 128 + SIGINT, as shells report it.</summary>
    internal const int Cancelled = 130;

    /// <summary>
    /// Selects human or JSON output, as in every Runic Artifex tool. <c>--output</c> is its former spelling, a hidden alias
    /// until 2.0 that help and completion do not list.
    /// </summary>
    internal const string FormatOptionName = "--format";
    internal const string FormerFormatOptionName = "--output";

    private const string WindowProjectDescription =
        "The project file, a directory with one .csproj, or a solution (.sln, .slnx) or its directory, whose one Window project is used. Defaults to the current directory.";

    internal static Task<int> Main(string[] arguments) =>
        arguments is [ProcessTreeSignal.CtrlCHelperArgument, string processId]
            ? Task.FromResult(ProcessTreeSignal.RunCtrlCHelper(processId))
            : RunAsync(arguments);

    internal static async Task<int> RunAsync(string[] arguments, ICommandConsole? console = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (SupportForwarding.TryParse(arguments, out SupportForwarding? forwarding) &&
            SupportForwarding.ResolveTool(Environment.CurrentDirectory, SystemDoctorRuntime.Instance.FindExecutable, DevApplication.ResolveDotNetHost()) is { } translations)
        {
            return await forwarding!.RunAsync(translations, console ?? new SpectreCommandConsole()).ConfigureAwait(false);
        }
        // dotnet rax translations … runs the installed extension with the arguments unchanged. Without it, the
        // command of the same name below prints the install command; it gets no arguments, so that an extension's
        // options are not reported as unknown options of the core.
        if (ToolExtensions.TryParseDispatch(arguments, out KnownExtension? extension, out IReadOnlyList<string> leading, out IReadOnlyList<string> rest))
        {
            if (ToolExtensions.Resolve(extension!, Environment.CurrentDirectory, ExtensionEnvironment.System()) is { } resolved)
                return await ToolExtensions.RunAsync(resolved, [.. leading, .. rest], Environment.CurrentDirectory).ConfigureAwait(false);
            arguments = [.. leading, extension!.Name];
        }
        arguments = RewriteMigrateJson(RewritePropertyArguments(arguments));
        // Command Line handles Ctrl+C, SIGTERM and SIGQUIT and reports 0, 1, 2, 3 and 130 as every Runic Artifex tool does;
        // dev protects its cleanup from a repeated signal with CommandExecutionContext.ProtectShutdown.
        return await new CommandApp(CreateCatalog())
        {
            Name = "dotnet rax",
            CompletionExecutableName = "rax",
            Version = Version,
            HelpPresenter = new RunicArtifex.CommandLine.Spectre.SpectreHelpPresenter(),
            Console = console ?? new SpectreCommandConsole(),
            // Command Line reports an unexpected exception only as RAXCLI5000; name its cause.
            ExceptionObserver = ReportUnexpectedFailure,
        }.RunAsync(arguments).ConfigureAwait(false);
    }

    /// <summary>
    /// The tool's commands, with <c>--format</c> selecting the output and <c>--output</c> as its hidden alias.
    /// <c>assets pack</c> is the packer's command (<see cref="RunicArtifex.Assets.Packer.AssetPackCommand"/>) with its human output.
    /// </summary>
    internal static CommandCatalog CreateCatalog() =>
        GeneratedCommandCatalog.Create(builder => builder
            .PresentOutcome<RunicArtifex.Assets.Packer.PackerResult>(
                RunicArtifex.Assets.Packer.AssetPackCommand.CommandPath, RunicArtifex.Assets.Packer.AssetPackCommand.PresentAsync));

    internal static void ReportUnexpectedFailure(Exception exception) =>
        Console.Error.WriteLine($"dotnet rax failed unexpectedly: {exception}");

    [Command("dev", Description = "Run the application with development watchers.",
        Examples = ["dotnet rax dev", "dotnet rax dev --project ./MyApp.csproj -- --app-argument"])]
    [DefaultCommand]
    [CommandResult(DevCommandResult.PayloadType, typeof(DevCommandJsonContext))]
    internal static Task<CommandOutcome<DevCommandResult>> Dev(
        CommandExecutionContext context,
        [Option("--no-restore", Description = "Skip the .NET restore and the JavaScript package install. The build does not install missing frontend packages either.")] bool noRestore,
        [Option("--no-frontend-watch", Description = "Build the frontend once instead of starting its development server or watcher.")] bool noFrontendWatch,
        [Option("--no-dotnet-watch", Description = "Run the application once instead of restarting it under dotnet watch after C# edits.")] bool noDotNetWatch,
        [Option("--dry-run", Description = "Print the evaluated project configuration and exit without changing files or starting processes.")] bool dryRun,
        [Option("--no-build", Description = "Skip the .NET restore and build before the Window starts, as dotnet run --no-build does. dotnet watch still builds after C# edits.")] bool noBuild,
        [Option("--no-window", ConflictsWith = ["browser"], Description = "Run only the frontend; start the Window from your IDE, under its debugger. The IDE's build keeps dev's development pages while dev runs.")] bool noWindow,
        [Option("--browser", ConflictsWith = ["no-window", "webkit-inspector"], Description = "Serve the Window to a browser instead of opening it (serve-only mode), at http://<label>.localhost:9224/, an origin of its own for each run, for one browser that its one-time code admits (obj/rax/dev-browser.html opens it), for the JavaScript debugger of your IDE's Chrome or Edge. The pages run on Chromium, without native window features.")] bool browser,
        [Option("--debug-endpoint", Description = "CS-WebUI: open the DevTools Protocol endpoint of the Window's Chrome or Edge on a free loopback port, for an IDE's JavaScript debugger. For an IDE to pass when it starts dev; off by default. --no-window lists port 9225 for the IDE's Window instead. --no-debug-endpoint wins.")] bool debugEndpoint,
        [Option("--no-debug-endpoint", ConflictsWith = ["webkit-inspector"], Description = "Open no endpoint for debugging the Window's pages: on Linux neither Runic Artifex's CDP adapter for JavaScript debuggers (port 9222) nor WebKit's remote inspector, and for CS-WebUI no DevTools Protocol port of the Window's browser.")] bool noDebugEndpoint,
        [Option("--webkit-inspector", ConflictsWith = ["no-debug-endpoint", "browser"], Description = "Linux: open WebKit's own Web Inspector over HTTP, for a browser, instead of the CDP adapter that JavaScript debuggers attach to. Needs WebKitGTK 2.54.3 or later; older versions get the inspector:// server.")] bool webkitInspector,
        [Option("--no-launch-profile", ConflictsWith = ["launch-profile"], Description = "Run the Window without a launch profile. By default dev uses the first Project profile of Properties/launchSettings.json, as dotnet run does.")] bool noLaunchProfile,
        [Option("--no-devtools-extension", Description = "Windows: do not load the Runic Artifex DevTools extension into the Window's WebView2. By default dev adds it to RAX_DESKTOP_DEVTOOLS_EXTENSIONS in Development.")] bool noDevToolsExtension,
        [Option("--environment", "-e", AllowMultipleValues = true, ValueName = "NAME=VALUE", Description = "Set an environment variable for the Window process, as dotnet run -e does. Repeat it for several variables.")] IReadOnlyList<string> environment,
        [Argument(AllowMultipleValues = true, Description = "Arguments after -- are passed to the application.")] IReadOnlyList<string> applicationArguments,
        CancellationToken cancellationToken,
        [Option("--project", "-p", Description = WindowProjectDescription)] string project = "",
        [Option("--configuration", "-c", Description = "The build configuration.")] string configuration = "Debug",
        [Option("--launch-profile", ValueName = "NAME", ConflictsWith = ["no-launch-profile"], Description = "Run the Window with this profile from Properties/launchSettings.json. By default dev uses the first Project profile, as dotnet run does.")] string launchProfile = "",
        [Option("--verbosity", "-v", ValueName = "LEVEL", Choices = ["q", "quiet", "m", "minimal", "n", "normal", "d", "detailed", "diag", "diagnostic"], Description = VerbosityDescription)] string verbosity = "")
    {
        DevCommandResult? result = null;
        return ExecuteAsync(context, "dev",
            async () =>
            {
                var options = new DevOptions(
                    string.IsNullOrWhiteSpace(project) ? null : project,
                    configuration,
                    !noRestore,
                    !noFrontendWatch,
                    !noDotNetWatch,
                    dryRun,
                    applicationArguments)
                {
                    Verbosity = string.IsNullOrEmpty(verbosity) ? null : verbosity,
                    LaunchProfile = string.IsNullOrWhiteSpace(launchProfile) ? null : launchProfile,
                    UseLaunchProfile = !noLaunchProfile,
                    Build = !noBuild,
                    StartWindow = !noWindow,
                    Environment = ToolOptionValues.ParseEnvironment(environment),
                    DebugEndpoint = !noDebugEndpoint,
                    CsWebUiDebugEndpoint = debugEndpoint && !noDebugEndpoint,
                    WebKitInspector = webkitInspector,
                    Browser = browser,
                    DevToolsExtension = !noDevToolsExtension,
                };
                return await DevApplication.RunAsync(context, options, cancellationToken,
                    evaluated => result = DevCommandResult.Create(evaluated, dryRun)).ConfigureAwait(false);
            },
            () => result, stream: !dryRun);
    }

    private const string VerbosityDescription =
        "The MSBuild verbosity of the builds the command runs: q[uiet], m[inimal], n[ormal], d[etailed] or diag[nostic]. Without it, each command uses its own default.";

    [Command("size", Description = "Measure a published application and write a size report.",
        Examples = ["dotnet rax size --runtime linux-x64 --report measurements/linux.json"])]
    [CommandResult(SizeCommandResult.PayloadType, typeof(SizeCommandJsonContext))]
    internal static Task<CommandOutcome<SizeCommandResult>> Size(
        CommandExecutionContext context,
        [Option("--aot", ConflictsWith = ["no-aot"], Description = "Publish with Native AOT, the default.")] bool aot,
        [Option("--no-aot", ConflictsWith = ["aot"], Description = "Publish without Native AOT.")] bool noAot,
        [Option("--verify-argument", AllowMultipleValues = true, Description = "An argument for the --verify executable. Repeat it for several arguments.")] IReadOnlyList<string> verifyArguments,
        [Option("--self-contained", ConflictsWith = ["no-self-contained"], Description = "Publish self-contained, the default.")] bool selfContained,
        [Option("--no-self-contained", ConflictsWith = ["self-contained"], Description = "Publish framework-dependent, with -p:SelfContained=false, for example to compare with a self-contained build. Combine it with --no-aot.")] bool noSelfContained,
        [Option("--property", AllowMultipleValues = true, ValueName = "NAME=VALUE", Description = "Pass an MSBuild property to the evaluation and publish, as dotnet publish -p does, for example OptimizationPreference=Speed. Repeat it for several properties. Configuration, RuntimeIdentifier, PublishAot and SelfContained have their own options.")] IReadOnlyList<string> properties,
        CancellationToken cancellationToken,
        [Option("--project", "-p", Description = WindowProjectDescription)] string project = "",
        [Option("--runtime", "--rid", "-r", Description = "The runtime identifier to publish for, for example linux-x64. Required.")] string runtime = "",
        [Option("--configuration", "-c", Description = "The build configuration.")] string configuration = "Release",
        [Option("--report", Description = "The JSON report to write. The file must not exist yet. Default: rax-size-<runtime>-<UTC time>.json in the current directory.")] string report = "",
        [Option("--verify", Description = "An executable to run after a successful publish, as a path or a command on PATH, such as node. It receives the --verify-argument values, then the publish directory and the published application's path. A nonzero exit code fails the command.")] string verify = "",
        [Option("--verbosity", "-v", ValueName = "LEVEL", Choices = ["q", "quiet", "m", "minimal", "n", "normal", "d", "detailed", "diag", "diagnostic"], Description = VerbosityDescription)] string verbosity = "")
    {
        SizeCommandResult? result = null;
        return ExecuteAsync(context, "size", async () =>
        {
            SizeRun run = await SizeApplication.RunAsync(new SizeOptions(
                string.IsNullOrWhiteSpace(project) ? null : project, runtime,
                configuration, report, aot || !noAot, verify, verifyArguments)
            {
                SelfContained = !noSelfContained,
                Properties = ToolOptionValues.ParseProperties(properties),
                Verbosity = string.IsNullOrEmpty(verbosity) ? null : verbosity,
            }, cancellationToken).ConfigureAwait(false);
            result = run.Result;
            return run.ExitCode;
        }, () => result, stream: true);
    }

    [Command("bundle", Description = "Build the frontends into a web bundle (rax.web-bundle/1) that a publish on another machine uses without Node.js or Bun, as dotnet rax package --frontend-bundle does.",
        Examples = ["dotnet rax bundle", "dotnet rax bundle --project Acme.slnx --output-directory artifacts/web-bundle", "dotnet rax bundle -p:RaxApplicationHost=desktop"])]
    [CommandResult(BundleCommandResult.PayloadType, typeof(BundleCommandJsonContext))]
    internal static Task<CommandOutcome<BundleCommandResult>> Bundle(
        CommandExecutionContext context,
        [Option("--property", AllowMultipleValues = true, ValueName = "NAME=VALUE", Description = "Pass an MSBuild property to the build, as dotnet build -p does; -p:NAME=VALUE is the same. Repeat it for several properties.")] IReadOnlyList<string> properties,
        CancellationToken cancellationToken,
        [Option("--project", "-p", Description = "The project or solution (.sln, .slnx) to build, or a directory with one. Defaults to the current directory.")] string project = "",
        [Option("--configuration", "-c", Description = "The build configuration.")] string configuration = "Release",
        [Option("--output-directory", "-o", Description = "The bundle's directory: new, empty, or an earlier bundle, which bundle replaces. Defaults to artifacts/web-bundle beside the project.")] string outputDirectory = "") =>
        ExecuteAsync<BundleCommandResult>(context, stream: true, async _ =>
        {
            BundleCommandResult result = await BundleApplication.RunAsync(new BundleOptions
            {
                Project = string.IsNullOrWhiteSpace(project) ? null : project,
                Configuration = string.IsNullOrWhiteSpace(configuration) ? "Release" : configuration,
                OutputDirectory = string.IsNullOrWhiteSpace(outputDirectory) ? null : outputDirectory,
                Properties = BundleApplication.ParseProperties(properties),
            }, cancellationToken).ConfigureAwait(false);
            return CommandOutcome.Success(result);
        });

    [Command("doctor", Description = "Check the project and development environment.",
        Examples = ["dotnet rax doctor --project ./MyApp.csproj", "dotnet rax doctor --runtime linux-x64 --aot", "dotnet rax doctor --format json"])]
    [CommandResult(DoctorCommandResult.PayloadType, typeof(DoctorCommandJsonContext))]
    internal static Task<CommandOutcome<DoctorCommandResult>> Doctor(
        CommandExecutionContext context,
        [Option("--aot", ConflictsWith = ["no-aot"], Description = "With --runtime, check a publish with -p:PublishAot=true.")] bool aot,
        [Option("--no-aot", ConflictsWith = ["aot"], Description = "With --runtime, check a publish with -p:PublishAot=false.")] bool noAot,
        [Option("--self-contained", ConflictsWith = ["no-self-contained"], Description = "With --runtime, check a publish with --self-contained true.")] bool selfContained,
        [Option("--no-self-contained", ConflictsWith = ["self-contained"], Description = "With --runtime, check a publish with --self-contained false.")] bool noSelfContained,
        CancellationToken cancellationToken,
        [Option("--project", "-p", Description = WindowProjectDescription)] string project = "",
        [Option("--configuration", "-c", Description = "The build configuration to evaluate. Defaults to Debug, or Release with --runtime as dotnet publish does.")] string configuration = "",
        [Option("--fail-on", Description = "Fail when a check reaches this status: never, fail or warn. Defaults to fail in both output modes.")] string failOn = "",
        [Option("--runtime", "--rid", "-r", Description = "Also check deployment prerequisites for this runtime identifier, for example linux-x64, win-x64 or osx-arm64.")] string rid = "",
        [Option("--bundle", ValueName = "DIR", Description = "Also check this web bundle offline, as a publish with --frontend-bundle uses it: its manifest, the hash of each page and an entry for the project.")] string bundle = "")
    {
        return ExecuteAsync<DoctorCommandResult>(context, stream: false, async output =>
        {
            DoctorFailOn threshold = DoctorOutcome.ParseFailOn(failOn);
            DoctorTargetRid? target = string.IsNullOrEmpty(rid) ? null : DoctorTargetRid.Parse(rid);
            if (target is null && (aot || noAot || selfContained || noSelfContained))
            {
                throw new DevUsageException(DoctorTargetRid.UsageCode, "--aot, --no-aot, --self-contained and --no-self-contained require --runtime.");
            }
            string evaluated = configuration.Length != 0 ? configuration : target is null ? "Debug" : "Release";
            DoctorRun run = await DoctorApplication.InspectAsync(
                new DoctorOptions(string.IsNullOrWhiteSpace(project) ? null : project, evaluated, target, aot ? true : noAot ? false : null,
                    selfContained ? true : noSelfContained ? false : null)
                {
                    Bundle = string.IsNullOrWhiteSpace(bundle) ? null : bundle,
                },
                cancellationToken).ConfigureAwait(false);
            DoctorApplication.WriteReport(run.Project, run.Report, run.Target);
            return DoctorOutcome.Create(
                run, context.OutputMode, threshold, context.Path,
                output.ToString().TrimEnd(), BoundedHumanOutput(output));
        });
    }

    /// <summary>
    /// The former <c>support</c> command, hidden. <see cref="RunAsync"/> forwards it to <c>rax-translations
    /// support</c>; this command runs only when that tool is not installed.
    /// </summary>
    [Command(SupportForwarding.Command, Hidden = true, Description = "Moved to rax-translations support.")]
    internal static CommandOutcome<CommandUnit> Support(
        [Option("--mode", Hidden = true, Description = "Moved to rax-translations support.")] string mode = "",
        [Option("--editor-diagnostics", Hidden = true, Description = "Moved to rax-translations support.")] string editorDiagnostics = "",
        [Option("--destination", Hidden = true, Description = "Moved to rax-translations support.")] string destination = "")
    {
        _ = (mode, editorDiagnostics, destination);
        return Failure<CommandUnit>(CommandExitCategory.Unavailable, SupportForwarding.MissingToolCode, SupportForwarding.MissingToolMessage);
    }

    /// <summary>
    /// <c>dotnet rax translations</c>: <see cref="RunAsync"/> runs the installed Translations tool with the
    /// arguments; this command runs only when it is not installed and prints the command that installs it.
    /// </summary>
    [Command(ToolExtensions.TranslationsName, Description = "Run the Translations tool, rax-translations, with these arguments.",
        Examples = ["dotnet rax translations compile", "dotnet rax translations --help"])]
    internal static CommandOutcome<CommandUnit> Translations() => MissingExtension(ToolExtensions.Translations);

    internal static CommandOutcome<CommandUnit> MissingExtension(KnownExtension extension)
    {
        string? version = CompatibilitySetAuthority.Current.Train
            .FirstOrDefault(repository => repository.Name == extension.TrainRepository)?.Version;
        return Failure<CommandUnit>(CommandExitCategory.Unavailable, ToolExtensions.MissingCode,
            ToolExtensions.MissingMessage(extension, version, Environment.CurrentDirectory));
    }

    /// <summary>
    /// D082.5: <c>package</c> and <c>bundle</c> take MSBuild properties as <c>dotnet build</c> and <c>dotnet run</c> do,
    /// <c>-p:NAME=VALUE</c> (also <c>-property:</c>, <c>--property:</c> and <c>/p:</c>), which this rewrites to
    /// <c>--property NAME=VALUE</c>. <c>-p</c> with a separate value stays <c>--project</c>, as for <c>dotnet run</c>.
    /// Arguments after <c>--</c> and other commands are unchanged.
    /// </summary>
    internal static string[] RewritePropertyArguments(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments is not ["package" or "bundle", ..]) return arguments;
        var rewritten = new List<string>(arguments.Length + 2);
        bool literal = false;
        foreach (string argument in arguments)
        {
            if (!literal && argument == "--") literal = true;
            string? value = literal ? null : PropertyPrefixes
                .Where(prefix => argument.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(prefix => argument[prefix.Length..])
                .FirstOrDefault();
            if (value is null)
            {
                rewritten.Add(argument);
                continue;
            }
            rewritten.Add("--property");
            rewritten.Add(value);
        }
        return [.. rewritten];
    }

    private static readonly string[] PropertyPrefixes = ["--property:", "-property:", "/property:", "-p:", "/p:"];

    /// <summary>
    /// Runs a command that reports an exit code, and its payload once known. A failure carries the payload in the
    /// envelope's <c>fault.data</c> when the command produced one.
    /// </summary>
    private static Task<CommandOutcome<T>> ExecuteAsync<T>(
        CommandExecutionContext context, string command, Func<Task<int>> operation, Func<T?> result, bool stream)
        where T : class, IToolCommandResult<T> =>
        ExecuteAsync<T>(context, stream, async output =>
        {
            int exitCode = await operation().ConfigureAwait(false);
            T? payload = result();
            if (exitCode == Success && payload is not null)
                return CommandOutcome.Success(payload.WithHumanOutput(output.ToString().TrimEnd()));
            if (exitCode == Cancelled)
                return CommandOutcome.Failure<T>(CommandExitCategory.Cancelled, new CommandFault(CancelledCode, $"The {command} command was cancelled."));
            var fault = new CommandFault("RAXTOOL1000", $"The {command} command did not complete successfully.")
            {
                HelpUri = HelpUri("RAXTOOL1000"),
            };
            string? human = BoundedHumanOutput(output);
            return payload is null
                ? CommandOutcome.Failure<T>(CommandExitCategory.CommandFailure, fault, diagnostics: [], human)
                : CommandOutcome.Failure<T>(CommandExitCategory.CommandFailure, fault, diagnostics: [], human,
                    failureData: CommandFailureData.Create(T.PayloadType, payload, T.JsonTypeInfo));
        });

    /// <summary>The fault code of a cancelled command, the one RunicArtifex.CommandLine reports.</summary>
    internal const string CancelledCode = "RAXCLI4000";

    /// <summary>
    /// Runs a command whose output streams (<paramref name="stream"/>) or is collected for its payload, and maps the
    /// tool's usage and development exceptions to faults with their codes.
    /// </summary>
    internal static async Task<CommandOutcome<T>> ExecuteAsync<T>(
        CommandExecutionContext context,
        bool stream,
        Func<StringWriter, Task<CommandOutcome<T>>> operation)
    {
        // D079.25: a variable of a former name, which 0.25 no longer reads, fails the command before it starts.
        if (RenamedEnvironment.Fault(context.Path, Environment.GetEnvironmentVariable) is { } renamed)
            return Failure<T>(CommandExitCategory.Validation, RenamedEnvironment.DiagnosticId, renamed);
        TextWriter originalOutput = Console.Out;
        TextWriter originalError = Console.Error;
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            // Long-running development output must reach the terminal immediately.
            // JSON invocations reserve stdout for the final command envelope.
            Console.SetOut(stream ? new InvocationTextWriter(context.Console, standardError: false) : output);
            Console.SetError(stream ? new InvocationTextWriter(context.Console, standardError: true) : output);
            return await operation(output).ConfigureAwait(false);
        }
        catch (DevUsageException exception)
        {
            return Failure<T>(CommandExitCategory.Validation, exception.Code, exception.Message, WithDetail(BoundedHumanOutput(output), exception.LocalDetail));
        }
        catch (DevDevelopmentException exception)
        {
            return Failure<T>(exception.Category, exception.Code, exception.Message, WithDetail(BoundedHumanOutput(output), exception.LocalDetail));
        }
        catch (System.Text.Json.JsonException)
        {
            return Failure<T>(CommandExitCategory.HostFailure, "RAXTOOL1003", "MSBuild returned invalid configuration JSON.");
        }
        catch (System.IO.IOException)
        {
            return Failure<T>(CommandExitCategory.CommandFailure, "RAXTOOL1008", "The command could not access a required local file.");
        }
        catch (UnauthorizedAccessException)
        {
            return Failure<T>(CommandExitCategory.CommandFailure, "RAXTOOL1008", "The command could not access a required local file.");
        }
        finally
        {
            Console.SetOut(originalOutput);
            Console.SetError(originalError);
        }
    }

    /// <summary>
    /// Backstop for fault messages: finds any rooted path token (a Unix path
    /// after a boundary, a drive letter path, a UNC path, or any backslash).
    /// </summary>
    internal static bool ContainsRootedPath(string message) =>
        message.Contains('\\') || RootedPath().IsMatch(message);

    [System.Text.RegularExpressions.GeneratedRegex("""(?:^|[\s'"(=:,])(?:/[^\s/]|[A-Za-z]:[\\/])""")]
    private static partial System.Text.RegularExpressions.Regex RootedPath();

    internal static CommandOutcome<T> Failure<T>(
        CommandExitCategory category,
        string code,
        string message,
        string? humanOutput = null)
    {
        bool containsPrivatePath = ContainsRootedPath(message);
        string? detail = containsPrivatePath
            ? string.Concat(humanOutput, message, "\n")
            : humanOutput;
        return CommandOutcome.Failure<T>(
            category,
            new CommandFault(
                code,
                containsPrivatePath
                    ? "The command could not be completed. See the local detail above."
                    : message)
            {
                HelpUri = HelpUri(code),
            },
            diagnostics: [],
            detail);
    }

    /// <summary>
    /// The fault code's entry in the diagnostics catalog at this release's tag. JSON output carries it as
    /// <c>fault.helpUri</c>; human output writes it as <c>Help for {code}: {link}</c> after the fault line.
    /// </summary>
    internal static Uri HelpUri(string code) => new(RaxReleaseLinks.Diagnostic(code), UriKind.Absolute);

    private static string? WithDetail(string? humanOutput, string? localDetail) =>
        string.IsNullOrEmpty(localDetail) ? humanOutput : string.Concat(humanOutput, localDetail);

    private static string? BoundedHumanOutput(StringWriter output)
    {
        string text = output.ToString();
        const int maximum = 64 * 1024;
        if (text.Length == 0) return null;
        return text.Length <= maximum ? text : text[..maximum] + "\n[output truncated]\n";
    }

    private static string Version
    {
        get
        {
            string value = typeof(Program).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion ?? "unknown";
            int metadata = value.IndexOf('+');
            return metadata < 0 ? value : value[..metadata];
        }
    }

}

/// <summary>A command payload that <see cref="Program"/> can also attach to a failed envelope's <c>fault.data</c>.</summary>
internal interface IToolCommandResult<TSelf> where TSelf : class, IToolCommandResult<TSelf>
{
    static abstract string PayloadType { get; }
    static abstract JsonTypeInfo<TSelf> JsonTypeInfo { get; }
    TSelf WithHumanOutput(string humanOutput);
}

internal sealed class InvocationTextWriter(ICommandConsole console, bool standardError) : TextWriter
{
    public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
    public override void Write(string? value)
    {
        if (value is null) return;
        if (standardError) console.WriteErrorAsync(value.AsMemory(), default).AsTask().GetAwaiter().GetResult();
        else console.WriteOutAsync(value.AsMemory(), default).AsTask().GetAwaiter().GetResult();
    }
    public override void Write(char value) => Write(value.ToString());
    public override void Write(ReadOnlySpan<char> value) => Write(value.ToString());
    public override void WriteLine(string? value) => Write(value + NewLine);
}
