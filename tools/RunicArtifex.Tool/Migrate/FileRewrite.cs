using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RunicArtifex.Application.Tool.Migrate;

/// <summary>
/// The rewrite of one text file: its current text, the changes made to it and what was only reported. Replacements
/// never add or remove a line break, so a match's line is the line of the original text.
/// </summary>
internal sealed class FileRewrite
{
    private List<int>? lineStarts;
    private string text;

    private readonly int lineOffset;

    /// <param name="path">The file's path relative to the migrated folder.</param>
    /// <param name="text">The file's text, or a part of it.</param>
    /// <param name="lineOffset">For a part of a file, the lines of the file before it.</param>
    internal FileRewrite(string path, string text, int lineOffset = 0)
    {
        Path = path;
        Original = text;
        this.text = text;
        this.lineOffset = lineOffset;
    }

    /// <summary>The file's path relative to the migrated folder, with forward slashes.</summary>
    internal string Path { get; }

    internal string Original { get; }

    internal string Text
    {
        get => text;
        set
        {
            text = value;
            lineStarts = null;
        }
    }

    internal List<MigrationChange> Changes { get; } = [];

    internal List<MigrationReported> Reported { get; } = [];

    /// <summary>
    /// When set, a replacement is reported with this reason instead of made: a script without
    /// <c>--include-scripts</c> (PLAN §4.2), or a file <c>migrate</c> only reads.
    /// </summary>
    internal string? ReportOnly { get; set; }

    internal bool Changed => !string.Equals(Text, Original, StringComparison.Ordinal);

    /// <summary>The 1-based line of an index in the text.</summary>
    internal int LineOf(int index)
    {
        if (lineStarts is null)
        {
            lineStarts = [0];
            for (int at = 0; at < text.Length; at++)
            {
                if (text[at] == '\n') lineStarts.Add(at + 1);
            }
        }
        int found = lineStarts.BinarySearch(index);
        return (found >= 0 ? found : ~found - 1) + 1 + lineOffset;
    }

    /// <summary>
    /// Replaces each match whose <paramref name="replacement"/> is not null, between <paramref name="start"/> and
    /// <paramref name="end"/> of the current text, and records it, or reports it under <see cref="ReportOnly"/>.
    /// </summary>
    internal void Replace(Regex pattern, Func<Match, string?> replacement, string kind, int start = 0, int end = -1)
    {
        string text = Text;
        if (end < 0) end = text.Length;
        var builder = new System.Text.StringBuilder(text.Length + 64);
        int position = 0;
        bool replaced = false;
        for (Match match = pattern.Match(text, start); match.Success && match.Index < end; match = match.NextMatch())
        {
            string? value = replacement(match);
            if (value is null || string.Equals(value, match.Value, StringComparison.Ordinal)) continue;
            int line = LineOf(match.Index);
            if (ReportOnly is { } reason)
            {
                Report(match.Index, match.Value, value, reason);
                continue;
            }
            Changes.Add(new MigrationChange(line, match.Value, value, kind));
            builder.Append(text, position, match.Index - position).Append(value);
            position = match.Index + match.Length;
            replaced = true;
        }
        if (!replaced) return;
        builder.Append(text, position, text.Length - position);
        Text = builder.ToString();
    }

    /// <summary>
    /// Replaces spans of the current text found by a scan (non-overlapping), recording each with its own old and new
    /// label, or reports them under <see cref="ReportOnly"/>.
    /// </summary>
    internal void Edit(IEnumerable<(int Index, int Length, string Value, string Old, string New)> edits, string kind)
    {
        var builder = new System.Text.StringBuilder(Text.Length + 64);
        int position = 0;
        bool replaced = false;
        foreach ((int index, int length, string value, string old, string renamed) in System.Linq.Enumerable.OrderBy(edits, edit => edit.Index))
        {
            if (index < position) continue;
            if (ReportOnly is { } reason)
            {
                Report(index, old, renamed, reason);
                continue;
            }
            Changes.Add(new MigrationChange(LineOf(index), old, renamed, kind));
            builder.Append(Text, position, index - position).Append(value);
            position = index + length;
            replaced = true;
        }
        if (!replaced) return;
        builder.Append(Text, position, Text.Length - position);
        Text = builder.ToString();
    }

    /// <summary>Replaces each token that <paramref name="names"/> lists.</summary>
    internal void Replace(Regex token, IReadOnlyDictionary<string, string> names, string kind, int start = 0, int end = -1) =>
        Replace(token, match => names.TryGetValue(match.Value, out string? value) ? value : null, kind, start, end);

    /// <summary>Records a name that stays as it is, once per file, text and reason.</summary>
    internal void Report(int index, string text, string? suggestion, string reason)
    {
        int line = LineOf(index);
        foreach (MigrationReported existing in Reported)
        {
            if (existing.Text == text && existing.Reason == reason) return;
        }
        Reported.Add(new MigrationReported(Path, line, text, suggestion, reason));
    }

    /// <summary>Runs <paramref name="action"/> with every replacement reported for <paramref name="reason"/>.</summary>
    internal void ReportOnlyWhile(string? reason, Action action)
    {
        string? previous = ReportOnly;
        ReportOnly = reason ?? previous;
        try
        {
            action();
        }
        finally
        {
            ReportOnly = previous;
        }
    }
}

/// <summary>
/// The spans of comments and string literals in C-like source (C#, TypeScript, JavaScript, Svelte and Vue scripts),
/// close enough for telling a name in code from one in prose or text. It is used only to decide what to report.
/// </summary>
internal static class SourceSpans
{
    internal static bool[] CommentsAndStrings(string text, bool xml = false, bool strings = true)
    {
        var inside = new bool[text.Length];
        if (xml)
        {
            int at = 0;
            while ((at = text.IndexOf("<!--", at, StringComparison.Ordinal)) >= 0)
            {
                int close = text.IndexOf("-->", at + 4, StringComparison.Ordinal);
                int stop = close < 0 ? text.Length : close + 3;
                Array.Fill(inside, true, at, stop - at);
                at = stop;
            }
            return inside;
        }
        int index = 0;
        while (index < text.Length)
        {
            char c = text[index];
            int stop = index + 1;
            if (c == '/' && index + 1 < text.Length && text[index + 1] == '/')
            {
                stop = text.IndexOf('\n', index);
                if (stop < 0) stop = text.Length;
            }
            else if (c == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                int close = text.IndexOf("*/", index + 2, StringComparison.Ordinal);
                stop = close < 0 ? text.Length : close + 2;
            }
            else if (c is '"' or '\'' or '`')
            {
                stop = index + 1;
                while (stop < text.Length && text[stop] != c && (c == '`' || text[stop] != '\n'))
                {
                    if (text[stop] == '\\') stop++;
                    stop++;
                }
                stop = Math.Min(stop + 1, text.Length);
                if (!strings)
                {
                    index = stop;
                    continue;
                }
            }
            else
            {
                index++;
                continue;
            }
            Array.Fill(inside, true, index, stop - index);
            index = stop;
        }
        return inside;
    }
}
