using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>
/// The rename's map (D079, the rename plan's <c>rax-map.json</c>), embedded as <c>Migrate/rax-map.json</c>, read into
/// the word lists that <c>rax migrate</c> rewrites in a user project. Only enumerated names are rewritten (PLAN §4.2):
/// the map's packages, the dotted names of the packages' families, public C# and MSBuild names, diagnostic IDs,
/// environment variables, markup names, and the npm names and TypeScript exports below. A user's own namespace or type
/// that merely starts with the old prefix is not in any of them.
/// </summary>
/// <remarks>
/// The spellings before the rename that this file names as text stay as written when the rename's map is applied again
/// (a line marked <c>rax-rename: keep</c> keeps its literals, D090.1). Every other old name comes from the map.
/// </remarks>
internal sealed partial class MigrationMap
{
    internal const string ResourceName = "RunicArtifex.Application.Tool.Migrate.rax-map.json";

    /// <summary>The prefix of the old dotted names and package IDs, which becomes <see cref="DottedRoot"/>.</summary>
    internal const string FormerDottedRoot = "Runic."; // rax-rename: keep
    internal const string DottedRoot = "RunicArtifex.";

    /// <summary>The npm scope, which the rename keeps (D079.4).</summary>
    internal const string NpmScope = "@runic-artifex/";

    /// <summary>
    /// The TypeScript names the npm packages export whose spelling the rename changed, by their new spelling; the map
    /// gives each one's former spelling. The map has no "exported" flag (PLAN §4.2: <c>identifier-lower (exported
    /// only)</c>), so this list holds it; MigrateTests checks it against the packages' exports. <c>rax</c> is the Vite
    /// plugin's function, <c>raxTranslations</c> the Translations Vite plugin's, and <c>__raxBridge</c> the page global
    /// that tests read.
    /// </summary>
    internal static readonly string[] ScriptExports =
    [
        "CurrentRaxInstance", "InjectRaxInstanceOptions", "RaxBlob", "RaxBridgeCall", "RaxBridgeCallHandler",
        "RaxBridgeCallOutcome", "RaxBridgeCallReport", "RaxBridgeClient", "RaxClientOptions", "RaxClientRequest",
        "RaxClientResponse", "RaxComponentBridge", "RaxComponentConnection", "RaxComponentContext", "RaxComponentDefinition",
        "RaxComponentElement", "RaxComponentEndpoint", "RaxComponentMount", "RaxComponentMountOptions", "RaxComponentOptions",
        "RaxComponentStyle", "RaxDevSessionProxyOptions", "RaxDevelopmentState", "RaxDiagnosticDetail",
        "RaxDiagnosticDetailValue", "RaxDiagnosticEntry", "RaxDiagnosticFailure", "RaxDiagnosticSource",
        "RaxDiagnosticSummary", "RaxExperimentalViteOptions", "RaxFieldDirective", "RaxFilter", "RaxHandlerAnalysis",
        "RaxHandlerBinding", "RaxHandlerCall", "RaxHandlerPosition", "RaxHostedRegion", "RaxHostedRegionElement",
        "RaxHostedRegionProps", "RaxInspectApi", "RaxInspectCall", "RaxInspectCommand", "RaxInspectComponent",
        "RaxInspectDescription", "RaxInspectEvidence", "RaxInspectLocation", "RaxInspectMember", "RaxInspectMessage",
        "RaxInspectRecentCall", "RaxInspectSnapshot", "RaxInspectText", "RaxInspectView", "RaxInspectViewModel",
        "RaxInstance", "RaxInstanceOptions", "RaxInstanceProvider", "RaxInstanceProviderProps", "RaxOpenResolution",
        "RaxOtlpOptions", "RaxQuery", "RaxSortKey", "RaxSourceLocation", "RaxSourceMap", "RaxSourceMember",
        "RaxSourceMemberKind", "RaxSourceViewModel", "RaxStackFrame", "RaxSvelteKitAdapterOptions", "RaxSvelteKitMode",
        "RaxSvelteKitPrerenderedOptions", "RaxSvelteKitSpaOptions", "RaxText", "RaxTextKey", "RaxTextPipe",
        "RaxTimelineEntry", "RaxTraceKind", "RaxViewOutlet", "RaxViewSnapshot", "RaxViewStateValue", "RaxViteOptions",
        "RaxVitePlugin", "RaxVitePluginApi", "configureRaxText", "configureRaxViewsText", "createRaxInstance",
        "defineRaxComponent", "englishRaxText", "getRaxInstance", "injectRaxInstance", "provideRaxInstance", "rax",
        "raxAdapter", "raxComponentMount", "raxDevSessionProxy", "raxFieldModel", "raxInstanceKey",
        "raxPrerenderedPageOptions", "raxProducerNames", "raxSpaPageOptions", "raxText", "raxTextKeys", "raxViewsCatalog",
        "raxViewsFieldErrorText", "raxViewsMessages", "raxViewsText", "raxViewsTransport", "resolveRaxViewsText",
        "setRaxInstance", "useRaxInstance", "validateRaxField", "raxTranslations", "__raxBridge",
    ];

