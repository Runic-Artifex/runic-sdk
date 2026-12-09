using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>The kinds of file <c>rax migrate</c> reads (PLAN §4.2, one row each).</summary>
internal enum MigrationFileKind
{
    None,
    MSBuild,
    ToolManifest,
    CSharp,
    Xaml,
    EditorConfig,
    AppSettings,
    TranslationsProject,
    Catalog,
    GitIgnore,
    PackageJson,
    WebJson,
    ScriptSource,
    Html,
    Script,
    PackagesLock,
    NuGetConfig,
    DependencyBot,
    Nix,
    EditorState,
}

/// <summary>What <c>rax migrate</c> rewrites in each kind of file, from <see cref="MigrationMap"/>.</summary>
internal sealed partial class MigrationRules
{
    internal const string ScriptReason = "a script or launch setting: run rax migrate --include-scripts to rewrite it";
    internal const string NuGetConfigReason = "a NuGet.config: change the package ID or pattern by hand (RunicArtifex.*)";
    internal const string BotReason = "a Dependabot or Renovate group of the old package IDs: change it by hand (RunicArtifex.*)";
    internal const string UnknownNameReason = "a name with the old prefix that the rename's map does not list: rename it by hand if it is a Runic Artifex name";
    internal const string UnknownEnvironmentReason = "an environment variable with the old prefix that the rename's map does not list";
    internal const string RemovedEnvironmentReason = "removed in 0.25 (D085.5): nothing reads it any more; delete it";
    internal const string CodeEnvironmentReason = "an environment variable in code: rename it by hand where it is a Runic Artifex variable";
    internal const string FormerMSBuildReason = "a build name an earlier release renamed or removed; the build reports its replacement (RAXBRIDGE017)";
    internal const string PatternReason = "a pattern for the old package IDs: use RunicArtifex.* by hand";
    internal const string UnknownMarkupReason = "a markup or function name in the old namespace that the rename's map does not list";
    internal const string VersionPropertyReason = "a version that migrate does not rewrite (an MSBuild property or a range): set it to this release's version, which exists only under the new ID";
    internal const string ToolNameReason = "the former tool's name, which was its package, assembly and command at once: rax as a command, RunicArtifex.Tool as a package ID";
    internal const string UpperCaseReason = "the old prefix in upper case, which the rename's map has only for RUNIC_ variables and diagnostic IDs: rename it by hand if it is a Runic Artifex name";
    internal const string SplitNameReason = "a name with the old prefix split in a pattern or an expression, which migrate cannot rename by its parts: rename it by hand";
    internal const string NixReason = "a Nix file: the flake's attributes and options moved to runic-artifex-* (D079.32); rename them by hand";
    internal const string ProjectFileReason = "a runic.json that is not a Runic Translations project file: not renamed"; // rax-rename: keep

    private readonly MigrationMap map;
    private readonly Regex family;
    private readonly Regex pathProperty;
    private readonly Func<string, string?> nugetVersion;
    private readonly Func<string, string?> npmVersion;
    private readonly Regex lowerPackage;
    private readonly Dictionary<string, string> lowerPackages = new(StringComparer.Ordinal);
    private readonly Regex toolFolder;
    private readonly Dictionary<string, string> toolFolders = new(StringComparer.Ordinal);

    internal MigrationRules(MigrationMap map, Func<string, string?> nugetVersion, Func<string, string?> npmVersion)
    {
        this.map = map;
        this.nugetVersion = nugetVersion;
        this.npmVersion = npmVersion;
        string families = string.Join("|", map.Families.Select(Regex.Escape));
        // A dotted name of a known family (D079.3): a package ID, a namespace, a qualified type or an assembly name.
        family = new Regex(@"(?<![A-Za-z0-9_.@$-])" + Regex.Escape(MigrationMap.FormerDottedRoot)
            + @"((?:" + families + @")(?![A-Za-z0-9_])(?:\.[A-Za-z_][A-Za-z0-9_-]*)*)", RegexOptions.CultureInvariant);
        pathProperty = new Regex(@"(?<![A-Za-z0-9_])PkgRunic_(?=(?:" + families + @")(?![A-Za-z0-9]))", // rax-rename: keep
            RegexOptions.CultureInvariant);
        // Lower-cased package IDs and the dotted prefixes of the IDs (for a folder named by part of an ID and a variable).
        foreach ((string old, string renamed) in map.Packages)
        {
            string lower = old.ToLowerInvariant(), target = renamed.ToLowerInvariant();
            if (!old.StartsWith(MigrationMap.FormerDottedRoot, StringComparison.Ordinal))
            {
                toolFolders[lower] = target;
                continue;
            }
            lowerPackages[lower] = target;
            for (int dot = lower.LastIndexOf('.'); dot > MigrationMap.FormerDottedRoot.Length; dot = lower.LastIndexOf('.', dot - 1))
                lowerPackages.TryAdd(lower[..dot], target[..(dot + target.Length - lower.Length)]);
        }
        string ids = string.Join("|", lowerPackages.Keys.OrderByDescending(id => id.Length).Select(Regex.Escape));
        lowerPackage = new Regex(@"(?<=[/\\""'`=)\s]|^)(?:" + ids + @")(?=[/\\""'`\s]|$|\.(?:\$|\*|\{))", RegexOptions.CultureInvariant | RegexOptions.Multiline);
        toolFolder = new Regex(@"(?<=[/\\])(?:" + string.Join("|", toolFolders.Keys.OrderByDescending(id => id.Length).Select(Regex.Escape)) + @")(?=[/\\])",
            RegexOptions.CultureInvariant);
    }

