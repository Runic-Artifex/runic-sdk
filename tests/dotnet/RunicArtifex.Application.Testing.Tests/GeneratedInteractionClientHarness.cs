using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

/// <summary>Runs lifecycle checks against the generated Interaction browser client.</summary>
// One at a time: these cases share the generated-client process lock under obj/ (GeneratedHarnessProcess).
[NotInParallel("GeneratedHarnessProcess")]
internal sealed class GeneratedInteractionClientHarness
{
    [Test]
    public async Task GeneratedInteractionClientPassesItsLifecycleHarnessAsync()
    {
        var root = FindWorkspaceRoot();
        var script = Path.Combine(root, "tests", "dotnet", "RunicArtifex.Application.Testing.Tests",
            "GeneratedInteractionClientHarness.ts");
        var generated = Path.Combine(root, "tests", "dotnet", "RunicArtifex.Application.Testing.Tests", "obj",
            "bridge-frontend", "generated");
        await GeneratedHarnessProcess.RunAsync("bun", [script, generated], root).ConfigureAwait(false);
    }

    private static string FindWorkspaceRoot()
    {
        for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "RunicArtifexSdk.Core.slnx"))) return directory.FullName;
        throw new InvalidOperationException("Could not locate the Runic SDK workspace root.");
    }
}
