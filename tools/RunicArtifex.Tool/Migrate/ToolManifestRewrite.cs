using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>
/// <c>.config/dotnet-tools.json</c> and a root <c>dotnet-tools.json</c> (PLAN §4.2): the former core tool becomes
/// <c>RunicArtifex.Tool</c> with the command <c>rax</c>, the former Translations tool <c>RunicArtifex.Translations.Tool</c>
/// with <c>rax-translations</c>, at this release's versions. A former entry whose successor the manifest already lists is
/// removed (U3: when two tools claim one command, the first one wins silently).
/// </summary>
internal static partial class ToolManifestRewrite
{
    internal static void Apply(FileRewrite file, MigrationMap map, Func<string, string?> version)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(file.Text, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException)
        {
            file.Report(0, file.Path, null, "a tool manifest that is not valid JSON: change its tool IDs by hand");
            return;
        }
        if (root is not JsonObject manifest || manifest["tools"] is not JsonObject tools) return;

        (string Former, string Tool, string Command)[] renames =
        [
            (map.FormerCoreTool, MigrationMap.CoreTool, MigrationMap.CoreCommand),
            (map.FormerTranslationsTool, MigrationMap.TranslationsTool, MigrationMap.TranslationsCommand),
        ];
        if (!tools.Any(tool => renames.Any(rename => Same(tool.Key, rename.Former)))) return;

        var rewritten = new JsonObject();
        foreach ((string key, JsonNode? value) in tools.ToArray())
        {
            int line = file.LineOf(Math.Max(0, file.Text.IndexOf("\"" + key + "\"", StringComparison.Ordinal)));
            var rename = renames.FirstOrDefault(rename => Same(key, rename.Former));
            if (rename.Former is null)
            {
                rewritten[key] = value?.DeepClone();
                continue;
            }
            if (tools.Any(tool => Same(tool.Key, rename.Tool)))
            {
                file.Changes.Add(new MigrationChange(line, key, "(removed: " + rename.Tool + " is listed)", "tool"));
                continue;
            }
            var entry = value is JsonObject old ? (JsonObject)old.DeepClone() : new JsonObject();
            string? current = entry["version"]?.GetValue<string>();
            string target = version(rename.Tool) ?? current ?? "";
            entry["version"] = current is not null && Semver.IsPlain(current) && Semver.IsPlain(target) && Semver.Compare(current, target) > 0
                ? current : target;
            entry["commands"] = new JsonArray(rename.Command);
            file.Changes.Add(new MigrationChange(line, key, rename.Tool, "tool"));
            rewritten[rename.Tool] = entry;
        }
        manifest["tools"] = rewritten;

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, IndentSize = 2, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            manifest.WriteTo(writer);
        string newline = file.Original.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string text = Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", newline, StringComparison.Ordinal);
        // A command list written on one line, as the templates and `dotnet new tool-manifest` users write it, stays on one.
        if (InlineCommands().IsMatch(file.Original)) text = ExpandedCommands().Replace(text, "\"commands\": [${command}]");
        file.Text = text + newline;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"""commands""[ \t]*:[ \t]*\[[ \t]*""[^""\r\n]*""[ \t]*\]")]
    private static partial System.Text.RegularExpressions.Regex InlineCommands();

    [System.Text.RegularExpressions.GeneratedRegex(@"""commands"": \[\r?\n\s*(?<command>""[^""\r\n]*"")\r?\n\s*\]")]
    private static partial System.Text.RegularExpressions.Regex ExpandedCommands();

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