    internal static MigrationFileKind Classify(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        string extension = Path.GetExtension(name).ToLowerInvariant();
        string lower = name.ToLowerInvariant();
        if (PackagesLockName().IsMatch(lower)) return MigrationFileKind.PackagesLock;
        if (lower == "nuget.config") return MigrationFileKind.NuGetConfig;
        if (BotPath().IsMatch(path)) return MigrationFileKind.DependencyBot;
        if (lower == "dotnet-tools.json") return MigrationFileKind.ToolManifest;
        // The Translations Editor's review states (.runic-translations/<catalog>.editor-state.json): data, whose format
        // name moved with the folder (D079.26/27); their text stays.
        if (extension == ".json" && EditorStatePath().IsMatch(path)) return MigrationFileKind.EditorState;
        if (lower == "launchsettings.json" || path.StartsWith(".vscode/", StringComparison.Ordinal) || path.Contains("/.vscode/", StringComparison.Ordinal))
            return extension is ".json" or ".jsonc" ? MigrationFileKind.Script : MigrationFileKind.None;
        if (lower == FormerProjectFileName) return MigrationFileKind.TranslationsProject;
        switch (extension)
        {
            case ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".proj":
                return MigrationFileKind.MSBuild;
            case ".cs" or ".razor" or ".cshtml":
                return MigrationFileKind.CSharp;
            case ".xaml" or ".axaml":
                return MigrationFileKind.Xaml;
            case ".globalconfig":
                return MigrationFileKind.EditorConfig;
            case ".ts" or ".tsx" or ".mts" or ".cts" or ".js" or ".jsx" or ".mjs" or ".cjs" or ".svelte" or ".vue":
                return MigrationFileKind.ScriptSource;
            case ".html" or ".htm":
                return MigrationFileKind.Html;
            case ".nix":
                return MigrationFileKind.Nix;
            case ".yml" or ".yaml" or ".sh" or ".bash" or ".zsh" or ".ps1" or ".psm1" or ".cmd" or ".bat" or ".mk":
                return MigrationFileKind.Script;
        }
        if (extension == FormerCatalogExtension) return MigrationFileKind.Catalog;
        if (lower == ".editorconfig") return MigrationFileKind.EditorConfig;
        if (lower == ".gitignore") return MigrationFileKind.GitIgnore;
        if (lower == "package.json") return MigrationFileKind.PackageJson;
        if (extension == ".json" && (lower.StartsWith("appsettings", StringComparison.Ordinal) || lower.StartsWith("serilog", StringComparison.Ordinal)))
            return MigrationFileKind.AppSettings;
        if (extension == ".json" && (lower.StartsWith("tsconfig", StringComparison.Ordinal) || lower.StartsWith("jsconfig", StringComparison.Ordinal)
            || lower == "angular.json"))
            return MigrationFileKind.WebJson;
        if (lower == ".env" || lower.StartsWith(".env.", StringComparison.Ordinal) || lower is "makefile" or "gnumakefile" or "justfile"
            or "dockerfile" or "containerfile")
            return MigrationFileKind.Script;
        return MigrationFileKind.None;
    }

    /// <summary>The Translations project file before the rename (D079.26).</summary>
    internal const string FormerProjectFileName = "runic.json"; // rax-rename: keep
    internal const string ProjectFileName = "rax.json";

    /// <summary>The catalog extension before the rename (D079.29).</summary>
    internal const string FormerCatalogExtension = ".rmf2"; // rax-rename: keep
    internal const string CatalogExtension = ".ramf2";

    /// <summary>Rewrites one file of <paramref name="kind"/>.</summary>
    internal void Apply(FileRewrite file, MigrationFileKind kind, bool includeScripts)
    {
        switch (kind)
        {
            case MigrationFileKind.MSBuild:
                MSBuild(file);
                break;
            case MigrationFileKind.CSharp:
            case MigrationFileKind.Xaml:
                CSharp(file, kind == MigrationFileKind.Xaml);
                break;
            case MigrationFileKind.EditorConfig:
                file.Replace(DiagnosticToken(), map.Diagnostics, "diagnostic");
                break;
            case MigrationFileKind.AppSettings:
                Family(file);
                break;
            case MigrationFileKind.TranslationsProject:
                Family(file);
                Npm(file);
                file.Replace(CatalogValue(), map.Catalogs, "catalog");
                Markup(file);
                Paths(file);
                break;
            case MigrationFileKind.Catalog:
                Markup(file);
                break;
            case MigrationFileKind.GitIgnore:
                Paths(file);
                break;
            case MigrationFileKind.PackageJson:
                PackageJson(file, includeScripts);
                break;
            case MigrationFileKind.WebJson:
                Npm(file);
                Virtual(file);
                Paths(file);
                break;
            case MigrationFileKind.ScriptSource:
                ScriptSource(file);
                break;
            case MigrationFileKind.Html:
                Web(file);
                break;
            case MigrationFileKind.Script:
                file.ReportOnlyWhile(includeScripts ? null : ScriptReason, () => Script(file));
                break;
            case MigrationFileKind.NuGetConfig:
                file.ReportOnlyWhile(NuGetConfigReason, () => Family(file));
                ReportPatterns(file, NuGetConfigReason, ConfiguredPattern());
                break;
            case MigrationFileKind.DependencyBot:
                file.ReportOnlyWhile(BotReason, () => Family(file));
                ReportPatterns(file, BotReason, ConfiguredPattern());
                break;
            case MigrationFileKind.EditorState:
                file.Replace(FormatTag(), map.FormatNames, "format");
                break;
            case MigrationFileKind.Nix:
                if (NixWord().Match(file.Text) is { Success: true } nix) file.Report(nix.Index, nix.Value, null, NixReason);
                break;
        }
        if (kind is not (MigrationFileKind.NuGetConfig or MigrationFileKind.DependencyBot or MigrationFileKind.Nix))
            ReportPatterns(file, PatternReason, OldPattern());
    }

