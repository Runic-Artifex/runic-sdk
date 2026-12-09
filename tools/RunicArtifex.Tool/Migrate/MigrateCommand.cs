using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.Application.Tool.Migrate;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Application.Tool;

internal static partial class Program
{
    internal const string MigrateJsonOptionName = "--json";

    /// <summary>
    /// <c>rax migrate</c> (D079.10, the rename plan's §4): rewrites a project that uses the names before Runic Artifex
    /// 0.25. It runs from a tool manifest as <c>dotnet rax migrate</c>, or without one as <c>dnx RunicArtifex.Tool
    /// migrate</c>, the usual case, since the project's manifest still names the former tool.
    /// </summary>
    [Command("migrate", Description = "Move a project to the Runic Artifex names of 0.25: package IDs and versions, namespaces, public type and build names, diagnostic IDs, the tool manifest, Translations files and catalogs, and npm packages. Refuses uncommitted changes or a folder outside Git unless --force; exits 2 when something is only reported. --json is the same as --format json.",
        Examples = ["dnx RunicArtifex.Tool migrate --dry-run", "dnx RunicArtifex.Tool migrate", "dotnet rax migrate --include-scripts", "dotnet rax migrate --dry-run --json"])]
    [CommandResult(MigrateCommandResult.PayloadType, typeof(MigrateCommandJsonContext))]
    internal static Task<CommandOutcome<MigrateCommandResult>> Migrate(
        CommandExecutionContext context,
        [Option("--dry-run", Description = "Print what would change, file by file and line by line, and the files it would move or delete, without writing anything.")] bool dryRun,
        [Option("--force", Description = "Run in a Git work tree with uncommitted changes, or in a folder outside Git, where the changes cannot be reviewed or undone with Git.")] bool force,
        [Option("--include-scripts", Description = "Also rewrite scripts, CI workflows, launch settings, .env files and package.json scripts, which are otherwise only reported.")] bool includeScripts,
        [Option(MigrateJsonOptionName, Description = "Write the report as JSON, the same as --format json, which wins when both are given (Runic Artifex DevKit runs migrate --dry-run --json).")] bool json,
        CancellationToken cancellationToken,
        [Option("--directory", "-d", ValueName = "DIR", Description = "The project's root folder. Defaults to the current directory.")] string directory = "") =>
        ExecuteAsync<MigrateCommandResult>(context, stream: false, async output =>
        {
            _ = (json, output);
            MigrateCommandResult result = await MigrationEngine.RunAsync(
                new MigrateOptions(directory, dryRun, force, includeScripts), SystemDoctorRuntime.Instance.FindExecutable,
                cancellationToken).ConfigureAwait(false);
            result = result.WithHumanOutput(result.Describe());
            CommandOutcome<MigrateCommandResult> outcome = CommandOutcome.Success(result);
            // PLAN §4.3: 0 when everything is rewritten, 2 when something is only reported. DevKit reads the report from
            // standard output with either code.
            return result.Reported.Count > 0 ? outcome.WithExitCode(MigrateCommandResult.ReportedExitCode) : outcome;
        });

    /// <summary>
    /// <c>migrate --json</c>: the selector that the flag stands for, <c>--format json</c>, is added so the command writes
    /// the JSON envelope (DevKit reads its <c>payload</c>). Only <c>migrate</c> takes the flag; a selector given beside
    /// it wins.
    /// </summary>
    internal static string[] RewriteMigrateJson(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        int end = Array.IndexOf(arguments, "--");
        int command = Array.IndexOf(arguments, "migrate");
        if (command < 0 || (end >= 0 && command > end)) return arguments;
        IEnumerable<string> options = end < 0 ? arguments : arguments[..end];
        bool flag = false, selector = false;
        foreach (string argument in options)
        {
            if (argument == MigrateJsonOptionName) flag = true;
            if (argument is FormatOptionName or FormerFormatOptionName
                || argument.StartsWith(FormatOptionName + "=", StringComparison.Ordinal)
                || argument.StartsWith(FormerFormatOptionName + "=", StringComparison.Ordinal))
                selector = true;
        }
        if (!flag || selector) return arguments;
        return [.. arguments[..(command + 1)], FormatOptionName, "json", .. arguments[(command + 1)..]];
    }
}
