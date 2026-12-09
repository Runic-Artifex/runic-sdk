using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>The options of <c>rax migrate</c>.</summary>
internal sealed record MigrateOptions(string Directory, bool DryRun, bool Force, bool IncludeScripts);

/// <summary>
/// <c>rax migrate</c> (D079.10, PLAN §4): moves a user project from the names before the rename (0.24) to the
/// Runic Artifex names (0.25). It refuses a dirty Git tree or a folder outside Git unless forced, rewrites the files of
/// PLAN §4.2's table from the embedded map, moves files with <c>git mv</c>, and reports what it left alone.
/// </summary>
internal static class MigrationEngine
{
    internal const string DirtyCode = "RAXTOOL1015";
    internal const string OutsideGitCode = "RAXTOOL1016";

    private static readonly string[] SkippedDirectories = [".git", "node_modules", "bin", "obj"];

    internal static async Task<MigrateCommandResult> RunAsync(
        MigrateOptions options, Func<string, string?> findExecutable, CancellationToken cancellationToken)
    {
        string root = Path.GetFullPath(options.Directory.Length == 0 ? Environment.CurrentDirectory : options.Directory);
        if (!Directory.Exists(root))
        {
            throw new DevDevelopmentException("RAXTOOL1008", "The folder to migrate does not exist.", $"Folder: {root}\n",
                CommandExitCategory.Unavailable);
        }
        MigrationGit? git = await MigrationGit.OpenAsync(root, findExecutable, cancellationToken).ConfigureAwait(false);
        if (git is null && !options.Force)
        {
            throw new DevDevelopmentException(OutsideGitCode,
                "The folder is not in a Git work tree, so rax migrate's changes could not be reviewed or undone. Commit the project to Git first, or pass --force.",
                $"Folder: {root}\n");
        }
        if (git is not null && !options.Force)
        {
            IReadOnlyList<string> uncommitted = await git.UncommittedAsync(cancellationToken).ConfigureAwait(false);
            if (uncommitted.Count > 0)
            {
                throw new DevDevelopmentException(DirtyCode,
                    $"The Git work tree has {uncommitted.Count} uncommitted {(uncommitted.Count == 1 ? "change" : "changes")}. Commit or stash them first, so that rax migrate's changes can be reviewed on their own, or pass --force.",
                    "Uncommitted:\n" + string.Concat(uncommitted.Take(20).Select(path => "  " + path + "\n")));
            }
        }

        MigrationMap map = MigrationMap.Current;
        var rules = new MigrationRules(map, NuGetVersion, NpmVersion);
        IReadOnlyList<string> files = git is null
            ? Walk(root)
            : await git.FilesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlySet<string> tracked = git is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : await git.TrackedAsync(cancellationToken).ConfigureAwait(false);

        var rewritten = new List<MigrationRewritten>();
        var reported = new List<MigrationReported>();
        var deleted = new List<MigrationDeleted>();
        var writes = new List<(string Path, string Text, bool Bom)>();
        var projectFiles = new HashSet<string>(StringComparer.Ordinal);
        var kinds = new HashSet<MigrationFileKind>();
        foreach (string relative in files.Order(StringComparer.Ordinal))
        {
            string full = Path.Combine(root, relative);
            MigrationFileKind kind = MigrationRules.Classify(relative);
            if (kind == MigrationFileKind.None || !File.Exists(full)) continue;
            byte[] bytes = File.ReadAllBytes(full);
            if (!TryDecode(bytes, out string text, out bool bom)) continue;
            if (kind == MigrationFileKind.PackagesLock)
            {
                if (map.Packages.Keys.Any(id => text.Contains("\"" + id + "\"", StringComparison.OrdinalIgnoreCase)))
                {
                    deleted.Add(new MigrationDeleted(relative, "it locks the old package IDs; dotnet restore --force-evaluate writes it again"));
                    kinds.Add(kind);
                }
                continue;
            }
            var file = new FileRewrite(relative, text);
            if (kind == MigrationFileKind.ToolManifest)
            {
                ToolManifestRewrite.Apply(file, map, NuGetVersion);
            }
            else if (kind == MigrationFileKind.TranslationsProject && !TranslationsProject(text))
            {
                file.Report(0, relative, null, MigrationRules.ProjectFileReason);
            }
            else
            {
                if (kind == MigrationFileKind.TranslationsProject) projectFiles.Add(relative);
                rules.Apply(file, kind, options.IncludeScripts);
            }
            if (file.Changed)
            {
                rewritten.Add(new MigrationRewritten(relative, [.. file.Changes.OrderBy(change => change.Line)]));
                writes.Add((full, file.Text, bom));
                kinds.Add(kind);
            }
            reported.AddRange(file.Reported);
        }

        // Moves (D079.26, D079.29): renamed folders first, from the top, then renamed files in their new folders.
        var moves = new List<MigrationMove>();
        var directoryMoves = new List<(string From, string To)>();
        var fileMoves = new List<(string From, string To)>();
        foreach (string relative in files.Order(StringComparer.Ordinal))
        {
            if (!File.Exists(Path.Combine(root, relative))) continue;
            string[] segments = relative.Split('/');
            for (int index = 0; index < segments.Length - 1; index++)
            {
                string? renamed = RenamedDirectory(segments[index], index > 0 ? segments[index - 1] : null, map);
                if (renamed is null) continue;
                string from = string.Join('/', segments.Take(index + 1).Select((segment, at) => at < index ? Renamed(segments, at, map) : segment));
                string to = string.Join('/', segments.Take(index).Select((_, at) => Renamed(segments, at, map)).Append(renamed));
                if (!directoryMoves.Any(move => move.From == from)) directoryMoves.Add((from, to));
            }
            string name = segments[^1];
            int dot = name.IndexOf('.', StringComparison.Ordinal);
            string? file = name == MigrationRules.FormerProjectFileName && projectFiles.Contains(relative) ? MigrationRules.ProjectFileName
                : name.EndsWith(MigrationRules.FormerCatalogExtension, StringComparison.OrdinalIgnoreCase)
                    ? name[..^MigrationRules.FormerCatalogExtension.Length] + MigrationRules.CatalogExtension
                // A generated client kept in the repository, which the rewritten imports now name by its new name.
                : dot > 0 && map.GeneratedFiles.TryGetValue(name[..dot], out string? generated) ? generated + name[dot..]
                : null;
            if (file is null) continue;
            string folder = string.Join('/', segments.Take(segments.Length - 1).Select((_, at) => Renamed(segments, at, map)));
            fileMoves.Add((Join(folder, name), Join(folder, file)));
        }
        if (git is not null)
        {
            foreach (string ignored in IgnoredDirectories(root))
            {
                string relative = Path.GetRelativePath(root, ignored).Replace(Path.DirectorySeparatorChar, '/');
                string[] segments = relative.Split('/');
                if (RenamedDirectory(segments[^1], segments.Length > 1 ? segments[^2] : null, map) is not { } renamed) continue;
                if (directoryMoves.Any(move => move.From == relative)) continue;
                if (!await git.IgnoredAsync(relative + "/", cancellationToken).ConfigureAwait(false)) continue;
                directoryMoves.Add((relative, Join(string.Join('/', segments[..^1]), renamed)));
            }
        }
        foreach ((string from, string to) in directoryMoves.OrderBy(move => move.From.Count(c => c == '/')).ThenBy(move => move.From, StringComparer.Ordinal))
        {
            if (Exists(root, to))
            {
                reported.Add(new MigrationReported(from, 0, from, to, "not moved: the new path exists already; merge the two by hand"));
                continue;
            }
            // Git lists the paths before any move; a folder inside a moved one is found by its path before the move.
            string before = Original(from, directoryMoves);
            bool viaGit = git is not null && tracked.Any(path => path.StartsWith(before + "/", StringComparison.Ordinal));
            moves.Add(new MigrationMove(from, to, viaGit));
        }
        foreach ((string from, string to) in fileMoves)
        {
            if (Exists(root, to))
            {
                reported.Add(new MigrationReported(from, 0, from, to, "not moved: the new path exists already; merge the two by hand"));
                continue;
            }
            bool viaGit = git is not null && tracked.Contains(Original(from, directoryMoves));
            moves.Add(new MigrationMove(from, to, viaGit));
        }

        if (!options.DryRun)
        {
            foreach ((string path, string text, bool bom) in writes)
                await File.WriteAllTextAsync(path, text, new UTF8Encoding(bom), cancellationToken).ConfigureAwait(false);
            foreach (MigrationMove move in moves)
            {
                string from = Path.Combine(root, move.From), to = Path.Combine(root, move.To);
                if (!Exists(root, move.From)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if (move.Git) await git!.MoveAsync(move.From, move.To, cancellationToken).ConfigureAwait(false);
                else if (Directory.Exists(from)) Directory.Move(from, to);
                else File.Move(from, to);
            }
            foreach (MigrationDeleted file in deleted)
            {
                if (git is not null && tracked.Contains(file.Path)) await git.RemoveAsync(file.Path, cancellationToken).ConfigureAwait(false);
                else File.Delete(Path.Combine(root, file.Path));
            }
        }

        reported.Sort((left, right) => (string.CompareOrdinal(left.Path, right.Path), left.Line.CompareTo(right.Line)) switch
        {
            (0, int line) => line,
            (int path, _) => path,
        });
        bool nothing = rewritten.Count == 0 && moves.Count == 0 && deleted.Count == 0;
        return new MigrateCommandResult(
            root, options.DryRun, options.IncludeScripts, nothing, rewritten, moves, deleted, reported,
            ManualSteps(map, kinds, reported, nothing),
            new MigrationMapInfo(map.FormatVersion, map.Sha256, map.NameCount));
    }

    /// <summary>
    /// Tests pin the versions migrate writes, given a package and its real version, so that the goldens do not change
    /// with each release's version bump. Null outside tests.
    /// </summary>
    internal static Func<string, string, string>? PinnedVersions { get; set; }

    /// <summary>The version of this release for a NuGet package (the compatibility set, D060), or null for another package.</summary>
    internal static string? NuGetVersion(string id)
    {
        CompatibilitySetAuthority set = CompatibilitySetAuthority.Current;
        if (!id.StartsWith(MigrationMap.DottedRoot, StringComparison.OrdinalIgnoreCase)) return null;
        string? version = set.NuGetPackages.TryGetValue(id, out CompatibilityPackage? package) ? package.Version
            : set.TrainRepositoryOfNuGetPackage(id)?.Version;
        return version is not null && PinnedVersions is { } pinned ? pinned(id, version) : version;
    }

    internal static string? NpmVersion(string name)
    {
        CompatibilitySetAuthority set = CompatibilitySetAuthority.Current;
        string? version = set.NpmPackages.TryGetValue(name, out CompatibilityPackage? package) ? package.Version
            : set.TrainRepositoryOfNpmPackage(name)?.Version;
        return version is not null && PinnedVersions is { } pinned ? pinned(name, version) : version;
    }

    private static List<string> ManualSteps(
        MigrationMap map, HashSet<MigrationFileKind> kinds, List<MigrationReported> reported, bool nothing)
    {
        var steps = new List<string>();
        if (reported.Any(item => item.Reason == MigrationRules.ScriptReason))
            steps.Add("Run rax migrate --include-scripts to rewrite the scripts and launch settings it reported, or change them by hand.");
        if (kinds.Contains(MigrationFileKind.ToolManifest))
            steps.Add("Run dotnet tool restore: the tool manifest now lists " + MigrationMap.CoreTool + " (dotnet " + MigrationMap.CoreCommand + ").");
        if (kinds.Contains(MigrationFileKind.MSBuild) || kinds.Contains(MigrationFileKind.PackagesLock))
            steps.Add("Run dotnet restore --force-evaluate, which writes the NuGet lock files again for the new package IDs, then build and test. "
                + "If restore reports NU1605 (a package downgrade), raise that direct reference to the version it names: this release's packages may need newer dependencies, such as Microsoft.Extensions.DependencyInjection, than your project pins.");
        if (kinds.Contains(MigrationFileKind.PackageJson))
            steps.Add("Run your package manager's install (npm install, pnpm install or bun install, not npm ci or a frozen lockfile) in each frontend whose package.json changed: its lock file (package-lock.json, pnpm-lock.yaml, bun.lock) still names the former npm packages and versions.");
        if (nothing) return steps;
        string templates = map.Packages.FirstOrDefault(pair => pair.Value == MigrationMap.DottedRoot + "Application.Templates").Key ?? "";
        steps.Add($"Replace the project templates: dotnet new uninstall {templates}, then dotnet new install {MigrationMap.DottedRoot}Application.Templates (short names rax-app and rax-view).");
        steps.Add($"Replace a global install of the tool: dotnet tool uninstall --global {map.FormerCoreTool}, then dotnet tool install --global {MigrationMap.CoreTool}.");
        steps.Add("Rename CI cache keys and paths that name the old package IDs or the obj/runic and .runic folders; those caches start empty once."); // rax-rename: keep
        steps.Add("Runic Artifex DevKit: update it, and rename editor settings that its release notes list as moved.");
        steps.Add("Documentation and the prose of comments are not rewritten: rename the old product, package and command names in them by hand.");
        return steps;
    }

    /// <summary>The new name of a folder the rename moved, or null.</summary>
    private static string? RenamedDirectory(string segment, string? parent, MigrationMap map)
    {
        const string former = ".runic"; // rax-rename: keep
        if (segment == former + "-artifex") return ".rax";
        if (segment == former) return ".rax";
        if (segment.StartsWith(former + "-", StringComparison.Ordinal) && segment.Length > former.Length + 1) return ".rax-" + segment[(former.Length + 1)..];
        if (parent == "overrides" && map.Catalogs.TryGetValue(segment, out string? catalog)) return catalog;
        return null;
    }

    private static string Renamed(string[] segments, int index, MigrationMap map) =>
        RenamedDirectory(segments[index], index > 0 ? segments[index - 1] : null, map) ?? segments[index];

    /// <summary>A path after folder moves, back to its path before them.</summary>
    private static string Original(string path, List<(string From, string To)> directoryMoves)
    {
        foreach ((string from, string to) in directoryMoves.OrderByDescending(move => move.To.Length))
        {
            if (path.StartsWith(to + "/", StringComparison.Ordinal)) return Original(from + path[to.Length..], directoryMoves);
        }
        return path;
    }

    private static string Join(string folder, string name) => folder.Length == 0 ? name : folder + "/" + name;

    private static bool Exists(string root, string relative)
    {
        string path = Path.Combine(root, relative);
        return File.Exists(path) || Directory.Exists(path);
    }

    /// <summary>A Translations project file: the 0.24 project schema's members (D079.26).</summary>
    private static bool TranslationsProject(string text) =>
        text.Contains("\"schemaVersion\"", StringComparison.Ordinal)
        && (text.Contains("\"catalog\"", StringComparison.Ordinal) || text.Contains("\"baseLocale\"", StringComparison.Ordinal));

    /// <summary>Decodes a UTF-8 text file; a file with a NUL byte or invalid UTF-8 is binary and never touched.</summary>
    private static bool TryDecode(byte[] bytes, out string text, out bool bom)
    {
        text = "";
        bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        if (Array.IndexOf(bytes, (byte)0) >= 0) return false;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>The files below a folder outside Git (with <c>--force</c>), without build output and packages.</summary>
    private static List<string> Walk(string root)
    {
        var files = new List<string>();
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                if (!SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase)) pending.Push(child);
            }
            foreach (string file in Directory.EnumerateFiles(directory))
                files.Add(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'));
        }
        return files;
    }

    /// <summary>Folders on disk that the rename moves, outside build output and packages: the ignored ones are generated.</summary>
    private static IEnumerable<string> IgnoredDirectories(string root)
    {
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (SkippedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (name.StartsWith(".runic", StringComparison.Ordinal)) yield return child; // rax-rename: keep
                else pending.Push(child);
            }
        }
    }
}