    // ---- the rows of PLAN §4.2

    private void MSBuild(FileRewrite file)
    {
        Family(file);
        file.Replace(pathProperty, _ => "PkgRunicArtifex_", "package");
        // A package ID outside the dotted families (the former tool packages), where a package item names it.
        file.Replace(PackageAttribute(), match => map.Packages.TryGetValue(match.Value, out string? renamed) ? renamed : null, "package");
        file.Replace(Identifier(), map.MSBuildNames, "msbuild");
        file.Replace(DiagnosticToken(), map.Diagnostics, "diagnostic");
        LowerPackageIds(file);
        Paths(file);
        PackageVersions(file);
        bool[] comments = SourceSpans.CommentsAndStrings(file.Text, xml: true);
        ReportResidue(file, comments);
        foreach (Match match in Identifier().Matches(file.Text))
        {
            if (comments[match.Index]) continue;
            if (map.FormerMSBuildNames.Contains(match.Value)) file.Report(match.Index, match.Value, null, FormerMSBuildReason);
        }
        ReportEnvironment(file, CodeEnvironmentReason, comments);
        ReportUnknown(file, comments);
    }

    private void CSharp(FileRewrite file, bool xaml)
    {
        Family(file);
        file.Replace(Identifier(), map.CSharpNames, "csharp");
        file.Replace(DiagnosticToken(), map.Diagnostics, "diagnostic");
        file.Replace(HeaderToken(), map.Headers, "header");
        file.Replace(HostSegment(), _ => "_" + MigrationMap.CoreCommand, "path");
        bool[] spans = SourceSpans.CommentsAndStrings(file.Text, xml: xaml);
        ReportEnvironment(file, CodeEnvironmentReason, spans);
        ReportUnknown(file, spans);
        ReportResidue(file, SourceSpans.CommentsAndStrings(file.Text, xml: xaml, strings: false));
    }

    private void PackageJson(FileRewrite file, bool includeScripts)
    {
        Npm(file);
        // The Translations Vite plugin's settings in a library's package.json ("runicTranslations": { … }).
        file.Replace(JsonKey(), match => map.ScriptNames.TryGetValue(match.Groups[1].Value, out string? renamed) && renamed != MigrationMap.CoreCommand
            ? "\"" + renamed + "\"" : null, "script-name");
        file.Replace(CatalogValue(), map.Catalogs, "catalog");
        Paths(file);
        NpmVersions(file);
        // The scripts block is rewritten on its own, so that a replacement in it moves nothing outside it.
        if (ScriptsBlock().Match(file.Text) is { Success: true } scripts)
        {
            Group body = scripts.Groups["body"];
            var block = new FileRewrite(file.Path, body.Value, file.LineOf(body.Index) - 1) { ReportOnly = includeScripts ? null : ScriptReason };
            Script(block);
            file.Text = string.Concat(file.Text.AsSpan(0, body.Index), block.Text, file.Text.AsSpan(body.Index + body.Length));
            file.Changes.AddRange(block.Changes);
            foreach (MigrationReported item in block.Reported) file.Reported.Add(item);
        }
    }

    /// <summary>TypeScript, JavaScript, Svelte and Vue sources.</summary>
    private void ScriptSource(FileRewrite file)
    {
        Npm(file);
        Virtual(file);
        file.Replace(SubpathToken(), match => match.Value == map.FormerTranslationsCommand ? MigrationMap.TranslationsCommand : null, "npm");
        Web(file);
        ImportedWord(file);
        bool[] spans = SourceSpans.CommentsAndStrings(file.Text);
        ReportEnvironment(file, CodeEnvironmentReason, spans);
        ReportUnknown(file, spans);
        ReportResidue(file, SourceSpans.CommentsAndStrings(file.Text, strings: false));
    }

    /// <summary>What a page's markup and code share: element tags, exported names, header names and paths.</summary>
    private void Web(FileRewrite file)
    {
        file.Replace(KebabToken(), map.ElementNames, "element");
        file.Replace(EventToken(), match => map.ElementEvents.TryGetValue(match.Groups["event"].Value, out string? renamed)
            ? match.Groups["on"].Value + renamed : null, "element");
        file.Replace(ScriptToken(), match => match.Value != CoreWordFormer && map.ScriptNames.TryGetValue(match.Value, out string? renamed)
            ? renamed : null, "script-name");
        file.Replace(HeaderToken(), map.Headers, "header");
        Paths(file);
    }

