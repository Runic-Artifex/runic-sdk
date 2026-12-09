using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.Application.Tool.Migrate;
using TUnit.Core;

namespace RunicArtifex.Application.Tool.Tests;

/// <summary>
/// <c>rax migrate</c> (the rename plan's §4.4): one fixture project per row of §4.2's table, each migrated in a fresh
/// Git repository and compared with its golden tree and report; idempotence, the dry run, a dirty tree, <c>--force</c>,
/// a folder outside Git, <c>--include-scripts</c> and <c>--json</c>; the old-name guard project; and the embedded map
/// against the rename plan's. Fixtures are under Migrate/Fixtures and goldens under Migrate/Goldens: both keep the old
/// names on purpose (the rename map's keepContent). Set RAX_UPDATE_GOLDEN=1 to rewrite the goldens after an intended
/// change, and review them.
/// </summary>
internal sealed class MigrateTests
{
    // migrate writes the compatibility set's versions; the goldens were made with 0.25.0's (SDK 0.25.0, previews
    // 0.25.0-preview.1, Translations 0.17.0, Command Line 0.16.0), so the tests pin those: a version bump changes no golden.
    static MigrateTests() => MigrationEngine.PinnedVersions = static (id, version) =>
        id.StartsWith("RunicArtifex.CommandLine", StringComparison.OrdinalIgnoreCase) ? "0.16.0"
        : id.StartsWith("RunicArtifex.Translations", StringComparison.OrdinalIgnoreCase)
            || (id.Contains("translations", StringComparison.Ordinal) && !id.EndsWith("/views-translations", StringComparison.Ordinal)) ? "0.17.0"
        : version.Contains('-', StringComparison.Ordinal) ? "0.25.0-preview.1"
        : "0.25.0";

    private static readonly string Repository = RepositoryRoot();
    private static readonly string TestDirectory = Path.Combine(Repository, "tests", "dotnet", "RunicArtifex.Application.Tool.Tests", "Migrate");
    private static readonly string Fixtures = Path.Combine(TestDirectory, "Fixtures");
    private static readonly string Goldens = Path.Combine(TestDirectory, "Goldens");

    [Test, DisplayName("migrate rewrites each file kind as its golden shows, reports the rest, and then has nothing to do")]
    [Arguments("template", false)]
    [Arguments("template", true)]
    [Arguments("msbuild", false)]
    [Arguments("csharp", false)]
    [Arguments("config", false)]
    [Arguments("translations", false)]
    [Arguments("web", false)]
    [Arguments("web", true)]
    [Arguments("scripts", false)]
    [Arguments("scripts", true)]
    [Arguments("reported", false)]
    public void MigratesFixtureAsItsGoldenShows(string fixture, bool includeScripts)
    {
        using var project = Project.FromFixture(fixture);
        string[] options = includeScripts ? ["--include-scripts"] : [];
        Run run = Migrate(project.Root, options);
        string golden = fixture + (includeScripts ? ".include-scripts" : "");
        Equal(run.Report.Reported.Count > 0 ? 2 : 0, run.ExitCode);
        CompareTree(Path.Combine(Goldens, golden), project.Root);
        CompareText(Path.Combine(Goldens, golden + ".report.txt"), run.Human(project.Root));

        // Idempotent (PLAN §4.3): after the changes are committed, a second run has nothing to do.
        project.Commit();
        Run again = Migrate(project.Root, options);
        True(again.Report.NothingToDo, $"{golden}: the second run changed {string.Join(", ", again.Report.Rewritten.Select(file => file.Path))}");
        Equal(0, again.Report.Moved.Count + again.Report.Deleted.Count);
        True(project.Status().Length == 0, $"{golden}: the second run left changes: {project.Status()}");
    }

