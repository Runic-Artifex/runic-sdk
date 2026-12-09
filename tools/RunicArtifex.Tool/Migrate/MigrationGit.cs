using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>
/// The Git work tree that holds the migrated folder: its state before the run (D079.10 refuses a dirty tree), the files
/// it lists, and <c>git mv</c> and <c>git rm</c>, so that history follows a moved file (PLAN §4.3).
/// </summary>
internal sealed class MigrationGit
{
    internal const string MoveFailureCode = "RAXTOOL1017";

    private readonly string git;
    private readonly string directory;

    private MigrationGit(string git, string directory)
    {
        this.git = git;
        this.directory = directory;
    }

    /// <summary>The work tree of <paramref name="directory"/>, or null when Git is missing or the folder is outside one.</summary>
    internal static async Task<MigrationGit?> OpenAsync(string directory, Func<string, string?> findExecutable, CancellationToken cancellationToken)
    {
        if (findExecutable("git") is not { } git) return null;
        CommandResult inside = await CommandRunner.RunAsync(git, directory, ["rev-parse", "--is-inside-work-tree"], cancellationToken).ConfigureAwait(false);
        return inside.ExitCode == 0 && inside.StandardOutput.Trim() == "true" ? new MigrationGit(git, directory) : null;
    }

    /// <summary>The changed and untracked paths of the whole work tree, as <c>git status --porcelain</c> lists them.</summary>
    internal async Task<IReadOnlyList<string>> UncommittedAsync(CancellationToken cancellationToken) =>
        Split(await RunAsync(["status", "--porcelain=v1", "-z", "--untracked-files=normal"], cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.Length > 3).Select(entry => entry[3..]).ToArray();

    /// <summary>The tracked and the untracked, not ignored files below the folder, relative to it.</summary>
    internal async Task<IReadOnlyList<string>> FilesAsync(CancellationToken cancellationToken) =>
        Split(await RunAsync(["ls-files", "-z", "--cached", "--others", "--exclude-standard"], cancellationToken).ConfigureAwait(false))
            .Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>The tracked files below the folder, relative to it.</summary>
    internal async Task<IReadOnlySet<string>> TrackedAsync(CancellationToken cancellationToken) =>
        Split(await RunAsync(["ls-files", "-z", "--cached"], cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether Git ignores a path below the folder.</summary>
    internal async Task<bool> IgnoredAsync(string relative, CancellationToken cancellationToken) =>
        (await CommandRunner.RunAsync(git, directory, ["check-ignore", "-q", "--", relative], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    internal Task MoveAsync(string from, string to, CancellationToken cancellationToken) =>
        RunAsync(["mv", "--", from, to], cancellationToken);

    internal Task RemoveAsync(string relative, CancellationToken cancellationToken) =>
        RunAsync(["rm", "-q", "-f", "--", relative], cancellationToken);

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        CommandResult result = await CommandRunner.RunAsync(git, directory, arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new DevDevelopmentException(MoveFailureCode,
                $"{CommandRunner.DescribeProgram("git", arguments)} failed with exit code {result.ExitCode}.",
                $"git {string.Join(' ', arguments)}\n{result.CombinedOutput.Trim()}\n");
        }
        return result.StandardOutput;
    }

    private static IEnumerable<string> Split(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(path => path.Replace(Path.DirectorySeparatorChar, '/'));
}