    /// <summary>The custom element tags of <c>@runic-artifex/angular</c>, by their new spelling.</summary>
    internal static readonly string[] ElementTags = ["rax-view-outlet", "rax-hosted-region", "rax-region-outlets"];

    /// <summary>The DOM events of the hosted region elements, by their new spelling (<c>on…</c> handlers in Svelte, <c>@…</c> in Vue).</summary>
    internal static readonly string[] ElementEventNames = ["raxregionstatechange", "raxregiontitlechange"];

    /// <summary>
    /// The catalog IDs of the libraries' own Translations catalogs (the Views' and Command Line's), by their new
    /// spelling: an application's <c>overrides</c> name them, and its override folder is named after them.
    /// </summary>
    internal static readonly string[] CatalogIds = ["rax-views", "rax-command-line"];

    /// <summary>
    /// The files the Views generator writes beside a page's own sources, which the page or a library package names by
    /// path (<c>./generated/rax-clients.js</c>, a package's <c>exports</c>), by their new spelling without the extension.
    /// The page scripts the hosts serve are not among them: an application that keeps a copy of one under the old name
    /// keeps it (the rehearsal of 0.24.0's examples found one).
    /// </summary>
    internal static readonly string[] GeneratedFileNames = ["rax-clients", "rax-mocks", "rax-client-modules"];

    /// <summary>The template short names (D079.30), by their new spelling.</summary>
    internal static readonly string[] TemplateShortNames = ["rax-app", "rax-view"];

    /// <summary>The Translations tool's command (D079.20), by its new spelling.</summary>
    internal const string TranslationsCommand = "rax-translations";

    /// <summary>The core tool's command (D079.20).</summary>
    internal const string CoreCommand = "rax";

    private MigrationMap() { }

    /// <summary>The map's <c>version</c>.</summary>
    internal int FormatVersion { get; private init; }

    /// <summary>The SHA-256 of the embedded map, hexadecimal: what the report and the map's test name.</summary>
    internal string Sha256 { get; private init; } = "";

    /// <summary>How many concrete names the map enumerates.</summary>
    internal int NameCount { get; private init; }

    /// <summary>NuGet package IDs, old → new, without case (tool packages included).</summary>
    internal FrozenDictionary<string, string> Packages { get; private init; } = null!;

    /// <summary>The second segments of the old dotted package IDs (<c>Application</c>, <c>Desktop</c>, …).</summary>
    internal IReadOnlyList<string> Families { get; private init; } = [];

    /// <summary>Public C# names (types, members, attributes), old → new.</summary>
    internal FrozenDictionary<string, string> CSharpNames { get; private init; } = null!;

    /// <summary>Public MSBuild properties, items and targets (D093.3 <c>msbuild-public</c>), old → new.</summary>
    internal FrozenDictionary<string, string> MSBuildNames { get; private init; } = null!;

    /// <summary>MSBuild names an earlier release already renamed or removed (<c>msbuild-former</c>): only reported.</summary>
    internal FrozenSet<string> FormerMSBuildNames { get; private init; } = null!;

    /// <summary>Diagnostic IDs (D079.24), old → new.</summary>
    internal FrozenDictionary<string, string> Diagnostics { get; private init; } = null!;

    /// <summary>Environment variables (D079.25), old → new.</summary>
    internal FrozenDictionary<string, string> Environment { get; private init; } = null!;

    /// <summary>Environment variables removed in the rename minor (D085.5): only reported.</summary>
    internal FrozenSet<string> RemovedEnvironment { get; private init; } = null!;

    /// <summary>MF2 markup and function names (D079.28), old → new, such as the namespace's <c>link</c>.</summary>
    internal FrozenDictionary<string, string> MarkupNames { get; private init; } = null!;

    /// <summary>npm package names whose name changed, old → new, with the scope.</summary>
    internal FrozenDictionary<string, string> NpmPackages { get; private init; } = null!;

    /// <summary>TypeScript names the packages export (<see cref="ScriptExports"/>), old → new.</summary>
    internal FrozenDictionary<string, string> ScriptNames { get; private init; } = null!;

    /// <summary>Custom element tags (<see cref="ElementTags"/>), old → new.</summary>
    internal FrozenDictionary<string, string> ElementNames { get; private init; } = null!;