    [Test, DisplayName("migrate --dry-run reports what a run changes and writes nothing")]
    public void DryRunWritesNothing()
    {
        using var dry = Project.FromFixture("template");
        Run plan = Migrate(dry.Root, ["--dry-run"]);
        True(plan.Report.DryRun, "the report says it was a dry run");
        Equal("", dry.Status());
        CompareTree(Path.Combine(Fixtures, "template"), dry.Root);

        using var real = Project.FromFixture("template");
        Run run = Migrate(real.Root, []);
        SequenceEqual(run.Report.Rewritten.Select(file => $"{file.Path} {file.Changes.Count}").ToArray(),
            plan.Report.Rewritten.Select(file => $"{file.Path} {file.Changes.Count}").ToArray());
        SequenceEqual(run.Report.Moved.Select(move => $"{move.From} {move.To}").ToArray(), plan.Report.Moved.Select(move => $"{move.From} {move.To}").ToArray());
        Equal(run.Report.Reported.Count, plan.Report.Reported.Count);
        Equal(run.ExitCode, plan.ExitCode);
        Contains(plan.Text, "Would rewrite");
        Contains(plan.Text, "Frontend/translations/runic.json -> Frontend/translations/rax.json (git mv)"); // rax-rename: keep
    }

    [Test, DisplayName("migrate refuses a dirty Git tree without --force, and runs with it")]
    public void RefusesDirtyTree()
    {
        using var project = Project.FromFixture("msbuild");
        File.AppendAllText(Path.Combine(project.Root, "Directory.Build.props"), "\n");
        File.WriteAllText(Path.Combine(project.Root, "untracked.txt"), "new\n");
        Run refused = Migrate(project.Root, []);
        Equal(1, refused.ExitCode);
        Equal(MigrationEngine.DirtyCode, refused.FaultCode);
        Contains(refused.Text, "2 uncommitted changes");
        Equal(" M Directory.Build.props\n?? untracked.txt", project.Status());

        Run forced = Migrate(project.Root, ["--force"]);
        Equal(2, forced.ExitCode);
        True(forced.Report.Rewritten.Count > 0, "--force migrates the dirty tree");
    }

    [Test, DisplayName("migrate refuses a folder outside Git without --force, and moves files without git mv with it")]
    public void RefusesFolderOutsideGit()
    {
        using var project = Project.FromFixture("translations", git: false);
        Run refused = Migrate(project.Root, []);
        Equal(1, refused.ExitCode);
        Equal(MigrationEngine.OutsideGitCode, refused.FaultCode);

        Run forced = Migrate(project.Root, ["--force"]);
        Equal(2, forced.ExitCode);
        True(forced.Report.Moved.Count > 0 && forced.Report.Moved.All(move => !move.Git), "moves outside Git are plain moves");
        CompareTree(Path.Combine(Goldens, "translations"), project.Root);
    }

    [Test, DisplayName("migrate --json writes the envelope DevKit reads, and exits 2 when something is only reported")]
    public void JsonForDevKit()
    {
        using var project = Project.FromFixture("scripts");
        (int exitCode, string output) = Cli(["migrate", "--dry-run", "--json", "--directory", project.Root]);
        Equal(2, exitCode);
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement payload = document.RootElement.GetProperty("payload");
        Equal(MigrateCommandResult.PayloadType, document.RootElement.GetProperty("payloadType").GetString());
        // DevKit's summary counts these three lists (runic-editors migration.ts, RunicTools.cs).
        foreach (string list in new[] { "rewritten", "moved", "reported" })
            Equal(JsonValueKind.Array, payload.GetProperty(list).ValueKind);
        True(payload.GetProperty("reported").GetArrayLength() > 0, "the scripts are reported");

        SequenceEqual(["migrate", "--format", "json", "--dry-run", "--json"], RunicArtifex.Application.Tool.Program.RewriteMigrateJson(["migrate", "--dry-run", "--json"]));
        SequenceEqual(["migrate", "--json", "--format", "human"], RunicArtifex.Application.Tool.Program.RewriteMigrateJson(["migrate", "--json", "--format", "human"]));
        SequenceEqual(["dev", "--", "--json"], RunicArtifex.Application.Tool.Program.RewriteMigrateJson(["dev", "--", "--json"]));
    }

    [Test, DisplayName("migrate moves an ignored, generated folder with the rename and keeps its .gitignore entry in step")]
    public void MovesIgnoredGeneratedFolder()
    {
        using var project = Project.FromFixture("translations");
        string generated = Path.Combine(project.Root, "Frontend", ".runic", "translations"); // rax-rename: keep
        Directory.CreateDirectory(generated);
        File.WriteAllText(Path.Combine(generated, "virtual.d.ts"), "export {};\n");
        Run run = Migrate(project.Root, []);
        True(run.Report.Moved.Any(move => move.From == "Frontend/.runic" && move.To == "Frontend/.rax" && !move.Git), // rax-rename: keep
            "the ignored folder moves on disk");
        True(File.Exists(Path.Combine(project.Root, "Frontend", ".rax", "translations", "virtual.d.ts")), "its files moved with it");
        Contains(File.ReadAllText(Path.Combine(project.Root, ".gitignore")), "Frontend/.rax/");
        False(project.Status().Contains(".rax/translations", StringComparison.Ordinal), "the moved folder stays ignored");
    }

