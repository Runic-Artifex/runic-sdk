namespace RunicArtifex.Application.Views;

/// <summary>
/// Reports generated Bridges that were built against another Runic Artifex release than the running
/// <c>RunicArtifex.Application.Views</c> (<c>RAXBRIDGE038</c>). Rebuild <see cref="AssemblyName"/> against this release.
/// </summary>
/// <remarks>
/// The generated <c>AddRaxBridges()</c> throws it before it registers a Bridge, when the library's generated-code
/// contract differs from this runtime's. A library generated before 0.19 has no such check, so the host throws it when
/// its first Window or View attaches the Bridge, with the <see cref="TypeLoadException"/> or
/// <see cref="MissingMemberException"/> of the stale Bridge as the inner exception.
/// </remarks>
public sealed class RaxBridgeContractException : InvalidOperationException
{
    /// <summary>The diagnostic ID in the message, <c>RAXBRIDGE038</c>.</summary>
    public const string DiagnosticId = "RAXBRIDGE038";

    private RaxBridgeContractException(string message, string assemblyName, Exception? innerException)
        : base(message, innerException)
    {
        AssemblyName = assemblyName;
    }

    /// <summary>Gets the simple name of the assembly whose generated Bridges must be rebuilt.</summary>
    public string AssemblyName { get; }

    // The Runic Artifex release of the running RunicArtifex.Application.Views, such as 0.25.0.
    internal static string RuntimeVersion => RaxReleaseLinks.Tag.TrimStart('v');

    internal static RaxBridgeContractException ForContract(string assemblyName, int contractVersion)
    {
        var newer = contractVersion > BridgeGeneratedCode.ContractVersion;
        var message = $"{DiagnosticId}: the generated Runic Artifex Bridges in {assemblyName} were built against "
            + (newer ? "a newer" : "an older") + $" Runic Artifex release (generated-code contract {contractVersion}; "
            + $"RunicArtifex.Application.Views {RuntimeVersion} runs contract {BridgeGeneratedCode.ContractVersion}). "
            + $"Rebuild this library against Runic Artifex {RuntimeVersion}"
            + (newer ? ", or update the application's Runic Artifex packages to the release the library uses." : ".");
        return new(WithHelpLink(message), assemblyName, null);
    }

    internal static RaxBridgeContractException ForStaleBridge(string assemblyName, string viewModel, Exception error)
    {
        var message = $"{DiagnosticId}: the generated Runic Artifex Bridge for {viewModel} in {assemblyName} was built against "
            + $"another Runic Artifex release and cannot load on RunicArtifex.Application.Views {RuntimeVersion} ({error.GetType().Name}: "
            + $"{error.Message}). Rebuild this library against Runic Artifex {RuntimeVersion}.";
        return new(WithHelpLink(message), assemblyName, error);
    }

    private static string WithHelpLink(string message) => $"{message} See {RaxReleaseLinks.Diagnostic(DiagnosticId)}";
}