    /// <summary>
    /// The Vite plugin's function, the bare former word (<c>import { runic } from "@runic-artifex/vite-plugin-runic"</c>),
    /// is renamed only where the file imports it from a Runic Artifex module without an alias.
    /// </summary>
    private string CoreWordFormer => map.ScriptNames.First(pair => pair.Value == MigrationMap.CoreCommand).Key;

    private void ImportedWord(FileRewrite file)
    {
        string former = CoreWordFormer;
        bool imported = false;
        foreach (Match import in ImportClause().Matches(file.Text))
        {
            if (!import.Groups["from"].Value.StartsWith(MigrationMap.NpmScope, StringComparison.Ordinal)) continue;
            if (Regex.IsMatch(import.Groups["names"].Value, @"(?<![\w$])" + former + @"(?![\w$])(?!\s+as\b)")) imported = true;
        }
        // The export's name in the braces, also when the import names it differently ({ runic as plugin }).
        file.Replace(new Regex(@"(?<=\bimport\s+(?:type\s+)?\{[^}]*?)(?<![\w$])" + former + @"(?![\w$])(?=[^}]*\}\s*from\s*[""']"
            + Regex.Escape(MigrationMap.NpmScope) + ")"), _ => MigrationMap.CoreCommand, "script-name");
        if (!imported) return;
        bool[] spans = SourceSpans.CommentsAndStrings(file.Text);
        // Not a property (x.runic) or an object key ({ runic: … }), which only share the word.
        file.Replace(ScriptToken(), match => match.Value == former && !spans[match.Index]
            && (match.Index == 0 || file.Text[match.Index - 1] != '.') && !ObjectKey().IsMatch(file.Text, match.Index + match.Length)
            ? MigrationMap.CoreCommand : null, "script-name");
    }

    private void Script(FileRewrite file, int start = 0, int end = -1)
    {
        // dotnet-runic was the package, the assembly and the command before the rename (D079.7, D079.20): each use takes
        // its own successor, and a use whose meaning is unclear is reported (ReportResidue).
        string core = Regex.Escape(map.FormerCoreCommand);
        file.Replace(DotnetRun(), _ => "dotnet " + MigrationMap.CoreCommand, "tool", start, end);
        // The command: run by dotnet, or a tool path's shim (tools/dotnet-runic, ~/.dotnet/tools/dotnet-runic).
        file.Replace(new Regex(@"(?<=\bdotnet tool run )" + core + @"(?![\w.-])"), _ => MigrationMap.CoreCommand, "tool", start, end);
        file.Replace(new Regex(@"(?<=\bdotnet )" + core + @"(?![\w.-])"), _ => MigrationMap.CoreCommand, "tool", start, end);
        file.Replace(new Regex(@"(?<=[/\\])" + core + @"(?![\w./\\-])"), _ => MigrationMap.CoreCommand, "tool", start, end);
        // The package: a NuGet package folder (lower case, runicartifex.*), and a package ID on a dotnet tool, dnx or
        // dotnet add package command line. The assembly: dotnet-runic.dll.
        LowerPackageIds(file, start, end);
        file.Replace(new Regex(@"(?<=(?:\bdotnet tool (?:install|update|uninstall|list|search|exec|restore)\b|\bdnx\b|\bdotnet add\b[^\n]*\bpackage\b)[^\n]*?)(?<![\w.-])"
            + core + @"(?![\w.-])"), _ => MigrationMap.CoreTool, "tool", start, end);
        file.Replace(new Regex(@"(?<![\w.-])" + core + @"(?=\.dll\b)"), _ => MigrationMap.CoreTool, "tool", start, end);
        file.Replace(new Regex(@"(?<![\w.-])" + Regex.Escape(map.FormerTranslationsTool) + @"(?![\w-])"), _ => MigrationMap.TranslationsTool, "tool", start, end);
        file.Replace(new Regex(@"(?<![A-Za-z0-9.@/-])" + Regex.Escape(map.FormerTranslationsCommand) + @"(?![A-Za-z0-9-])"),
            _ => MigrationMap.TranslationsCommand, "tool", start, end);
        file.Replace(KebabToken(), map.Templates, "template", start, end);
        file.Replace(TaskLabel(), _ => MigrationMap.CoreCommand, "tool", start, end);
        // A VS Code task or launch configuration that runs "dotnet" with the arguments ["runic", "dev"].
        file.Replace(TaskArgument(), _ => MigrationMap.CoreCommand, "tool", start, end);
        Family(file, start, end);
        file.Replace(Identifier(), map.MSBuildNames, "msbuild", start, end);
        file.Replace(DiagnosticToken(), map.Diagnostics, "diagnostic", start, end);
        file.Replace(MigrationMap.EnvironmentToken(), map.Environment, "environment", start, end);
        Paths(file, start, end);
        // A version before the rename exists only under the old ID: an ID moves with this release's version (ID@1.2.3,
        // a template's ID::1.2.3, ID --version 1.2.3).
        var edits = new List<(int, int, string, string, string)>();
        foreach (Match match in VersionPin().Matches(file.Text))
        {
            if (match.Index < start || (end >= 0 && match.Index >= end)) continue;
            string id = match.Groups["id"].Value;
            string renamed = id.StartsWith(MigrationMap.FormerDottedRoot, StringComparison.Ordinal)
                ? MigrationMap.DottedRoot + id[MigrationMap.FormerDottedRoot.Length..] : id;
            Group version = match.Groups["version"];
            if (MigrationEngine.NuGetVersion(renamed) is not { } target || Semver.Compare(version.Value, target) >= 0) continue;
            edits.Add((version.Index, version.Length, target, id + " " + version.Value, renamed + " " + target));
        }
        file.Edit(edits, "version");
        string text = file.Text;
        foreach (Match match in MigrationMap.EnvironmentToken().Matches(text))
        {
            if (match.Index < start || (end >= 0 && match.Index >= end) || map.Environment.ContainsKey(match.Value)) continue;
            file.Report(match.Index, match.Value, null,
                map.RemovedEnvironment.Contains(match.Value) ? RemovedEnvironmentReason : UnknownEnvironmentReason);
        }
        if (file.ReportOnly is null) ReportResidue(file, new bool[file.Text.Length + 1], start, end);
    }

