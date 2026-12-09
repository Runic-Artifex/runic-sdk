using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>One replacement in a file.</summary>
internal sealed record MigrationChange(
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("old")] string Old,
    [property: JsonPropertyName("new")] string New,
    [property: JsonPropertyName("kind")] string Kind);

/// <summary>A file whose text <c>migrate</c> rewrote, or would rewrite in a dry run.</summary>
internal sealed record MigrationRewritten(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("changes")] IReadOnlyList<MigrationChange> Changes);

/// <summary>A file or folder that <c>migrate</c> moved: with <c>git mv</c> when <see cref="Git"/>.</summary>
internal sealed record MigrationMove(
    [property: JsonPropertyName("from")] string From,
    [property: JsonPropertyName("to")] string To,
    [property: JsonPropertyName("git")] bool Git);

/// <summary>A file that <c>migrate</c> deleted, such as a NuGet lock file, with what to run instead.</summary>
internal sealed record MigrationDeleted(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("reason")] string Reason);

/// <summary>A name that stays as it is: <c>migrate</c> reports it instead of rewriting it (PLAN §4.3).</summary>
internal sealed record MigrationReported(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("suggestion")] string? Suggestion,
    [property: JsonPropertyName("reason")] string Reason);

/// <summary>The rename map the report was made with.</summary>
internal sealed record MigrationMapInfo(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("names")] int Names);

/// <summary>
/// The <c>rax.application.tool.migrate/1</c> payload: what <c>rax migrate</c> rewrote, moved and deleted, what it only
/// reported, and the steps left to the user. DevKit reads <c>rewritten</c>, <c>moved</c> and <c>reported</c> (D079.13).
/// README.md documents the schema; keep both in sync.
/// </summary>
internal sealed record MigrateCommandResult(
    [property: JsonPropertyName("directory")] string Directory,
    [property: JsonPropertyName("dryRun")] bool DryRun,
    [property: JsonPropertyName("includeScripts")] bool IncludeScripts,
    [property: JsonPropertyName("nothingToDo")] bool NothingToDo,
    [property: JsonPropertyName("rewritten")] IReadOnlyList<MigrationRewritten> Rewritten,
    [property: JsonPropertyName("moved")] IReadOnlyList<MigrationMove> Moved,
    [property: JsonPropertyName("deleted")] IReadOnlyList<MigrationDeleted> Deleted,
    [property: JsonPropertyName("reported")] IReadOnlyList<MigrationReported> Reported,
    [property: JsonPropertyName("manualSteps")] IReadOnlyList<string> ManualSteps,
    [property: JsonPropertyName("map")] MigrationMapInfo Map) : IToolCommandResult<MigrateCommandResult>
{
    internal const string PayloadType = "rax.application.tool.migrate/1";

    /// <summary>The exit code when something is only reported, not rewritten (PLAN §4.3).</summary>
    internal const int ReportedExitCode = 2;

    static string IToolCommandResult<MigrateCommandResult>.PayloadType => PayloadType;

    static JsonTypeInfo<MigrateCommandResult> IToolCommandResult<MigrateCommandResult>.JsonTypeInfo =>
        MigrateCommandJsonContext.Default.MigrateCommandResult;

    [JsonIgnore]
    public string HumanOutput { get; init; } = "";

    public MigrateCommandResult WithHumanOutput(string humanOutput) => this with { HumanOutput = humanOutput };

    public override string ToString() => HumanOutput;

    /// <summary>The report as text: per kind, and in a dry run every line-level replacement.</summary>
    internal string Describe()
    {
        var text = new StringBuilder();
        text.Append("rax migrate").Append(DryRun ? " --dry-run" : "").Append(": ").AppendLine(Directory);
        if (NothingToDo) text.AppendLine("Nothing to do: no file uses a name the rename changed.");
        if (Rewritten.Count > 0)
        {
            text.Append(DryRun ? "Would rewrite " : "Rewrote ").Append(Rewritten.Count).AppendLine(Rewritten.Count == 1 ? " file:" : " files:");
            foreach (MigrationRewritten file in Rewritten)
            {
                text.Append("  ").Append(file.Path).Append(" (").Append(file.Changes.Count).AppendLine(file.Changes.Count == 1 ? " change)" : " changes)");
                foreach (MigrationChange change in file.Changes)
                    text.Append("    ").Append(change.Line).Append(": ").Append(change.Old).Append(" -> ").AppendLine(change.New);
            }
        }
        if (Moved.Count > 0)
        {
            text.Append(DryRun ? "Would move " : "Moved ").Append(Moved.Count).AppendLine(Moved.Count == 1 ? " path:" : " paths:");
            foreach (MigrationMove move in Moved)
                text.Append("  ").Append(move.From).Append(" -> ").Append(move.To).AppendLine(move.Git ? " (git mv)" : "");
        }
        if (Deleted.Count > 0)
        {
            text.Append(DryRun ? "Would delete " : "Deleted ").Append(Deleted.Count).AppendLine(Deleted.Count == 1 ? " file:" : " files:");
            foreach (MigrationDeleted file in Deleted) text.Append("  ").Append(file.Path).Append(": ").AppendLine(file.Reason);
        }
        if (Reported.Count > 0)
        {
            text.Append("Reported but not changed (").Append(Reported.Count).AppendLine("):");
            foreach (IGrouping<string, MigrationReported> reason in Reported.GroupBy(item => item.Reason))
            {
                text.Append("  ").Append(reason.Key).AppendLine(":");
                foreach (MigrationReported item in reason)
                {
                    text.Append("    ").Append(item.Path).Append(':').Append(item.Line).Append(": ").Append(item.Text);
                    if (item.Suggestion is { Length: > 0 } suggestion) text.Append(" -> ").Append(suggestion);
                    text.AppendLine();
                }
            }
        }
        if (ManualSteps.Count > 0)
        {
            text.AppendLine(DryRun ? "Then, by hand:" : "Next, by hand:");
            foreach (string step in ManualSteps) text.Append("  - ").AppendLine(step);
        }
        return text.ToString().TrimEnd();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MigrateCommandResult))]
internal sealed partial class MigrateCommandJsonContext : JsonSerializerContext;
