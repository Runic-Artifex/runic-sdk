using System.Threading;
using Microsoft.Extensions.Logging;

namespace RunicArtifex.Application.Views;

// The old-name guard of an application's environment (D079.25: for one minor). A host that starts reports each variable
// of a former name that is set while its new name is not, once per process: as an error-level entry (event 1240, the
// application's logging, or Trace without it) and on standard error, where `rax dev` and an IDE's console show it. The
// application keeps running: a leftover variable in a user's shell should not stop it from starting. The names are
// RenamedEnvironmentVariables, which the build's guard (RAXBRIDGE086) and the tool use too.
internal static class RenamedEnvironmentReport
{
    private static int s_reported;

    /// <summary>Reports the former names that are set, the first time a host of this process starts.</summary>
    internal static void ReportOnce(ILoggerFactory? loggerFactory)
    {
        var found = RenamedEnvironmentVariables.FindSet(Environment.GetEnvironmentVariable);
        if (found.Length == 0 || Interlocked.Exchange(ref s_reported, 1) != 0) return;
        Report(found, loggerFactory?.CreateLogger(RaxViewsTelemetry.LogCategory) ?? TraceFallbackLogger.Instance, Console.Error);
    }

    /// <summary>Lets the next host start report again; for tests, which start many hosts in one process.</summary>
    internal static void ResetForTests() => Interlocked.Exchange(ref s_reported, 0);

    /// <summary>Logs and writes each of <paramref name="found"/>, names only, never values.</summary>
    internal static void Report((string Old, string New)[] found, ILogger logger, TextWriter error)
    {
        foreach (var (old, renamed) in found)
        {
            ViewsLog.RenamedEnvironmentVariableSet(logger, old, renamed, RenamedEnvironmentVariables.DiagnosticId);
            try
            {
                error.WriteLine($"error {RenamedEnvironmentVariables.DiagnosticId}: The environment variable {old} is set, but 0.25 " +
                    $"renamed it to {renamed}, and the former name no longer applies; the application runs without it. Set " +
                    $"{renamed} instead and remove {old} from the environment.");
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                // Standard error is gone; the log entry above stands.
            }
        }
        try { error.Flush(); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException) { }
    }
}