    /// <summary>
    /// Lower-cased package IDs, as NuGet names its package folders (.nuget/packages/runic.desktop/0.24.0,
    /// $(NuGetPackageRoot)runic.desktop.gtk4/): runicartifex.*, not the rax.* of a lower-case protocol name; also a
    /// folder named by part of an ID and a variable (runic.desktop.nativeserver.static.${rid}).
    /// </summary>
    private void LowerPackageIds(FileRewrite file, int start = 0, int end = -1)
    {
        file.Replace(lowerPackage, match => lowerPackages.TryGetValue(match.Value, out string? renamed) ? renamed : null, "package", start, end);
        file.Replace(toolFolder, match => toolFolders.TryGetValue(match.Value, out string? renamed) ? renamed : null, "package", start, end);
        // The version folder after it (runicartifex.tool/0.24.0/): the old versions exist only under the old IDs.
        var edits = new List<(int, int, string, string, string)>();
        foreach (Match match in FolderVersion().Matches(file.Text))
        {
            if (match.Index < start || (end >= 0 && match.Index >= end)) continue;
            Group version = match.Groups["version"];
            string folder = match.Groups["folder"].Value;
            if (LowerVersion(folder) is not { } target || !Semver.IsPlain(version.Value) || Semver.Compare(version.Value, target) >= 0) continue;
            edits.Add((version.Index, version.Length, target, folder + "/" + version.Value, folder + "/" + target));
        }
        file.Edit(edits, "version");
    }