    /// <summary>Generated file names (<see cref="GeneratedFileNames"/>), old → new.</summary>
    internal FrozenDictionary<string, string> GeneratedFiles { get; private init; } = null!;

    /// <summary>DOM events (<see cref="ElementEventNames"/>), old → new.</summary>
    internal FrozenDictionary<string, string> ElementEvents { get; private init; } = null!;

    /// <summary>Library catalog IDs (<see cref="CatalogIds"/>), old → new.</summary>
    internal FrozenDictionary<string, string> Catalogs { get; private init; } = null!;

    /// <summary>Template short names (<see cref="TemplateShortNames"/>), old → new.</summary>
    internal FrozenDictionary<string, string> Templates { get; private init; } = null!;

    /// <summary>Vite virtual module IDs (<c>virtual:</c>…), old → new.</summary>
    internal FrozenDictionary<string, string> VirtualModules { get; private init; } = null!;

    /// <summary>Format and protocol names (<c>….editor-state</c> of a <c>$schema</c>, D079.27), old → new.</summary>
    internal FrozenDictionary<string, string> FormatNames { get; private init; } = null!;

    /// <summary>HTTP header names (D079.27), old → new.</summary>
    internal FrozenDictionary<string, string> Headers { get; private init; } = null!;

    /// <summary>The former tool package IDs and commands, by the new ID.</summary>
    internal string FormerCoreTool { get; private init; } = "";
    internal string FormerCoreCommand { get; private init; } = "";
    internal string FormerTranslationsTool { get; private init; } = "";
    internal string FormerTranslationsCommand { get; private init; } = "";
    internal const string CoreTool = "RunicArtifex.Tool";
    internal const string TranslationsTool = "RunicArtifex.Translations.Tool";

    internal static MigrationMap Current => current.Value;

    private static readonly Lazy<MigrationMap> current = new(Load);

