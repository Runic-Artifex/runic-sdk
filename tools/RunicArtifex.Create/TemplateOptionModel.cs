using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RunicArtifex.Create;

internal sealed record TemplateChoice(string Value, string DisplayName, string Description);

internal sealed record TemplateOption(
    string Symbol,
    string LongName,
    string DisplayName,
    string Description,
    string DefaultValue,
    IReadOnlyList<TemplateChoice> Choices)
{
    public string Flag => "--" + LongName;

    public TemplateChoice Default => Find(DefaultValue)
        ?? throw new InvalidDataException($"The {Symbol} default '{DefaultValue}' is not one of its choices.");

    public TemplateChoice? Find(string value) =>
        Choices.FirstOrDefault(choice => string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A Boolean template parameter that the creator and dotnet new pass as a presence flag.</summary>
internal sealed record TemplateToggle(string Symbol, string LongName, string DisplayName, string Description)
{
    public string Flag => "--" + LongName;
}

/// <summary>
/// A free-text template parameter, such as <c>--application-id</c>. The creator passes a value only when one is given;
/// otherwise the template computes its default.
/// </summary>
internal sealed record TemplateText(string Symbol, string LongName, string DisplayName, string Description)
{
    public string Flag => "--" + LongName;
}

/// <summary>
/// The visible choice, Boolean and text parameters of the rax-app template, read from the
/// template's own template.json and dotnetcli.host.json. The creator, the
/// template, and the documentation picker share these declarations.
/// </summary>
internal sealed class TemplateOptionModel(
    IReadOnlyList<TemplateOption> options,
    IReadOnlyList<TemplateToggle> toggles,
    IReadOnlyList<TemplateText>? texts = null)
{
    public const string TemplatePackage = "RunicArtifex.Application.Templates";
    public const string TemplateShortName = "rax-app";

    public IReadOnlyList<TemplateOption> Options { get; } = options;

    /// <summary>Boolean parameters that are off by default, such as <c>--tests</c>.</summary>
    public IReadOnlyList<TemplateToggle> Toggles { get; } = toggles;

    /// <summary>Text parameters, such as <c>--application-id</c>, which the creator exposes as options from this model.</summary>
    public IReadOnlyList<TemplateText> Texts { get; } = texts ?? [];

    public static TemplateOptionModel Load() =>
        Parse(ReadResource("RunicArtifex.Create.template.json"), ReadResource("RunicArtifex.Create.dotnetcli.host.json"));

    public static TemplateOptionModel Parse(string templateJson, string hostJson)
    {
        using JsonDocument template = JsonDocument.Parse(templateJson);
        using JsonDocument host = JsonDocument.Parse(hostJson);
        host.RootElement.TryGetProperty("symbolInfo", out JsonElement symbolInfo);

        var options = new List<TemplateOption>();
        var toggles = new List<TemplateToggle>();
        var texts = new List<TemplateText>();
        foreach (JsonProperty symbol in template.RootElement.GetProperty("symbols").EnumerateObject())
        {
            JsonElement value = symbol.Value;
            string? datatype = String(value, "datatype");
            if (String(value, "type") != "parameter" || datatype is not ("choice" or "bool" or "text" or "string")) continue;
            JsonElement info = symbolInfo.ValueKind == JsonValueKind.Object &&
                symbolInfo.TryGetProperty(symbol.Name, out JsonElement found) ? found : default;
            if (info.ValueKind == JsonValueKind.Object &&
                info.TryGetProperty("isHidden", out JsonElement hidden) && hidden.ValueKind == JsonValueKind.True) continue;
            string longName = (info.ValueKind == JsonValueKind.Object ? String(info, "longName") : null) ?? symbol.Name;

            if (datatype is "text" or "string")
            {
                texts.Add(new TemplateText(symbol.Name, longName,
                    String(value, "displayName") ?? symbol.Name, String(value, "description") ?? ""));
                continue;
            }

            if (datatype == "bool")
            {
                // A presence flag can only turn a parameter on.
                if (!string.Equals(String(value, "defaultValue") ?? "false", "false", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The {symbol.Name} parameter must default to false.");
                toggles.Add(new TemplateToggle(symbol.Name, longName,
                    String(value, "displayName") ?? symbol.Name, String(value, "description") ?? ""));
                continue;
            }

            TemplateChoice[] choices = value.GetProperty("choices").EnumerateArray()
                .Select(choice => new TemplateChoice(
                    String(choice, "choice") ?? throw new InvalidDataException($"A {symbol.Name} choice has no value."),
                    String(choice, "displayName") ?? String(choice, "choice")!,
                    String(choice, "description") ?? ""))
                .ToArray();
            var option = new TemplateOption(
                symbol.Name,
                longName,
                String(value, "displayName") ?? symbol.Name,
                String(value, "description") ?? "",
                String(value, "defaultValue") ?? choices[0].Value,
                choices);
            _ = option.Default;
            options.Add(option);
        }
        return new TemplateOptionModel(options, toggles, texts);
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string ReadResource(string name)
    {
        using Stream stream = typeof(TemplateOptionModel).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The creator is missing its {name} resource.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
