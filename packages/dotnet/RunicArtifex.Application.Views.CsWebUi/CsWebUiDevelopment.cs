namespace RunicArtifex.Desktop.Internal;

// The one rule of Runic Artifex Desktop's WebContentRules that the linked WebUiRemoteDebugging needs (sdk#1221): Development is
// DOTNET_ENVIRONMENT, else ASPNETCORE_ENVIRONMENT, as for Bridge failure detail.
internal static class WebContentRules
{
    internal static bool IsDevelopment(Func<string, string?> read) =>
        RunicArtifex.Application.Views.BridgeFailureDetails.IsDevelopment(read);
}
