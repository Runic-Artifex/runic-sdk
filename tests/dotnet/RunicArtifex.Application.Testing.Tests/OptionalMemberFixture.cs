using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

// Values the page only sends (#312): nullable members and parameters with a
// default are optional in TypeScript, and .NET fills them in when they are missing.
public enum OptionalScope { All, Home, System }

public sealed record OptionalRequest(string Kind, string? Label = null, int Retention = 3, bool? Edits = null,
    JsonElement Extra = default, OptionalScope Scope = OptionalScope.Home, double Ratio = 0.5, string Note = "none");

public sealed class OptionalSettings
{
    public string Name { get; init; } = "settings";
    public int? Limit { get; init; } = 7;
    public string? Note { get; set; }
}

// Written to the page only, so it needs no constructor for its members (#312).
public sealed class OptionalSummary(int runs)
{
    public int Runs { get; } = runs;
    public string Text => $"{Runs} runs";
}

// A JsonElement member without a value is absent from the page's object (#312).
public sealed record OptionalVersion(string Name, JsonElement Previous);

public sealed partial class OptionalMemberViewModel : ObservableObject
{
    [RaxIgnore] public OptionalRequest? LastRequest { get; private set; }
    [RaxIgnore] public OptionalSettings? LastSettings { get; private set; }

    [ObservableProperty]
    public partial OptionalSummary Summary { get; private set; } = new(0);

    public IReadOnlyList<OptionalVersion> Versions { get; } =
    [
        new("new", default),
        new("removed", JsonElement.Parse("null")),
        new("updated", JsonElement.Parse("\"1.0\"")),
    ];

    [RelayCommand]
    private void Submit(OptionalRequest request)
    {
        LastRequest = request;
        Summary = new(Summary.Runs + 1);
    }

    [RelayCommand]
    private void Configure(OptionalSettings settings) => LastSettings = settings;
}

public sealed partial class OptionalMemberWindow : RaxWindow<OptionalMemberViewModel>;
