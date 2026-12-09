using System;
using System.Linq;
using RunicArtifex.Application.Views;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Application.Tool;

/// <summary>
/// The old-name guard of the tool's environment (D079.25: for one minor): a command fails with
/// <c>RAXBRIDGE086</c> while a variable of a former name is set and its new name is not, since 0.25 reads only the new
/// one. The names come from <see cref="RenamedEnvironmentVariables"/>, which the build's guard uses too (generated from
/// <c>rename/old-names.json</c>). <c>migrate</c> runs regardless, since it moves a project to the new names, and help
/// and version never reach a command.
/// </summary>
internal static class RenamedEnvironment
{
    internal const string MigrateCommand = "migrate";

    /// <summary>The fault code, as the build reports a former name: <c>RAXBRIDGE086</c>.</summary>
    internal const string DiagnosticId = RenamedEnvironmentVariables.DiagnosticId;

    /// <summary>Whether the command at <paramref name="path"/> checks the environment.</summary>
    internal static bool Applies(CommandPath path) => !(path.Count > 0 && path[0] == MigrateCommand);

    /// <summary>
    /// The fault message for the former names that <paramref name="read"/> finds set, or <see langword="null"/> when there
    /// is none or the command does not check. It names variables, never their values.
    /// </summary>
    internal static string? Fault(CommandPath path, Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(read);
        if (!Applies(path)) return null;
        var found = RenamedEnvironmentVariables.FindSet(read);
        return found.Length switch
        {
            0 => null,
            1 => $"The environment variable {found[0].Old} is set, but 0.25 renamed it to {found[0].New}, and the former " +
                $"name no longer applies. Set {found[0].New} instead and remove {found[0].Old} from the environment; " +
                "rax migrate --include-scripts renames it in the project's scripts, launch settings and CI workflows.",
            _ => "Environment variables of former names are set, which 0.25 renamed and no longer reads: " +
                string.Join(", ", found.Select(name => $"{name.Old} (now {name.New})")) +
                ". Set the new names instead and remove the former ones from the environment; rax migrate " +
                "--include-scripts renames them in the project's scripts, launch settings and CI workflows.",
        };
    }
}