    private static MigrationMap Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded rename map '{ResourceName}' is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Parse(buffer.ToArray());
    }

    /// <summary>Reads the map's bytes.</summary>
    internal static MigrationMap Parse(byte[] map)
    {
        using JsonDocument document = JsonDocument.Parse(map);
        JsonElement root = document.RootElement;
        var names = new List<Entry>();
        foreach (JsonElement name in root.GetProperty("names").EnumerateArray())
        {
            names.Add(new Entry(
                Text(name, "old"), Text(name, "new"), Text(name, "category"), Text(name, "kind"), Text(name, "rule")));
        }

        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Entry entry in names.Where(entry => entry.Category == "package" && entry.Old != entry.New))
            packages[entry.Old] = entry.New;
        string[] families = [.. packages.Keys
            .Where(id => id.StartsWith(FormerDottedRoot, StringComparison.Ordinal))
            .Select(id => id[FormerDottedRoot.Length..].Split('.')[0])
            .Distinct(StringComparer.Ordinal)
            .OrderBy(family => family, StringComparer.Ordinal)];

        // Public C# names: the map's public-api kind, and the names with the old prefix inside them (AddRunicViews,
        // ReactiveRunicView), which the map's inventory files as internal because it reads public names from PublicAPI
        // files by their first word only, and which include the generated AddRunicViews. Whole words, so a user's own
        // type that merely contains the old prefix is untouched unless it has exactly such a name. An attribute is also
        // written without its suffix.
        var csharp = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Entry entry in names.Where(entry => entry.Category == "identifier" && Identifier().IsMatch(entry.Old)
            && (entry.Kind == "public-api" || (entry.Rule == "pascal-inner" && entry.Kind != "private"))))
        {
            csharp[entry.Old] = entry.New;
        }
        foreach ((string old, string renamed) in csharp.ToArray())
        {
            if (old.EndsWith("Attribute", StringComparison.Ordinal) && renamed.EndsWith("Attribute", StringComparison.Ordinal))
                csharp.TryAdd(old[..^"Attribute".Length], renamed[..^"Attribute".Length]);
        }

        var msbuild = Pairs(names, entry => entry.Kind == "msbuild-public" && Identifier().IsMatch(entry.Old));
        var formerMSBuild = names.Where(entry => entry.Kind == "msbuild-former").Select(entry => entry.Old.Trim())
            .ToFrozenSet(StringComparer.Ordinal);
        var diagnostics = Pairs(names, entry => entry.Category == "diagnostic" && Identifier().IsMatch(entry.Old));

        // Environment variables: the bare names among the map's, and those inside longer names (process.env.X).
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (Entry entry in names.Where(entry => entry.Category == "environment"))
        {
            if (entry.Kind == "env-removed")
            {
                removed.Add(entry.Old);
                continue;
            }
            MatchCollection olds = EnvironmentToken().Matches(entry.Old);
            MatchCollection news = RenamedEnvironmentToken().Matches(entry.New);
            if (olds.Count != news.Count) continue;
            for (int index = 0; index < olds.Count; index++)
                environment.TryAdd(olds[index].Value, news[index].Value);
        }

        var markup = Pairs(names, entry => entry.Category == "mf2");

        string Former(string renamed) => FormerOf(names, renamed);
        var npm = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in CompatibilityNpmNames())
        {
            string local = name[NpmScope.Length..];
            if (!local.Contains(CoreCommand, StringComparison.Ordinal)) continue;
            npm[NpmScope + Former(local)] = name;
        }

        var virtualModules = Pairs(names, entry => entry.Rule == "vite-virtual");
        var headers = Pairs(names, entry => entry.Rule == "http-header" && HeaderName().IsMatch(entry.Old));
        var formats = Pairs(names, entry => entry.Category == "lower-dotted" && FormatName().IsMatch(entry.Old)
            && entry.New.StartsWith(CoreCommand + ".", StringComparison.Ordinal));

        return new MigrationMap
        {
            FormatVersion = root.GetProperty("version").GetInt32(),
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(map)),
            NameCount = names.Count,
            Packages = packages.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            Families = families,
            CSharpNames = csharp.ToFrozenDictionary(StringComparer.Ordinal),
            MSBuildNames = msbuild,
            FormerMSBuildNames = formerMSBuild,
            Diagnostics = diagnostics,
            Environment = environment.ToFrozenDictionary(StringComparer.Ordinal),
            RemovedEnvironment = removed.ToFrozenSet(StringComparer.Ordinal),
            MarkupNames = markup,
            NpmPackages = npm.ToFrozenDictionary(StringComparer.Ordinal),
            ScriptNames = ScriptExports.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            ElementNames = ElementTags.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            ElementEvents = ElementEventNames.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            GeneratedFiles = GeneratedFileNames.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            Catalogs = CatalogIds.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            Templates = TemplateShortNames.ToFrozenDictionary(Former, name => name, StringComparer.Ordinal),
            VirtualModules = virtualModules,
            Headers = headers,
            FormatNames = formats,
            FormerCoreTool = packages.Single(pair => pair.Value == CoreTool).Key,
            FormerTranslationsTool = packages.Single(pair => pair.Value == TranslationsTool).Key,
            FormerCoreCommand = packages.Single(pair => pair.Value == CoreTool).Key,
            FormerTranslationsCommand = Former(TranslationsCommand),
        };
    }

    /// <summary>The map's one former spelling of a name the rename produced.</summary>
    private static string FormerOf(IReadOnlyList<Entry> names, string renamed)
    {
        string[] olds = [.. names.Where(entry => entry.New == renamed && entry.Old.Length > 0 && !entry.Old.Contains('.')
                && !entry.Old.Contains(' ')).Select(entry => entry.Old).Distinct(StringComparer.Ordinal)];
        return olds.Length == 1
            ? olds[0]
            : throw new InvalidOperationException($"The rename map has {olds.Length} former spellings of '{renamed}'.");
    }

    /// <summary>The npm names of this release's compatibility set and of the train's other repositories.</summary>
    private static IEnumerable<string> CompatibilityNpmNames() =>
        CompatibilitySetAuthority.Current.NpmPackages.Keys
            .Concat(CompatibilitySetAuthority.Current.Train.SelectMany(repository => repository.NpmPackages))
            .Where(name => name.StartsWith(NpmScope, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);

    private static FrozenDictionary<string, string> Pairs(IEnumerable<Entry> names, Func<Entry, bool> predicate)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Entry entry in names.Where(entry => entry.Old.Length > 0 && entry.Old != entry.New && predicate(entry)))
            pairs.TryAdd(entry.Old.Trim(), entry.New.Trim());
        return pairs.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    private sealed record Entry(string Old, string New, string Category, string Kind, string Rule);

    [GeneratedRegex(@"^_*[A-Za-z][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"(?<![A-Za-z0-9])_*RUNIC_[A-Z0-9_]*[A-Z0-9]")] // rax-rename: keep
    internal static partial Regex EnvironmentToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9])_*RAX_[A-Z0-9_]*[A-Z0-9]")]
    private static partial Regex RenamedEnvironmentToken();

    [GeneratedRegex(@"^runic\.[a-z][a-z0-9-]*(?:\.[a-z][a-z0-9-]*)*$")] // rax-rename: keep
    private static partial Regex FormatName();

    [GeneratedRegex(@"^X-[A-Za-z]+(?:-[A-Za-z]+)*$")]
    private static partial Regex HeaderName();
}