    /// <summary>This release's version of a package by its lower-cased ID, or of the packages a lower-cased prefix names.</summary>
    private static string? LowerVersion(string folder)
    {
        string prefix = folder.Split(['$', '*', '{'])[0].TrimEnd('.');
        if (prefix.Length == folder.Length && MigrationEngine.NuGetVersion(prefix) is { } exact) return exact;
        CompatibilitySetAuthority set = CompatibilitySetAuthority.Current;
        string[] versions = [.. set.NuGetPackages.Keys
            .Concat(set.Train.SelectMany(repository => repository.NuGetPatterns.Select(pattern => pattern.TrimEnd('*', '.'))))
            .Where(id => id.Equals(prefix, StringComparison.OrdinalIgnoreCase) || id.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)
                || prefix.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase))
            .Select(id => MigrationEngine.NuGetVersion(id)).OfType<string>().Distinct(StringComparer.Ordinal)];
        return versions.Length == 1 ? versions[0] : null;
    }

    // ---- the name classes

    private void Family(FileRewrite file, int start = 0, int end = -1) =>
        file.Replace(family, match => MigrationMap.DottedRoot + match.Groups[1].Value,
            "namespace", start, end);

    private void Npm(FileRewrite file)
    {
        file.Replace(NpmToken(), map.NpmPackages, "npm");
        // A generated file by its path (./generated/runic-clients.js, dist/generated/runic-mocks.d.ts).
        file.Replace(GeneratedFileToken(), map.GeneratedFiles, "path");
        // A path to a package folder named after the package (file:../packages/web/vite-plugin-…).
        var local = map.NpmPackages.ToDictionary(pair => pair.Key[MigrationMap.NpmScope.Length..], pair => pair.Value[MigrationMap.NpmScope.Length..]);
        file.Replace(FolderToken(), local, "npm");
    }

    private void Virtual(FileRewrite file) => file.Replace(VirtualToken(), map.VirtualModules, "virtual-module");

    private void Markup(FileRewrite file)
    {
        file.Replace(MarkupToken(), match => LongestMarkup(match.Value), "markup");
        foreach (Match match in MarkupToken().Matches(file.Text))
            file.Report(match.Index, match.Value, null, UnknownMarkupReason);
    }

    private string? LongestMarkup(string token)
    {
        for (string candidate = token; ; )
        {
            if (map.MarkupNames.TryGetValue(candidate, out string? renamed)) return renamed + token[candidate.Length..];
            int colon = candidate.LastIndexOf(':');
            if (colon <= candidate.IndexOf(':')) return null;
            candidate = candidate[..colon];
        }
    }

    /// <summary>Paths that the rename moved (D079.26, D079.29).</summary>
    private void Paths(FileRewrite file, int start = 0, int end = -1)
    {
        file.Replace(DirectoryArtifex(), _ => ".rax", "path", start, end);
        file.Replace(DotDirectory(), _ => ".rax", "path", start, end);
        file.Replace(DotPrefix(), _ => ".rax-", "path", start, end);
        file.Replace(ProjectFile(), _ => ProjectFileName, "path", start, end);
        file.Replace(CatalogFile(), _ => CatalogExtension, "path", start, end);
        file.Replace(IntermediateSegment(), _ => MigrationMap.CoreCommand, "path", start, end);
        file.Replace(OverridesSegment(), map.Catalogs, "path", start, end);
        // The hosts' own URLs (/_runic/bridge.js, /_runic/upload, /_runic_frame/; D085.10 and D089.2: no alias).
        file.Replace(HostSegment(), _ => "_" + MigrationMap.CoreCommand, "path", start, end);
    }

    // ---- versions (PLAN §4.2: "IDs and versions, to the rename minor's versions")

    private void PackageVersions(FileRewrite file)
    {
        var edits = new List<(int, int, string, string, string)>();
        foreach (Match match in PackageElement().Matches(file.Text))
        {
            string element = match.Value;
            Match id = IncludeAttribute().Match(element);
            if (!id.Success || nugetVersion(id.Groups["value"].Value) is not { } target) continue;
            string package = id.Groups["value"].Value;
            Match version = VersionAttribute().Match(element);
            if (!version.Success) version = VersionElement().Match(element);
            if (!version.Success) continue;
            Group value = version.Groups["value"];
            if (value.Value.Contains("$(", StringComparison.Ordinal))
            {
                file.Report(match.Index + value.Index, package + " " + value.Value, package + " " + target, VersionPropertyReason);
                continue;
            }
            // An exact pin ([0.24.0], as PackageDownload takes it) or a minimum ([0.24.0, )) keeps its brackets.
            Match pinned = BracketedVersion().Match(value.Value);
            Group current = pinned.Success ? pinned.Groups["version"] : value;
            if (!Semver.IsPlain(current.Value) || Semver.Compare(current.Value, target) >= 0)
            {
                if (!Semver.IsPlain(current.Value)) file.Report(match.Index + value.Index, package + " " + value.Value, package + " " + target, VersionPropertyReason);
                continue;
            }
            int at = match.Index + value.Index + (pinned.Success ? current.Index : 0);
            edits.Add((at, current.Length, target, package + " " + value.Value, package + " " + value.Value.Replace(current.Value, target, StringComparison.Ordinal)));
        }
        file.Edit(edits, "version");
    }

    private void NpmVersions(FileRewrite file)
    {
        var edits = new List<(int, int, string, string, string)>();
        foreach (Match match in NpmDependency().Matches(file.Text))
        {
            string name = match.Groups["name"].Value;
            if (npmVersion(name) is not { } target) continue;
            Group spec = match.Groups["spec"];
            string prefix = spec.Value.Length > 0 && spec.Value[0] is '^' or '~' or '=' ? spec.Value[..1] : "";
            string current = spec.Value[prefix.Length..];
            if (!Semver.IsPlain(current) || Semver.Compare(current, target) >= 0) continue;
            edits.Add((spec.Index + prefix.Length, current.Length, target, name + " " + current, name + " " + target));
        }
        file.Edit(edits, "version");
    }

    // ---- reports

    private void ReportEnvironment(FileRewrite file, string reason, bool[] spans)
    {
        foreach (Match match in MigrationMap.EnvironmentToken().Matches(file.Text))
        {
            string text = match.Value;
            map.Environment.TryGetValue(text, out string? renamed);
            file.Report(match.Index, text, renamed, map.RemovedEnvironment.Contains(text) ? RemovedEnvironmentReason
                : renamed is null ? UnknownEnvironmentReason : reason);
        }
    }

    /// <summary>A word with the old prefix left in code, outside comments and strings (PLAN §4.3, "unknown names").</summary>
    private static void ReportUnknown(FileRewrite file, bool[] spans)
    {
        foreach (Match match in UnknownWord().Matches(file.Text))
        {
            if (spans[Math.Min(match.Index, spans.Length - 1)]) continue;
            file.Report(match.Index, match.Value, null, UnknownNameReason);
        }
    }

    /// <summary>
    /// What the rename's own rules left for a reason of their own: the former tool's name where it may be the command or
    /// the package, the old prefix in upper case, and names split in a pattern (Runic(Window|View)). Outside comments.
    /// </summary>
    private void ReportResidue(FileRewrite file, bool[] comments, int start = 0, int end = -1)
    {
        bool Inside(Match match) => match.Index >= start && (end < 0 || match.Index < end) && !comments[Math.Min(match.Index, comments.Length - 1)];
        foreach (Match match in new Regex(@"(?<![\w-])" + Regex.Escape(map.FormerCoreCommand) + @"(?![\w-])").Matches(file.Text))
        {
            if (Inside(match)) file.Report(match.Index, match.Value, MigrationMap.CoreCommand + " or " + MigrationMap.CoreTool, ToolNameReason);
        }
        foreach (Match match in new Regex(@"(?<![\w-])" + Regex.Escape(map.FormerTranslationsTool) + @"(?![\w-])").Matches(file.Text))
        {
            if (Inside(match)) file.Report(match.Index, match.Value, MigrationMap.TranslationsTool, ToolNameReason);
        }
        foreach (Match match in UpperCaseWord().Matches(file.Text))
        {
            if (Inside(match) && !map.Diagnostics.ContainsKey(match.Value)) file.Report(match.Index, match.Value, null, UpperCaseReason);
        }
        foreach (Match match in SplitWord().Matches(file.Text))
        {
            if (Inside(match)) file.Report(match.Index, match.Value, null, SplitNameReason);
        }
    }

    private static void ReportPatterns(FileRewrite file, string reason, Regex pattern)
    {
        foreach (Match match in pattern.Matches(file.Text)) file.Report(match.Index, match.Value, null, reason);
    }

    // ---- patterns

    [GeneratedRegex(@"(^|/)\.(?:runic|rax)-translations/")] // rax-rename: keep
    private static partial Regex EditorStatePath();

    [GeneratedRegex(@"(?<=[""'])runic\.[a-z][a-z0-9.-]*(?=/\d)")] // rax-rename: keep
    private static partial Regex FormatTag();

    [GeneratedRegex(@"^packages(?:\.[A-Za-z0-9_-]+)?\.lock\.json$")]
    private static partial Regex PackagesLockName();

    [GeneratedRegex(@"(^|/)\.github/dependabot\.ya?ml$|(^|/)(?:\.github/)?renovate\.json5?$|(^|/)\.renovaterc(?:\.json)?$")]
    private static partial Regex BotPath();

    [GeneratedRegex(@"(?<![A-Za-z0-9_$])_*[A-Za-z][A-Za-z0-9_]*(?![A-Za-z0-9_$])")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"(?<![A-Za-z0-9_$])[A-Za-z_$][A-Za-z0-9_$]*(?![A-Za-z0-9_$])")]
    private static partial Regex ScriptToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])[A-Z]+[0-9]+(?![A-Za-z0-9_])")]
    private static partial Regex DiagnosticToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])X-[A-Za-z]+(?:-[A-Za-z]+)*(?![A-Za-z0-9_-])")]
    private static partial Regex HeaderToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])[a-z][a-z0-9]*(?:-[a-z0-9]+)+(?![A-Za-z0-9_-])")]
    private static partial Regex KebabToken();

    [GeneratedRegex(@"(?<=[/\\""'`])[a-z][a-z0-9-]*(?=\.(?:d\.ts|[cm]?[jt]sx?|json)(?![A-Za-z0-9]))")]
    private static partial Regex GeneratedFileToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_$-])(?<on>on)?(?<event>[a-z]+)(?![A-Za-z0-9_$-])")]
    private static partial Regex EventToken();

    [GeneratedRegex(@"\G\s*:(?!:)")]
    private static partial Regex ObjectKey();

    [GeneratedRegex(@"(?<![A-Za-z0-9_/@-])@runic-artifex/[a-z0-9-]+(?![a-z0-9-])")]
    private static partial Regex NpmToken();

    [GeneratedRegex(@"(?<=[/\\])[a-z][a-z0-9-]*(?=[""'`/\\])")]
    private static partial Regex FolderToken();

    [GeneratedRegex(@"(?<=@runic-artifex/[a-z0-9-]+/)[a-z][a-z0-9-]*(?![a-z0-9-])")]
    private static partial Regex SubpathToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])virtual:[a-z][a-z0-9-]*(?![a-z0-9-])")]
    private static partial Regex VirtualToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])runic:[A-Za-z][A-Za-z0-9_-]*(?::[A-Za-z][A-Za-z0-9_-]*)*")] // rax-rename: keep
    private static partial Regex MarkupToken();

    [GeneratedRegex(@"(?<=""catalog""\s*:\s*"")[a-z][a-z0-9.-]*(?="")")]
    private static partial Regex CatalogValue();

    [GeneratedRegex(@"""([A-Za-z_$][A-Za-z0-9_$]*)""(?=\s*:)")]
    private static partial Regex JsonKey();

    [GeneratedRegex(@"""scripts""\s*:\s*\{(?<body>[^{}]*)\}")]
    private static partial Regex ScriptsBlock();

    [GeneratedRegex(@"import\s+(?:type\s+)?(?<names>\{[^}]*\}|[A-Za-z_$][\w$]*(?:\s*,\s*\{[^}]*\})?)\s*from\s*[""'](?<from>[^""']+)[""']")]
    private static partial Regex ImportClause();

    [GeneratedRegex(@"(?<![\w-])dotnet runic(?![\w-])")] // rax-rename: keep
    private static partial Regex DotnetRun();

    [GeneratedRegex(@"(?<=[""'`])runic(?=: [a-z])")] // rax-rename: keep
    private static partial Regex TaskLabel();

    [GeneratedRegex(@"(?<=""args""\s*:\s*\[\s*"")runic(?="")")] // rax-rename: keep
    private static partial Regex TaskArgument();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])\.runic-artifex(?![A-Za-z0-9.-])")] // rax-rename: keep
    private static partial Regex DirectoryArtifex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])\.runic(?![A-Za-z0-9_.-])")] // rax-rename: keep
    private static partial Regex DotDirectory();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])\.runic-(?!artifex)(?=[a-z])")] // rax-rename: keep
    private static partial Regex DotPrefix();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.$-])runic\.json(?![A-Za-z0-9_])")] // rax-rename: keep
    private static partial Regex ProjectFile();

    [GeneratedRegex(@"(?<=[A-Za-z0-9_*}\]])\.rmf2(?![A-Za-z0-9_])")] // rax-rename: keep
    private static partial Regex CatalogFile();

    [GeneratedRegex(@"(?<=(?<![A-Za-z0-9_.-])obj[/\\])runic(?=[/\\])")] // rax-rename: keep
    private static partial Regex IntermediateSegment();

    [GeneratedRegex(@"(?<=/)_runic(?=/|_[a-z]+/)")] // rax-rename: keep
    private static partial Regex HostSegment();

    [GeneratedRegex(@"(?<=(?<![A-Za-z0-9_.-])overrides[/\\])[a-z][a-z0-9.-]*(?=[/\\])")]
    private static partial Regex OverridesSegment();

    [GeneratedRegex(@"<(?:PackageReference|PackageVersion|GlobalPackageReference|PackageDownload)\b[^>]*?(?:/>|>.*?</(?:PackageReference|PackageVersion|GlobalPackageReference|PackageDownload)\s*>)",
        RegexOptions.Singleline)]
    private static partial Regex PackageElement();

    [GeneratedRegex(@"(?<=<(?:PackageReference|PackageVersion|GlobalPackageReference|PackageDownload)\b[^>]*\b(?:Include|Update)\s*=\s*"")[^"";$]+(?="")")]
    private static partial Regex PackageAttribute();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.-])(?<folder>runicartifex\.[a-z0-9._-]*(?:\$\{?\w+\}?|\$\(\w+\))?)[/\\](?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)(?=[/\\""'`\s]|$)", RegexOptions.Multiline)]
    private static partial Regex FolderVersion();

    [GeneratedRegex(@"^\[(?<version>[^,\]\s]+)(?:\]|,\s*\))$")]
    private static partial Regex BracketedVersion();

    [GeneratedRegex(@"(?<![\w.-])(?<id>(?:RunicArtifex|Runic)\.[A-Z][A-Za-z0-9.-]*?)(?:@|::|[ \t]+(?:--version|-v)[ \t]+|[ \t]+--version=)(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)(?![\w.-])")] // rax-rename: keep
    private static partial Regex VersionPin();

    [GeneratedRegex(@"(?<![A-Za-z0-9_$])RUNIC(?!_)(?:[.-][A-Za-z0-9]|[A-Z0-9])[A-Za-z0-9.-]*")] // rax-rename: keep
    private static partial Regex UpperCaseWord();

    [GeneratedRegex(@"(?<![A-Za-z0-9_$.])(?:I?Runic|runic)(?=[(\[|\\?])")] // rax-rename: keep
    private static partial Regex SplitWord();

    [GeneratedRegex(@"\b(?:Include|Update)\s*=\s*""(?<value>[^""]*)""")]
    private static partial Regex IncludeAttribute();

    [GeneratedRegex(@"\b(?:Version|VersionOverride)\s*=\s*""(?<value>[^""]*)""")]
    private static partial Regex VersionAttribute();

    [GeneratedRegex(@"<(?:Version|VersionOverride)>(?<value>[^<]*)</(?:Version|VersionOverride)>")]
    private static partial Regex VersionElement();

    [GeneratedRegex(@"""(?<name>@runic-artifex/[a-z0-9-]+)""\s*:\s*""(?<spec>[^""]*)""")]
    private static partial Regex NpmDependency();

    // A word that continues after the old prefix (RunicVersion, IRunicThing, useRunicX), not the bare word, which is prose
    // or a user's own name more often than a Runic Artifex one.
    [GeneratedRegex(@"(?<![A-Za-z0-9_$])[A-Za-z0-9_$]*(?:Runic|runic)(?!Artifex|artifex|_artifex)(?=[A-Z0-9_])[A-Za-z0-9_$]*(?![A-Za-z0-9_$])")] // rax-rename: keep
    private static partial Regex UnknownWord();

    [GeneratedRegex(@"(?<![A-Za-z0-9_.-])Runic\.\*")] // rax-rename: keep
    private static partial Regex OldPattern();

    // In a source mapping or an update group, also a regular expression of the old prefix (^Runic\., escaped in JSON).
    [GeneratedRegex(@"(?<![A-Za-z0-9_.-])\^?Runic(?:\\{1,2}\.|\.\*|\*)")] // rax-rename: keep
    private static partial Regex ConfiguredPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])runic(?![A-Za-z0-9_]|-artifex)", RegexOptions.IgnoreCase)] // rax-rename: keep
    private static partial Regex NixWord();
}

/// <summary>Plain semantic versions, as package references and npm dependencies write them.</summary>
internal static partial class Semver
{
    internal static bool IsPlain(string version) => Plain().IsMatch(version);

    /// <summary>Compares two plain versions; a prerelease sorts before its release.</summary>
    internal static int Compare(string left, string right)
    {
        Match a = Plain().Match(left), b = Plain().Match(right);
        if (!a.Success || !b.Success) return string.CompareOrdinal(left, right);
        for (int part = 1; part <= 3; part++)
        {
            int compared = long.Parse(a.Groups[part].Value, System.Globalization.CultureInfo.InvariantCulture)
                .CompareTo(long.Parse(b.Groups[part].Value, System.Globalization.CultureInfo.InvariantCulture));
            if (compared != 0) return compared;
        }
        string pa = a.Groups[4].Value, pb = b.Groups[4].Value;
        if (pa.Length == 0 && pb.Length == 0) return 0;
        if (pa.Length == 0) return 1;
        if (pb.Length == 0) return -1;
        return string.CompareOrdinal(pa, pb);
    }

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex Plain();
}