    [Test, DisplayName("migrate removes a former tool entry whose successor the manifest already lists (U3)")]
    public void RemovesFormerToolBesideSuccessor()
    {
        MigrationMap map = MigrationMap.Current;
        using var project = Project.FromFiles(new Dictionary<string, string>
        {
            ["dotnet-tools.json"] = $$"""
                {
                  "version": 1,
                  "isRoot": true,
                  "tools": {
                    "{{map.FormerCoreTool}}": { "version": "0.24.0", "commands": ["{{map.FormerCoreCommand}}"] },
                    "RunicArtifex.Tool": { "version": "0.25.0", "commands": ["rax"] },
                    "dotnet-ef": { "version": "10.0.1", "commands": ["dotnet-ef"] }
                  }
                }

                """,
        });
        Run run = Migrate(project.Root, []);
        Equal(0, run.ExitCode);
        using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(project.Root, "dotnet-tools.json")));
        SequenceEqual(["RunicArtifex.Tool", "dotnet-ef"], manifest.RootElement.GetProperty("tools").EnumerateObject().Select(tool => tool.Name).ToArray());
        Contains(run.Text, "(removed: RunicArtifex.Tool is listed)");
    }

    /// <summary>
    /// The old-name guard project (PLAN §5.4): a project that uses every name sdk's guards reject (old-names.json, which
    /// the guards' generated targets list) builds without a guard error after migrate, because migrate rewrites each one
    /// to the name its guard asks for. A name an earlier release renamed (a former name) is reported instead.
    /// </summary>
    [Test, DisplayName("migrate rewrites every package and build name the old-name guards reject to the name they ask for")]
    public void SatisfiesTheOldNameGuards()
    {
        string guards = Path.Combine(Repository, "packages", "dotnet", "RunicArtifex.Application.Views", "rename", "old-names.json");
        using JsonDocument list = JsonDocument.Parse(File.ReadAllText(guards));
        (string Old, string New)[] packages = [.. list.RootElement.GetProperty("packages").EnumerateArray()
            .Select(entry => (entry.GetProperty("old").GetString()!, entry.GetProperty("new").GetString()!))];
        (string Old, string New, string Kind)[] msbuild = [.. list.RootElement.GetProperty("msbuild").EnumerateArray()
            .Select(entry => (entry.GetProperty("old").GetString()!, entry.GetProperty("new").GetString()!, entry.GetProperty("kind").GetString()!))];
        True(packages.Length > 30 && msbuild.Length > 100, "the guard lists are filled (D093.3)");

        var project = new StringBuilder("<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n");
        foreach ((string old, _, string kind) in msbuild.Where(entry => entry.Kind == "property"))
            project.Append("    <").Append(old).Append(">x</").Append(old).Append(">\n");
        project.Append("  </PropertyGroup>\n  <ItemGroup>\n");
        foreach ((string old, _) in packages) project.Append("    <PackageReference Include=\"").Append(old).Append("\" Version=\"0.24.0\" />\n");
        foreach ((string old, _, string kind) in msbuild.Where(entry => entry.Kind == "item"))
            project.Append("    <").Append(old).Append(" Include=\"x\" />\n");
        project.Append("  </ItemGroup>\n");
        foreach ((string old, _, string kind) in msbuild.Where(entry => entry.Kind == "target"))
            project.Append("  <Target Name=\"After").Append(old).Append("\" AfterTargets=\"").Append(old).Append("\" />\n");
        project.Append("</Project>\n");
        using var guarded = Project.FromFiles(new Dictionary<string, string> { ["Guarded.csproj"] = project.ToString() });
        Run run = Migrate(guarded.Root, []);
        string migrated = File.ReadAllText(Path.Combine(guarded.Root, "Guarded.csproj"));

        foreach ((string old, string renamed) in packages)
        {
            Contains(migrated, $"Include=\"{renamed}\"");
            False(migrated.Contains($"\"{old}\"", StringComparison.Ordinal), $"{old} is still referenced");
        }
        MigrationMap map = MigrationMap.Current;
        foreach ((string old, string renamed, string kind) in msbuild)
        {
            if (map.MSBuildNames.TryGetValue(old, out string? migrateName))
            {
                Equal(renamed, migrateName);
                False(Regex.IsMatch(migrated, $@"(?<![A-Za-z0-9_]){old}(?![A-Za-z0-9_])"), $"{old} ({kind}) is still set");
            }
            else
            {
                // A former name (renamed before 0.24, D093.3): the 0.24 guards already rejected it, so a 0.24 project does
                // not set it. migrate reports it instead of guessing its successor.
                True(run.Report.Reported.Any(item => item.Text == old), $"{old} ({kind}) is neither rewritten nor reported");
            }
        }
    }

    [Test, DisplayName("the embedded map is the rename plan's map, by its pinned digest")]
    public void EmbeddedMapIsTheRenamePlansMap()
    {
        string source = Path.Combine(Repository, "tools", "RunicArtifex.Tool", "Migrate", "rax-map.source.json");
        using JsonDocument pin = JsonDocument.Parse(File.ReadAllText(source));
        string pinned = pin.RootElement.GetProperty("sha256").GetString()!;
        byte[] committed = File.ReadAllBytes(Path.Combine(Repository, "tools", "RunicArtifex.Tool", "Migrate", "rax-map.json"));
        Equal(pinned, Convert.ToHexStringLower(SHA256.HashData(committed)));
        Equal(pinned, MigrationMap.Current.Sha256);
        // The map of the rename PRs: CI has no copy of the plan, so a local run checks it when RAX_MIGRATE_MAP_SOURCE names
        // the plan's mapping/rax-map.json (or the plan's checkout sits beside this repository's).
        string? plan = Environment.GetEnvironmentVariable("RAX_MIGRATE_MAP_SOURCE");
        if (string.IsNullOrEmpty(plan))
        {
            string sibling = Path.GetFullPath(Path.Combine(Repository, "..", "local-planning", "design", "w319-1.0-scope", "rename-0.25", "mapping", "rax-map.json"));
            if (File.Exists(sibling)) plan = sibling;
        }
        if (plan is null) return;
        Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(plan))), pinned);
    }

    /// <summary>
    /// Every public name of the packages that the rename changed is one migrate rewrites: the PublicAPI files' names
    /// with the new prefix, mapped back to their old spelling by the map. The map's inventory files names with the old
    /// prefix inside them (AddRunicViews) as internal, which <see cref="MigrationMap.CSharpNames"/> makes up for.
    /// </summary>
    [Test, DisplayName("migrate rewrites every public C# name of the packages that the rename changed")]
    public void CoversThePackagesPublicNames()
    {
        MigrationMap map = MigrationMap.Current;
        var renamed = map.CSharpNames.Values.ToHashSet(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Repository, "packages", "dotnet"), "PublicAPI.*.txt", SearchOption.AllDirectories))
        {
            foreach (Match token in Regex.Matches(File.ReadAllText(file), @"(?<![A-Za-z0-9_])I?[A-Za-z0-9_]*Rax[A-Z0-9_][A-Za-z0-9_]*"))
            {
                if (!renamed.Contains(token.Value) && FormerOf(token.Value) is not null) missing.Add(token.Value);
            }
        }
        Equal("", string.Join(", ", missing));
    }

    [Test, DisplayName("migrate's TypeScript names are the npm packages' exports that the rename changed")]
    public void CoversThePackagesExports()
    {
        var exported = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string package in Directory.EnumerateDirectories(Path.Combine(Repository, "packages", "web")))
        {
            string source = Path.Combine(package, "src");
            // The sources, and a package's hand-written entry point at its root (views-translations' index.d.ts).
            IEnumerable<string> files = (Directory.Exists(source) ? Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories) : [])
                .Where(file => Regex.IsMatch(file, @"\.(ts|tsx|svelte|vue|js|mjs)$") && !Regex.IsMatch(file, @"test|spec|\.d\.ts$"))
                .Concat(Directory.EnumerateFiles(package, "*.d.ts"));
            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(text, @"^\s*export\s+(?:declare\s+)?(?:default\s+)?(?:async\s+)?(?:function\*?|const|let|var|class|interface|type|enum|abstract class)\s+([A-Za-z_$][\w$]*)", RegexOptions.Multiline))
                    exported.Add(match.Groups[1].Value);
                foreach (Match match in Regex.Matches(text, @"^\s*export\s+(?:type\s+)?\{([^}]*)\}", RegexOptions.Multiline))
                {
                    foreach (string part in match.Groups[1].Value.Split(',').Select(part => Regex.Replace(part.Trim(), @"^type\s+", "")).Where(part => part.Length > 0))
                        exported.Add(part.Split(" as ")[^1].Trim());
                }
            }
        }
        var renamed = exported.Where(name => Regex.IsMatch(name, "rax|Rax")).ToHashSet(StringComparer.Ordinal);
        var listed = MigrationMap.ScriptExports.ToHashSet(StringComparer.Ordinal);
        Equal("", string.Join(", ", renamed.Where(name => !listed.Contains(name)).Order()));
        // Listed but exported from elsewhere: the Translations Vite plugin's function, and the page global tests read.
        Equal("__raxBridge, raxTranslations", string.Join(", ", listed.Where(name => !renamed.Contains(name)).Order()));
    }

    // ---- running migrate

    private sealed record Run(int ExitCode, string Text, MigrateCommandResult Report, string? FaultCode)
    {
        /// <summary>The human report without the run's temporary folder, as the goldens hold it.</summary>
        internal string Human(string root) => Report.Describe().Replace(root, "<project>", StringComparison.Ordinal).ReplaceLineEndings("\n") + "\n";
    }

    private static Run Migrate(string root, string[] options)
    {
        (int exitCode, string json) = Cli(["migrate", "--format", "json", "--directory", root, .. options]);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement envelope = document.RootElement;
        if (envelope.TryGetProperty("fault", out JsonElement fault) && fault.ValueKind == JsonValueKind.Object)
        {
            string code = fault.GetProperty("code").GetString()!;
            return new Run(exitCode, fault.GetProperty("message").GetString()!, Empty(root), code);
        }
        MigrateCommandResult report = envelope.GetProperty("payload").Deserialize(MigrateCommandJsonContext.Default.MigrateCommandResult)!;
        return new Run(exitCode, report.Describe(), report, null);
    }

    private static MigrateCommandResult Empty(string root) => new(root, false, false, true, [], [], [], [], [], new MigrationMapInfo(0, "", 0));

    private static (int ExitCode, string Output) Cli(string[] arguments)
    {
        var console = new CapturingConsole();
        int exitCode = RunicArtifex.Application.Tool.Program.RunAsync(arguments, console).GetAwaiter().GetResult();
        return (exitCode, console.Output);
    }

    private static string? FormerOf(string renamed)
    {
        foreach ((string old, string value) in AllIdentifiers.Value)
        {
            if (value == renamed) return old;
        }
        return null;
    }

    private static readonly Lazy<(string Old, string New)[]> AllIdentifiers = new(() =>
    {
        using JsonDocument map = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Repository, "tools", "RunicArtifex.Tool", "Migrate", "rax-map.json")));
        return [.. map.RootElement.GetProperty("names").EnumerateArray()
            .Where(name => name.GetProperty("category").GetString() == "identifier")
            .Select(name => (name.GetProperty("old").GetString()!, name.GetProperty("new").GetString()!))];
    });

    // ---- goldens

    private static void CompareTree(string expected, string actual)
    {
        Dictionary<string, byte[]> want = Directory.Exists(expected) ? Files(expected) : [];
        Dictionary<string, byte[]> got = Files(actual);
        bool same = want.Count == got.Count && want.All(pair => got.TryGetValue(pair.Key, out byte[]? bytes) && bytes.AsSpan().SequenceEqual(pair.Value));
        if (same) return;
        if (Environment.GetEnvironmentVariable("RAX_UPDATE_GOLDEN") == "1")
        {
            if (Directory.Exists(expected)) Directory.Delete(expected, recursive: true);
            foreach ((string path, byte[] bytes) in got)
            {
                string target = Path.Combine(expected, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, bytes);
            }
            return;
        }
        string differences = string.Join("\n", want.Keys.Union(got.Keys).Order(StringComparer.Ordinal)
            .Where(path => !want.TryGetValue(path, out byte[]? a) || !got.TryGetValue(path, out byte[]? b) || !a.AsSpan().SequenceEqual(b))
            .Select(path => (want.ContainsKey(path) ? got.ContainsKey(path) ? "differs: " : "missing: " : "unexpected: ") + path));
        throw new InvalidOperationException($"{Path.GetFileName(expected)} differs from its golden; review and run with RAX_UPDATE_GOLDEN=1:\n{differences}");
    }

    private static void CompareText(string expected, string actual)
    {
        string want = File.Exists(expected) ? File.ReadAllText(expected).ReplaceLineEndings("\n") : "";
        if (want == actual) return;
        if (Environment.GetEnvironmentVariable("RAX_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(expected, actual);
            return;
        }
        throw new InvalidOperationException($"{Path.GetFileName(expected)} differs; review and run with RAX_UPDATE_GOLDEN=1.\nExpected:\n{want}\nActual:\n{actual}");
    }

    private static Dictionary<string, byte[]> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .ToDictionary(path => path, path => File.ReadAllBytes(Path.Combine(root, path)), StringComparer.Ordinal);

    // ---- a fixture in its own Git repository

    private sealed class Project : IDisposable
    {
        private Project(string root) => Root = root;

        internal string Root { get; }

        internal static Project FromFixture(string fixture, bool git = true)
        {
            var project = new Project(Path.Combine(Path.GetTempPath(), "rax-migrate-test-" + Guid.NewGuid().ToString("N")));
            Copy(Path.Combine(Fixtures, fixture), project.Root);
            if (git) project.Initialize();
            return project;
        }

        internal static Project FromFiles(IReadOnlyDictionary<string, string> files)
        {
            var project = new Project(Path.Combine(Path.GetTempPath(), "rax-migrate-test-" + Guid.NewGuid().ToString("N")));
            foreach ((string path, string text) in files)
            {
                string target = Path.Combine(project.Root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, text);
            }
            project.Initialize();
            return project;
        }

        private void Initialize()
        {
            Git("init", "-q");
            Commit();
        }

        internal void Commit()
        {
            Git("add", "-A");
            Git("-c", "user.name=rax", "-c", "user.email=rax@example.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "--allow-empty", "-m", "fixture");
        }

        internal string Status() => Git("status", "--porcelain=v1", "--untracked-files=all").TrimEnd().ReplaceLineEndings("\n");

        private string Git(params string[] arguments)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("core.autocrlf=false");
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start)!;
            string output = process.StandardOutput.ReadToEnd();
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
            return output;
        }

        private static void Copy(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
        }

        public void Dispose() => TestProcesses.DeleteDirectory(Root);
    }

    private static string RepositoryRoot()
    {
        for (string? directory = AppContext.BaseDirectory; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (File.Exists(Path.Combine(directory, "eng", "workspace.json"))) return directory;
        }
        throw new InvalidOperationException("The repository root was not found.");
    }

    // ---- assertions

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected '{expected}', received '{actual}'.");
    }

    private static void SequenceEqual<T>(IReadOnlyList<T> expected, IReadOnlyList<T> actual)
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"Expected [{string.Join(", ", expected)}], received [{string.Join(", ", actual)}].");
    }

    private static void True(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void False(bool value, string message) => True(!value, message);

    private static void Contains(string value, string expected)
    {
        if (!value.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected the text to contain '{expected}':\n{value}");
    }

    private sealed class CapturingConsole : RunicArtifex.CommandLine.ICommandConsole
    {
        private readonly StringBuilder output = new();
        private readonly StringBuilder error = new();
        internal string Output => output.ToString();
        public bool IsInteractive => false;
        public bool IsInputRedirected => true;
        public bool IsOutputRedirected => true;
        public bool IsErrorRedirected => true;
        public ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) => ValueTask.FromResult<string?>(null);
        public ValueTask WriteOutAsync(ReadOnlyMemory<char> value, CancellationToken cancellationToken)
        {
            output.Append(value.Span);
            return ValueTask.CompletedTask;
        }
        public ValueTask WriteOutBytesAsync(ReadOnlyMemory<byte> value, CancellationToken cancellationToken)
        {
            output.Append(Encoding.UTF8.GetString(value.Span));
            return ValueTask.CompletedTask;
        }
        public ValueTask WriteErrorAsync(ReadOnlyMemory<char> value, CancellationToken cancellationToken)
        {
            error.Append(value.Span);
            return ValueTask.CompletedTask;
        }
    }
}
