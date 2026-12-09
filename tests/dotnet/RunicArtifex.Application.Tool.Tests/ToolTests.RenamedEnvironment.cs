using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RunicArtifex.Application.Views;
using RunicArtifex.CommandLine;
using TUnit.Core;

namespace RunicArtifex.Application.Tool.Tests;

// D079.25: for one minor, a variable of a former name that is set, while its new name is not, fails every command but
// migrate with RAXBRIDGE086; help and version still run. The names come from the generated list (old-names.json), so
// the cases find them by their new names.
internal sealed partial class ToolTests
{
    private static readonly (string Old, string New) FormerServeOnly =
        RenamedEnvironmentVariables.Names.Single(name => name.New == "RAX_APPLICATION_SERVE_ONLY");
    private static readonly (string Old, string New) FormerSigningPassword =
        RenamedEnvironmentVariables.Names.Single(name => name.New == "RAX_SIGNING_PASSWORD");

    [Test, DisplayName("a former variable fails a command and names its new name and rax migrate, never its value")]
    public void RenamedEnvironmentFault()
    {
        var doctor = new CommandPath(["doctor"]);
        Equal(null, RenamedEnvironment.Fault(doctor, _ => null));

        string one = RenamedEnvironment.Fault(doctor, name => name == FormerServeOnly.Old ? "1" : null)!;
        Contains(one, $"The environment variable {FormerServeOnly.Old} is set, but 0.25 renamed it to {FormerServeOnly.New}");
        Contains(one, $"Set {FormerServeOnly.New} instead and remove {FormerServeOnly.Old} from the environment");
        Contains(one, "rax migrate --include-scripts");

        string two = RenamedEnvironment.Fault(doctor,
            name => name == FormerServeOnly.Old || name == FormerSigningPassword.Old ? "secret-value" : null)!;
        Contains(two, $"{FormerServeOnly.Old} (now {FormerServeOnly.New})");
        Contains(two, $"{FormerSigningPassword.Old} (now {FormerSigningPassword.New})");
        Contains(two, "rax migrate --include-scripts");
        DoesNotContain(two, "secret-value");
    }

    [Test, DisplayName("a former variable beside its new name, an empty one, and migrate are not reported")]
    public void RenamedEnvironmentQuietCases()
    {
        var dev = new CommandPath(["dev"]);
        // A launcher that serves releases of both names sets both; the new one applies.
        Equal(null, RenamedEnvironment.Fault(dev, name => name == FormerServeOnly.Old || name == FormerServeOnly.New ? "1" : null));
        // Empty counts as unset, as in the build's guard.
        Equal(null, RenamedEnvironment.Fault(dev, name => name == FormerServeOnly.Old ? "" : null));
        // migrate moves a project to the new names, so it runs with the former ones set.
        Equal(null, RenamedEnvironment.Fault(new CommandPath([RenamedEnvironment.MigrateCommand]), name => name == FormerServeOnly.Old ? "1" : null));
        True(RenamedEnvironment.Applies(new CommandPath(["package", "windows"])), "package windows checks the environment.");
        Equal("RAXBRIDGE086", RenamedEnvironment.DiagnosticId);
    }

    [Test, DisplayName("the tool exits 2 with RAXBRIDGE086 for a former variable, and help, version and migrate still run")]
    public async Task RenamedEnvironmentThroughTheTool()
    {
        using var workspace = new TestWorkspace();
        var former = new Dictionary<string, string> { [FormerSigningPassword.Old] = "not-printed" };

        (int exitCode, string output, _) = await RunToolWithEnvironmentAsync(workspace.Root, former, "doctor");
        Equal(2, exitCode);
        Contains(output, "RAXBRIDGE086");
        Contains(output, $"renamed it to {FormerSigningPassword.New}");
        Contains(output, "rax migrate");
        DoesNotContain(output, "not-printed");

        (exitCode, _, string json) = await RunToolWithEnvironmentAsync(workspace.Root, former, "doctor", "--format", "json");
        Equal(2, exitCode);
        using (JsonDocument document = JsonDocument.Parse(json))
        {
            JsonElement fault = document.RootElement.GetProperty("fault");
            Equal("RAXBRIDGE086", fault.GetProperty("code").GetString());
            string helpUri = fault.GetProperty("helpUri").GetString()!;
            True(helpUri.EndsWith("/docs/diagnostics.md#raxbridge086", StringComparison.Ordinal), helpUri);
        }

        foreach (string[] arguments in new[] { new[] { "--help" }, ["--version"], ["doctor", "--help"] })
        {
            (exitCode, output, _) = await RunToolWithEnvironmentAsync(workspace.Root, former, arguments);
            Equal(0, exitCode);
            DoesNotContain(output, "RAXBRIDGE086");
        }
        // migrate runs (in this folder outside Git it refuses to, RAXTOOL1016), but not for this reason. Before the command
        // ships, `migrate` is an argument of the default command, dev, which reports the variable.
        if (RunicArtifex.Application.Tool.Program.CreateCatalog().TryGetCommand(RenamedEnvironment.MigrateCommand, out _))
        {
            (_, output, _) = await RunToolWithEnvironmentAsync(workspace.Root, former, RenamedEnvironment.MigrateCommand, "--dry-run");
            DoesNotContain(output, "RAXBRIDGE086");
        }
    }

    /// <summary>
    /// Runs the built tool with <paramref name="environment"/> added and every listed variable's former and new names
    /// removed otherwise; returns standard output and error together, and standard output alone.
    /// </summary>
    private static async Task<(int ExitCode, string Output, string StandardOutput)> RunToolWithEnvironmentAsync(
        string workingDirectory, IReadOnlyDictionary<string, string> environment, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } dotnet ? dotnet : "dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(typeof(RunicArtifex.Application.Tool.Program).Assembly.Location);
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);
        foreach (var (old, renamed) in RenamedEnvironmentVariables.Names)
        {
            startInfo.Environment.Remove(old);
            startInfo.Environment.Remove(renamed);
        }
        foreach (var (name, value) in environment) startInfo.Environment[name] = value;
        using Process tool = Process.Start(startInfo)!;
        Task<string> output = tool.StandardOutput.ReadToEndAsync();
        Task<string> error = tool.StandardError.ReadToEndAsync();
        try
        {
            await tool.WaitForExitAsync().WaitAsync(TestTimeouts.Scale(TimeSpan.FromMinutes(2)));
        }
        finally
        {
            if (!tool.HasExited) tool.Kill(entireProcessTree: true);
        }
        string standardOutput = await output;
        return (tool.ExitCode, standardOutput + await error, standardOutput);
    }
}
