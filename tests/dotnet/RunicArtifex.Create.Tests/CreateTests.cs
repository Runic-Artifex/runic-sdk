using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;
using RunicArtifex.Create;
using TUnit.Core;

namespace RunicArtifex.Create.Tests;

internal sealed class CreateTests
{
    [Test, DisplayName("faults link to their catalog entry at the release tag")]
    public void FaultsLinkToCatalog()
    {
        var outcome = CreateApplication.Failure(RunicArtifex.CommandLine.CommandExitCategory.Usage, "RAXCREATE002", "Invalid name.");
        Equal("RAXCREATE002", outcome.Fault!.Code);
        string help = outcome.HumanOutput ?? string.Empty;
        True(help.StartsWith("Help for RAXCREATE002: https://github.com/Runic-Artifex/sdk/blob/v", StringComparison.Ordinal)
            && help.EndsWith("/docs/diagnostics.md#raxcreate002\n", StringComparison.Ordinal), help);
    }

    [Test, DisplayName("the option model mirrors the template's visible choices")]
    public void ModelMirrorsTemplate()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        Equal("frontend,angular-build,package-manager,host,linux-gtk,desktop-server,view-models,editor", string.Join(',', model.Options.Select(option => option.LongName)));
        // Runic Artifex Desktop and ReactiveUI are the defaults and are listed first (D018.1, D018.9); GTK 3 is the Linux default;
        // the native Desktop server is the default server (D053.24); the Angular CLI builds Angular by default (D066.21).
        Equal("react,cli,npm,desktop,3,native,reactiveui,none", string.Join(',', model.Options.Select(option => option.Default.Value)));
        Equal("react,vue,svelte,sveltekit,angular", string.Join(',', model.Options[0].Choices.Select(choice => choice.Value)));
        Equal("cli,vite", string.Join(',', model.Options[1].Choices.Select(choice => choice.Value)));
        Equal("npm,pnpm,bun", string.Join(',', model.Options[2].Choices.Select(choice => choice.Value)));
        // W319-003 D19 tmpl-03: the host and the Linux GTK version are separate choices; desktop-gtk4 is gone.
        Equal("desktop,cswebui", string.Join(',', model.Options[3].Choices.Select(choice => choice.Value)));
        Equal("3,4", string.Join(',', model.Options[4].Choices.Select(choice => choice.Value)));
        Equal("native,kestrel", string.Join(',', model.Options[5].Choices.Select(choice => choice.Value)));
        Equal("reactiveui,toolkit", string.Join(',', model.Options[6].Choices.Select(choice => choice.Value)));
        Equal("Angular CLI", model.Options[1].Find("cli")!.DisplayName);
        Equal("Vite", model.Options[1].Find("vite")!.DisplayName);
        Equal("Runic Artifex Desktop", model.Options[3].Find("desktop")!.DisplayName);
        True(model.Options[3].Find("desktop")!.Description.StartsWith("Opens a native window", StringComparison.Ordinal), "Runic Desktop says it opens a native window");
        True(model.Options[3].Find("cswebui")!.Description.StartsWith("Opens a browser window", StringComparison.Ordinal), "CS-WebUI says it opens a browser window");
        Equal("GTK 4", model.Options[4].Find("4")!.DisplayName);
        Equal("Native", model.Options[5].Find("native")!.DisplayName);
        Equal("CommunityToolkit.Mvvm", model.Options[6].Find("toolkit")!.DisplayName);
        // D066.25 1: .vscode/ behind --editor vscode, off by default.
        Equal("none,vscode", string.Join(',', model.Options[7].Choices.Select(choice => choice.Value)));
        Equal("VS Code", model.Options[7].Find("vscode")!.DisplayName);
        True(model.Options.All(option => option.Choices.All(choice => choice.Description.Length > 0)), "every choice is described");
        Equal("tests,translations,nix,packaging,restore", string.Join(',', model.Toggles.Select(toggle => toggle.LongName)));
        Equal("Test project", model.Toggles[0].DisplayName);
        Equal("Translations", model.Toggles[1].DisplayName);
        Equal("Nix flake", model.Toggles[2].DisplayName);
        Equal("Packaging manifests", model.Toggles[3].DisplayName);
        Equal("Restore packages", model.Toggles[4].DisplayName);
        // Text parameters are options generated from the model: --library and --application-id.
        Equal("library,application-id", string.Join(',', model.Texts.Select(text => text.LongName)));
        Equal("Library project", model.Texts[0].DisplayName);
        Equal("Application ID", model.Texts[1].DisplayName);
        True(model.Toggles.All(toggle => toggle.Description.Length > 0), "every toggle is described");
        Equal(string.Join(',', model.Toggles.Select(toggle => toggle.LongName)), string.Join(',', RunicArtifex.Create.Program.ToggleFlags));
    }

    [Test, DisplayName("the creator exposes a flag for every template option")]
    public void CreatorExposesEveryOption()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        Equal(string.Join(',', model.Options.Select(option => option.LongName)), string.Join(',', RunicArtifex.Create.Program.OptionFlags));
    }

    // W319-003 create-05: the template's text parameters are creator options generated from its model.
    [Test, DisplayName("text parameters are options generated from the template model")]
    public void TextParametersComeFromTheModel()
    {
        TemplateOptionModel parsed = TemplateOptionModel.Parse(
            """{ "symbols": { "applicationId": { "type": "parameter", "datatype": "text", "displayName": "Application ID", "description": "The ID." }, "publisher": { "type": "parameter", "datatype": "string" }, "hiddenText": { "type": "parameter", "datatype": "text" } } }""",
            """{ "symbolInfo": { "applicationId": { "longName": "application-id" }, "hiddenText": { "isHidden": true } } }""");
        Equal("application-id,publisher", string.Join(',', parsed.Texts.Select(text => text.LongName)));
        Equal("--application-id", parsed.Texts[0].Flag);

        // A text option never shadows one of the creator's own options.
        TemplateOptionModel model = TemplateOptionModel.Load();
        string[] fixedFlags = [.. RunicArtifex.Create.Program.OptionFlags, .. RunicArtifex.Create.Program.ToggleFlags,
            "output", "yes", "dry-run", "template-source", "force", "no-install", "format"];
        True(model.Texts.All(text => !fixedFlags.Contains(text.LongName)), "a text option shadows a creator option");

        (int exitCode, string output, string error) = Run("MyApp", "--application-id", "org.example.Notes", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        using (JsonDocument document = JsonDocument.Parse(output))
        {
            JsonElement payload = document.RootElement.GetProperty("payload");
            Equal("org.example.Notes", payload.GetProperty("textOptions").GetProperty("application-id").GetString());
            True(payload.GetProperty("commands")[1].GetString()!.EndsWith(" --application-id org.example.Notes", StringComparison.Ordinal), output);
            True(payload.GetProperty("reproduceCommand").GetString()!.EndsWith(" --application-id org.example.Notes", StringComparison.Ordinal), output);
        }
        // Without a value the template computes its default, so the commands leave the option out.
        (exitCode, output, _) = Run("MyApp", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        True(!output.Contains("--application-id", StringComparison.Ordinal), output);
        (_, string help, _) = Run("--help");
        True(help.Contains("--application-id", StringComparison.Ordinal), help);
    }

    // sdk#1386: --library does not support --translations or --nix yet. dotnet new leaves them out with a warning; the
    // creator refuses them, naming each, so its JSON output never reports an option the project does not have.
    [Test, DisplayName("--library with --translations or --nix is RAXCREATE006, naming the options")]
    public void LibraryRefusesUnsupportedOptions()
    {
        foreach ((string[] options, string named) in new[]
        {
            (new[] { "--translations", "--nix" }, "--translations or --nix"),
            (new[] { "--translations" }, "--translations"),
            (new[] { "--nix" }, "--nix"),
        })
        {
            (int exitCode, string output, _) = Run(["MyApp", "--library", "MyApp.Core", .. options, "--yes", "--dry-run", "--format", "json"]);
            Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement fault = document.RootElement.GetProperty("fault");
            Equal("RAXCREATE006", fault.GetProperty("code").GetString());
            True(fault.GetProperty("message").GetString()!.StartsWith($"--library does not support {named} yet.", StringComparison.Ordinal), output);
        }
        // Without --library they apply; --library alone is a solution.
        (int code, string plain, string error) = Run("MyApp", "--translations", "--nix", "--yes", "--dry-run", "--format", "json");
        Equal("0", code.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(plain.Contains(" --translations --nix", StringComparison.Ordinal), plain);
        (code, string library, error) = Run("MyApp", "--library", "MyApp.Core", "--tests", "--yes", "--dry-run", "--format", "json");
        Equal("0", code.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(library.Contains(" --library MyApp.Core", StringComparison.Ordinal), library);
    }

    [Test, DisplayName("--force creates the project in a directory that is not empty")]
    public void ForceAllowsANonEmptyDirectory()
    {
        string destination = Path.Combine(Path.GetTempPath(), "rax-create-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "notes.txt"), "kept");
        try
        {
            // A directory that is not empty is a conflict with existing data: a command failure, exit code 1.
            (int exitCode, string output, _) = Run("MyApp", "-o", destination, "--yes", "--dry-run", "--format", "json");
            Equal("1", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
            True(output.Contains("RAXCREATE003", StringComparison.Ordinal), output);

            (exitCode, output, string error) = Run("MyApp", "-o", destination, "--force", "--yes", "--dry-run", "--format", "json");
            Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement payload = document.RootElement.GetProperty("payload");
            True(payload.GetProperty("commands")[1].GetString()!.EndsWith(" --force", StringComparison.Ordinal), output);
            True(payload.GetProperty("reproduceCommand").GetString()!.EndsWith(" --force", StringComparison.Ordinal), output);
            Equal("kept", File.ReadAllText(Path.Combine(destination, "notes.txt")));
        }
        finally
        {
            Directory.Delete(destination, recursive: true);
        }
    }

    [Test, DisplayName("--no-install uses the installed template")]
    public void NoInstallSkipsTheTemplateInstall()
    {
        (int exitCode, string output, string error) = Run("MyApp", "--no-install", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        using (JsonDocument document = JsonDocument.Parse(output))
        {
            JsonElement payload = document.RootElement.GetProperty("payload");
            Equal(1, payload.GetProperty("commands").GetArrayLength());
            True(payload.GetProperty("commands")[0].GetString()!.StartsWith("dotnet new rax-app ", StringComparison.Ordinal), output);
            True(payload.GetProperty("reproduceCommand").GetString()!.EndsWith(" --no-install", StringComparison.Ordinal), output);
        }
        (_, string human, _) = Run("MyApp", "--no-install", "--yes", "--dry-run");
        True(!human.Contains("dotnet new install", StringComparison.Ordinal), human);
    }

    [Test, DisplayName("explicit choices match case-insensitively and reject unknown values")]
    public void ExplicitChoicesAreValidated()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        True(CreateApplication.TryResolveExplicit(model,
            new Dictionary<string, string> { ["frontend"] = "Svelte", ["host"] = "", ["view-models"] = "reactiveui" },
            out Dictionary<string, TemplateChoice> choices, out _), "valid choices resolve");
        Equal("svelte", choices["frontend"].Value);
        True(!choices.ContainsKey("host"), "an empty value is left for the prompt or default");
        True(!CreateApplication.TryResolveExplicit(model,
            new Dictionary<string, string> { ["package-manager"] = "yarn" }, out _, out string? error), "unknown choice fails");
        Equal("Unknown --package-manager 'yarn'. Choose npm, pnpm, bun.", error);
    }

    [Test, DisplayName("--linux-gtk passes the GTK version through to dotnet new")]
    public void LinuxGtkPassesThrough()
    {
        (int exitCode, string output, string error) = Run("MyApp", "--host", "desktop", "--linux-gtk", "4", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(ResultProperty(output, "reproduceCommand").Contains("--host desktop --linux-gtk 4 --desktop-server native --view-models", StringComparison.Ordinal), output);
        using (JsonDocument document = JsonDocument.Parse(output))
            Equal("4", document.RootElement.GetProperty("payload").GetProperty("options").GetProperty("linux-gtk").GetString());

        // A CS-WebUI project does not use Desktop's GTK, so the creator leaves --linux-gtk out unless it is passed.
        (exitCode, output, error) = Run("MyApp", "--host", "cswebui", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(!ResultProperty(output, "reproduceCommand").Contains("--linux-gtk", StringComparison.Ordinal), output);
        using (JsonDocument document = JsonDocument.Parse(output))
            True(!document.RootElement.GetProperty("payload").GetProperty("options").TryGetProperty("linux-gtk", out _), output);
        (exitCode, output, error) = Run("MyApp", "--host", "cswebui", "--linux-gtk", "4", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(ResultProperty(output, "reproduceCommand").Contains("--host cswebui --linux-gtk 4", StringComparison.Ordinal), output);

        (exitCode, _, _) = Run("MyApp", "--linux-gtk", "5", "--yes", "--dry-run", "--format", "json");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        (exitCode, _, _) = Run("MyApp", "--host", "desktop-gtk4", "--yes", "--dry-run", "--format", "json");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // D066.25 1: --editor vscode adds .vscode/; the default, none, adds nothing, so the commands leave it out.
    [Test, DisplayName("--editor vscode passes through to dotnet new, and none is left out")]
    public void EditorPassesThrough()
    {
        (int exitCode, string output, string error) = Run("MyApp", "--editor", "vscode", "--tests", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(ResultProperty(output, "reproduceCommand").EndsWith("--view-models reactiveui --editor vscode --tests", StringComparison.Ordinal), output);
        using (JsonDocument document = JsonDocument.Parse(output))
            Equal("vscode", document.RootElement.GetProperty("payload").GetProperty("options").GetProperty("editor").GetString());

        foreach (string[] arguments in new[] { new[] { "MyApp", "--yes", "--dry-run", "--format", "json" }, ["MyApp", "--editor", "none", "--yes", "--dry-run", "--format", "json"] })
        {
            (exitCode, output, error) = Run(arguments);
            Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
            True(!output.Contains("--editor", StringComparison.Ordinal), output);
            using JsonDocument document = JsonDocument.Parse(output);
            Equal("none", document.RootElement.GetProperty("payload").GetProperty("options").GetProperty("editor").GetString());
        }

        (exitCode, _, _) = Run("MyApp", "--editor", "rider", "--yes", "--dry-run", "--format", "json");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Test, DisplayName("--angular-build is asked for and printed only for Angular")]
    public void AngularBuildPassesThrough()
    {
        (int exitCode, string output, string error) = Run("MyApp", "--frontend", "angular", "--angular-build", "vite", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(ResultProperty(output, "reproduceCommand").Contains("--frontend angular --angular-build vite --package-manager", StringComparison.Ordinal), output);
        using (JsonDocument document = JsonDocument.Parse(output))
            Equal("vite", document.RootElement.GetProperty("payload").GetProperty("options").GetProperty("angular-build").GetString());

        // The Angular CLI is the default for Angular.
        (exitCode, output, error) = Run("MyApp", "--frontend", "angular", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(ResultProperty(output, "reproduceCommand").Contains("--frontend angular --angular-build cli --package-manager", StringComparison.Ordinal), output);

        // The other frontends build with Vite, so the creator leaves --angular-build out unless it is passed.
        (exitCode, output, error) = Run("MyApp", "--frontend", "vue", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        True(!ResultProperty(output, "reproduceCommand").Contains("--angular-build", StringComparison.Ordinal), output);
        using (JsonDocument document = JsonDocument.Parse(output))
            True(!document.RootElement.GetProperty("payload").GetProperty("options").TryGetProperty("angular-build", out _), output);

        (exitCode, _, _) = Run("MyApp", "--frontend", "angular", "--angular-build", "webpack", "--yes", "--dry-run", "--format", "json");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Test, DisplayName("project names start with a letter")]
    public void ProjectNamesAreValidated()
    {
        foreach (string name in new[] { "MyApp", "my-app", "Company.Product", "a" })
            True(CreateApplication.IsValidName(name), name);
        foreach (string name in new[] { "", "9lives", "-app", "my app", "../escape", "app/child" })
            True(!CreateApplication.IsValidName(name), name);
    }

    [Test, DisplayName("the template install is checked with English SDK messages")]
    public void InstallCheckDoesNotDependOnSdkLanguage()
    {
        // W319-003 create-09: exit code 106 covers other install failures too, and a localized SDK does not print
        // "is already installed", which turned an installed template into RAXCREATE004.
        var install = CreateApplication.CreateDotNetStartInfo(["new", "install", "RunicArtifex.Application.Templates@1.0.0"], capture: true, json: false);
        Equal("en", install.Environment["DOTNET_CLI_UI_LANGUAGE"]);
        Equal("new|install|RunicArtifex.Application.Templates@1.0.0", string.Join('|', install.ArgumentList));
        True(install.RedirectStandardOutput && install.RedirectStandardError, "the install output is captured");
        // dotnet new rax-app writes to the terminal in the user's language.
        var create = CreateApplication.CreateDotNetStartInfo(["new", "rax-app"], capture: false, json: false);
        True(!create.Environment.ContainsKey("DOTNET_CLI_UI_LANGUAGE") || create.Environment["DOTNET_CLI_UI_LANGUAGE"] == Environment.GetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE"),
            "dotnet new keeps the user's language");

        True(CreateApplication.IsAlreadyInstalled(106, "The following template packages will be installed:\n   RunicArtifex.Application.Templates@1.0.0\n\nRunicArtifex.Application.Templates@1.0.0 is already installed."), "already installed");
        True(!CreateApplication.IsAlreadyInstalled(106, "RunicArtifex.Application.Templates@9.9.9 could not be installed, the package does not exist."), "another 106 failure");
        True(!CreateApplication.IsAlreadyInstalled(1, "is already installed"), "another exit code");
    }

    [Test, DisplayName("plans print the same choices for dotnet new and the creator")]
    public void PlansAreReproducible()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        CreatePlan plan = new("MyApp", null, "1.2.3-preview.4",
            model.Options.Select(option => new OptionSelection(option, option.Choices[^1])).ToArray(), null);
        Equal("dotnet new install RunicArtifex.Application.Templates@1.2.3-preview.4", plan.InstallCommand);
        Equal("dotnet new rax-app --name MyApp --frontend angular --angular-build vite --package-manager bun --host cswebui --linux-gtk 4 --desktop-server kestrel --view-models toolkit --editor vscode", plan.CreateCommand);
        Equal("dnx RunicArtifex.Create@1.2.3-preview.4 -- MyApp --frontend angular --angular-build vite --package-manager bun --host cswebui --linux-gtk 4 --desktop-server kestrel --view-models toolkit --editor vscode", plan.CreatorCommand);
        Equal("Angular · Vite · Bun · CS-WebUI · GTK 4 · Kestrel · CommunityToolkit.Mvvm · VS Code", plan.Summary);
        Equal("cd MyApp|dotnet tool restore|dotnet rax dev", string.Join('|', plan.NextSteps));
    }

    [Test, DisplayName("plans quote values a shell would split")]
    public void PlansQuoteShellValues()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        CreatePlan plan = new("MyApp", "My Projects/it's", "1.0.0",
            model.Options.Select(option => new OptionSelection(option, option.Default)).ToArray(), "/feeds/local nuget");
        Equal("dotnet new install RunicArtifex.Application.Templates@1.0.0 --nuget-source '/feeds/local nuget'", plan.InstallCommand);
        True(plan.CreateCommand.Contains("--output 'My Projects/it'\"'\"'s'", StringComparison.Ordinal), plan.CreateCommand);
        True(plan.CreatorCommand.Contains("--output 'My Projects/it'\"'\"'s'", StringComparison.Ordinal), plan.CreatorCommand);
        Equal("cd 'My Projects/it'\"'\"'s'", plan.NextSteps[0]);
    }

    [Test, DisplayName("-o and --output choose the destination as they do for dotnet new")]
    public void OutputChoosesTheDestination()
    {
        string destination = Path.Combine(Path.GetTempPath(), "rax-create-" + Guid.NewGuid().ToString("N"), "apps", "MyApp");
        foreach (string flag in new[] { "-o", "--output" })
        {
            (int exitCode, string output, string error) = Run("MyApp", flag, destination, "--yes", "--dry-run", "--format", "json");
            Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
            Equal(destination, ResultProperty(output, "directory"));
            Equal(Path.GetFullPath(destination), ResultProperty(output, "fullPath"));
            True(ResultProperty(output, "reproduceCommand").Contains("--output ", StringComparison.Ordinal), output);
            True(!Directory.Exists(destination), destination);
        }
    }

    // W319-003 D46: the hidden former name of --output and its conflict diagnostic RAXCREATE006 are gone.
    [Test, DisplayName("--directory is no longer an option")]
    public void DirectoryIsNotAnOption()
    {
        string destination = Path.Combine(Path.GetTempPath(), "rax-create-" + Guid.NewGuid().ToString("N"));
        (int exitCode, _, string error) = Run("MyApp", "--directory", destination, "--yes", "--dry-run");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        True(error.Contains("--directory", StringComparison.Ordinal) && !error.Contains("RAXCREATE006", StringComparison.Ordinal), error);
        True(!Directory.Exists(destination), destination);

        (_, string help, _) = Run("--help");
        True(help.Contains("--output", StringComparison.Ordinal), help);
        True(!help.Contains("--directory", StringComparison.Ordinal), help);
    }

    // W319-003 create-04: the creator's grammar is its one command, so "create" is not a command spelling.
    [Test, DisplayName("create is the root command, not a command spelling")]
    public void CreateIsTheRootCommand()
    {
        (int exitCode, string output, string error) = Run("create", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + error);
        Equal("create", ResultProperty(output, "name"));
        using (JsonDocument document = JsonDocument.Parse(output))
            Equal("create", document.RootElement.GetProperty("command").GetString());

        (exitCode, _, error) = Run("create", "MyApp", "--yes", "--dry-run");
        Equal("2", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        True(error.Length > 0, "two positionals are a usage error");

        (exitCode, string help, _) = Run("--help");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        True(help.Contains("Create a Runic Artifex application.", StringComparison.Ordinal), help);
        True(help.Contains("--frontend", StringComparison.Ordinal), help);
    }

    // W319-003 D13: 0 success, 1 the project could not be created, 2 usage or validation,
    // 3 internal failure, 130 cancelled. Runic Artifex Command Line's default policy has these codes.
    [Test, DisplayName("exit codes follow the Runic tool table")]
    public void ExitCodesFollowTheToolTable()
    {
        IExitCodePolicy policy = RunicArtifex.Create.Program.CreateApp(new CaptureConsole(), _ => null).ExitCodePolicy;
        string codes = string.Join(",", Enum.GetValues<CommandExitCategory>().Select(category =>
            $"{category}={policy.GetExitCode(category).ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        Equal(
            "Success=0,Usage=2,Validation=2,Cancelled=130,Unavailable=1,CommandFailure=1,HostFailure=3",
            codes);
    }

    [Test, DisplayName("--format selects JSON output")]
    public void FormatSelectsJson()
    {
        (int exitCode, string output, _) = Run("MyApp", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Equal("MyApp", ResultProperty(output, "directory"));
    }

    // rax.create/2 names its properties in camelCase. RunicArtifex.CommandLine 0.6.0-preview.3 and later
    // serialize through the JSON context's options, so the names must not depend on them.
    [Test, DisplayName("rax.create/2 writes its camelCase payload")]
    public void JsonPayloadKeepsItsContract()
    {
        (int exitCode, string output, _) = Run("MyApp", "--yes", "--dry-run", "--format", "json");
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement root = document.RootElement;
        Equal("rax.create/2", root.GetProperty("payloadType").GetString());
        JsonElement payload = root.GetProperty("payload");
        Equal(
            "name,directory,fullPath,version,options,toggles,textOptions,commands,reproduceCommand,created",
            string.Join(",", payload.EnumerateObject().Select(property => property.Name)));
        // Options and toggles are keyed by the template's option names, not by a naming policy.
        Equal(string.Join(",", RunicArtifex.Create.Program.OptionFlags.Where(flag => flag != "angular-build")),
            string.Join(",", payload.GetProperty("options").EnumerateObject().Select(property => property.Name)));
        Equal("tests=False,translations=False,nix=False,packaging=False,restore=False",
            string.Join(",", payload.GetProperty("toggles").EnumerateObject().Select(property => $"{property.Name}={property.Value.GetBoolean()}")));
        Equal(Path.GetFullPath("MyApp"), payload.GetProperty("fullPath").GetString());
        True(!payload.GetProperty("created").GetBoolean(), "a dry run creates nothing");
    }

    [Test, DisplayName("rax.create/2 serializes to the documented JSON text")]
    public void JsonPayloadSnapshot()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        OptionSelection[] defaults = ReactDefaults(model);
        CreatePlan plan = new("MyApp", "apps/MyApp", "1.0.0", defaults, null, [model.Toggles[0]]);
        CreateResult result = CreateApplication.ResultOf(model, plan, "/work/apps/MyApp", created: true);
        Equal(
            "{\"name\":\"MyApp\",\"directory\":\"apps/MyApp\",\"fullPath\":\"/work/apps/MyApp\",\"version\":\"1.0.0\"," +
            "\"options\":{\"frontend\":\"react\",\"package-manager\":\"npm\",\"host\":\"desktop\",\"linux-gtk\":\"3\",\"desktop-server\":\"native\",\"view-models\":\"reactiveui\",\"editor\":\"none\"}," +
            "\"toggles\":{\"tests\":true,\"translations\":false,\"nix\":false,\"packaging\":false,\"restore\":false}," +
            "\"textOptions\":{}," +
            "\"commands\":[\"dotnet new install RunicArtifex.Application.Templates@1.0.0\"," +
            "\"dotnet new rax-app --name MyApp --output apps/MyApp --frontend react --package-manager npm --host desktop --linux-gtk 3 --desktop-server native --view-models reactiveui --tests\"]," +
            "\"reproduceCommand\":\"dnx RunicArtifex.Create@1.0.0 -- MyApp --output apps/MyApp --frontend react --package-manager npm --host desktop --linux-gtk 3 --desktop-server native --view-models reactiveui --tests\"," +
            "\"created\":true}",
            JsonSerializer.Serialize(result, CreateJsonContext.Default.CreateResult));
    }

    // The questions are Command Line prompts on standard error, so redirected standard output still asks. Without a
    // terminal that can redraw they are numbered plain lines answered with a line of input; Enter takes the default.
    [Test, DisplayName("an interactive console asks each question on standard error")]
    public void InteractiveConsoleAsks()
    {
        var console = new CaptureConsole { IsInteractive = true, Answers = new(["2", "", "", "", "", "", "", "y", "", "", "", ""]) };
        int exitCode = RunicArtifex.Create.Program.CreateApp(console, _ => null).RunAsync(["MyApp", "--dry-run"]).GetAwaiter().GetResult();
        True(exitCode == 0, console.Error.ToString());
        True(console.Answers.Count == 0, "Every question was asked.");
        string error = console.Error.ToString();
        True(error.Contains("Create a Runic Artifex application", StringComparison.Ordinal), error);
        True(error.Contains("Frontend", StringComparison.Ordinal) && error.Contains("Test project", StringComparison.Ordinal), error);
        string output = console.Output.ToString();
        True(output.Contains("dotnet new rax-app --name MyApp --frontend vue", StringComparison.Ordinal), output);
        True(output.Contains("--tests", StringComparison.Ordinal) && !output.Contains("--nix", StringComparison.Ordinal)
            && !output.Contains("--translations", StringComparison.Ordinal), output);
    }

    [Test, DisplayName("RAX_COMMANDLINE_NO_INPUT uses the defaults instead of asking")]
    public void NoInputDoesNotAsk()
    {
        var console = new CaptureConsole { IsInteractive = true, Answers = new(["2"]) };
        int exitCode = RunicArtifex.Create.Program.CreateApp(console, name => name == "RAX_COMMANDLINE_NO_INPUT" ? "1" : null)
            .RunAsync(["MyApp", "--dry-run"]).GetAwaiter().GetResult();
        Equal("0", exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) + console.Error);
        True(console.Answers.Count == 1, "No question was asked.");
        True(console.Output.ToString().Contains("dotnet new rax-app --name MyApp --frontend react", StringComparison.Ordinal), console.Output.ToString());
    }

    private static (int ExitCode, string Output, string Error) Run(params string[] arguments)
    {
        var console = new CaptureConsole();
        int exitCode = RunicArtifex.Create.Program.CreateApp(console, _ => null).RunAsync(arguments).GetAwaiter().GetResult();
        return (exitCode, console.Output.ToString(), console.Error.ToString());
    }

    // The default choices as the creator selects them for React: without --angular-build, which only Angular uses.
    private static OptionSelection[] ReactDefaults(TemplateOptionModel model) =>
        model.Options.Where(option => option.LongName != "angular-build").Select(option => new OptionSelection(option, option.Default)).ToArray();

    private static string ResultProperty(string json, string name)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("payload").GetProperty(name).GetString() ?? "";
    }

    private sealed class CaptureConsole : ICommandConsole
    {
        public StringBuilder Output { get; } = new();
        public StringBuilder Error { get; } = new();
        public bool IsErrorRedirected => true;
        public bool IsInputRedirected => true;
        public bool IsInteractive { get; init; }
        public bool IsOutputRedirected => true;
        public Queue<string> Answers { get; init; } = new();
        public ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(Answers.TryDequeue(out string? answer) ? answer : null);

        public ValueTask WriteErrorAsync(ReadOnlyMemory<char> value, CancellationToken cancellationToken)
        {
            Error.Append(value.Span);
            return ValueTask.CompletedTask;
        }

        public ValueTask WriteOutAsync(ReadOnlyMemory<char> value, CancellationToken cancellationToken)
        {
            Output.Append(value.Span);
            return ValueTask.CompletedTask;
        }

        public ValueTask WriteOutBytesAsync(ReadOnlyMemory<byte> value, CancellationToken cancellationToken)
        {
            Output.Append(Encoding.UTF8.GetString(value.Span));
            return ValueTask.CompletedTask;
        }
    }

    [Test, DisplayName("the test project toggle is a presence flag in every command")]
    public void TestsTogglePassesThrough()
    {
        TemplateOptionModel model = TemplateOptionModel.Load();
        OptionSelection[] defaults = ReactDefaults(model);
        CreatePlan plan = new("MyApp", null, "1.0.0", defaults, null, [model.Toggles[0]]);
        Equal("dotnet new rax-app --name MyApp --frontend react --package-manager npm --host desktop --linux-gtk 3 --desktop-server native --view-models reactiveui --tests", plan.CreateCommand);
        Equal("dnx RunicArtifex.Create@1.0.0 -- MyApp --frontend react --package-manager npm --host desktop --linux-gtk 3 --desktop-server native --view-models reactiveui --tests", plan.CreatorCommand);
        True(plan.Summary.EndsWith(" · Test project", StringComparison.Ordinal), plan.Summary);
        Equal("dotnet test --project MyApp.Tests", plan.NextSteps[^1]);

        CreatePlan without = new("MyApp", null, "1.0.0", defaults, null);
        True(!without.CreateCommand.Contains("--tests", StringComparison.Ordinal), without.CreateCommand);
        Equal("cd MyApp|dotnet tool restore|dotnet rax dev", string.Join('|', without.NextSteps));

        True(Throws(() => TemplateOptionModel.Parse(
            """{ "symbols": { "tests": { "type": "parameter", "datatype": "bool", "defaultValue": "true" } } }""", "{}")),
            "a Boolean parameter that defaults to true is rejected");
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (System.IO.InvalidDataException) { return true; }
    }

    private static void Equal(int expected, int actual) =>
        Equal(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), actual.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static void Equal(string? expected, string? actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected '{expected}' but found '{actual}'.");
    }

    private static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
