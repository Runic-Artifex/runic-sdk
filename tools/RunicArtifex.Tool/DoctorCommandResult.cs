using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Application.Tool;

/// <summary>
/// The <c>rax.application.tool.doctor/1</c> payload. README.md documents its
/// JSON schema; keep both in sync.
/// </summary>
internal sealed record DoctorCommandResult(
    [property: JsonPropertyName("project")] string Project,
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("target")] string? Target,
    [property: JsonPropertyName("healthy")] bool Healthy,
    [property: JsonPropertyName("summary")] DoctorSummary Summary,
    [property: JsonPropertyName("checks")] IReadOnlyList<DoctorCheckResult> Checks)
{
    internal const string PayloadType = "rax.application.tool.doctor/1";
    // RAXCLI8000-8999 is the application range of the rax.commandline/1 protocol.
    internal const string FailedCheckDiagnosticCode = "RAXCLI8101";
    internal const string WarningCheckDiagnosticCode = "RAXCLI8102";

    /// <summary>
    /// Every referenced Views host, each checked by doctor. Added after the first release of the payload, so it
    /// follows <c>checks</c>; <c>host</c> keeps naming the one host the --rid checks follow.
    /// </summary>
    [JsonPropertyName("hosts")]
    public IReadOnlyList<string> Hosts { get; init; } = [];

    [JsonIgnore]
    internal string HumanOutput { get; init; } = string.Empty;

    public override string ToString() => HumanOutput;

    internal static DoctorCommandResult Create(
        DoctorProjectConfiguration project,
        DoctorReport report,
        string humanOutput,
        DoctorTargetRid? target = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(report);
        return new DoctorCommandResult(
            project.ProjectPath,
            HostName(project.Host),
            target?.Value,
            report.IsHealthy,
            new DoctorSummary(report.Passed, report.Warnings, report.Failed) { Skipped = report.Skipped },
            [.. report.Checks.Select(static check => new DoctorCheckResult(
                check.Name, StatusName(check.Status), check.Message, check.Remediation, CheckHelpUri(check.Name)))])
        {
            Hosts = [.. project.Hosts.Select(HostName)],
            HumanOutput = humanOutput,
        };
    }

    /// <summary>
    /// The documentation of a doctor check: its heading in the RunicArtifex.Tool README's "Doctor checks" section at this
    /// release, whose anchor is the check's identifier.
    /// </summary>
    internal static string CheckHelpUri(string id) => RaxReleaseLinks.SourceUrl + "tools/RunicArtifex.Tool/README.md#" + id;

    /// <summary>
    /// Mirrors failing and warning checks as envelope diagnostics. Checks at or
    /// above <paramref name="errorAt"/> are errors; the rest are warnings, as a
    /// successful envelope cannot hold errors. The envelope redacts the message
    /// and arguments of a diagnostic whose text contains a path, so the check id
    /// is also carried in the never-redacted message key.
    /// </summary>
    internal static IReadOnlyList<CommandDiagnostic> CreateDiagnostics(
        DoctorReport report,
        CommandPath path,
        DoctorStatus? errorAt = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        const int maximumDiagnostics = 32;
        return
        [
            .. report.Checks
                .Where(static check => check.Status >= DoctorStatus.Warning)
                .OrderBy(static check => check.Status == DoctorStatus.Failure ? 0 : 1)
                .Take(maximumDiagnostics)
                .Select(check => new CommandDiagnostic(
                    check.Status == DoctorStatus.Failure ? FailedCheckDiagnosticCode : WarningCheckDiagnosticCode,
                    check.Status == DoctorStatus.Failure ? "doctor-check-failed" : "doctor-check-warning",
                    check.Message,
                    CommandDiagnosticPhase.Execution,
                    errorAt is { } threshold && check.Status >= threshold
                        ? CommandDiagnosticSeverity.Error
                        : CommandDiagnosticSeverity.Warning,
                    arguments: [check.Name],
                    path: path,
                    messageKey: $"doctor.{check.Name}.{(check.Status == DoctorStatus.Failure ? "failed" : "warning")}")),
        ];
    }

    internal static string StatusName(DoctorStatus status) =>
        status switch
        {
            DoctorStatus.Skipped => "skip",
            DoctorStatus.Pass => "pass",
            DoctorStatus.Warning => "warn",
            DoctorStatus.Failure => "fail",
            _ => throw new InvalidOperationException($"Unknown doctor status '{status}'."),
        };

    internal static string HostName(RaxViewsHost host) =>
        host switch
        {
            RaxViewsHost.CsWebUi => "cswebui",
            RaxViewsHost.Desktop => "desktop",
            RaxViewsHost.Wpf => "wpf",
            _ => "unknown",
        };
}

// Explicit names: the command codec does not apply context-level naming options.
/// <summary>The status at which doctor fails.</summary>
internal enum DoctorFailOn
{
    Never,
    Fail,
    Warn,
}

internal static class DoctorOutcome
{
    internal const string FaultCode = "RAXTOOL1009";
    private const string PayloadTypeName = DoctorCommandResult.PayloadType;

    /// <summary>
    /// Empty selects the default, which fails on failing checks in both output
    /// modes so that CI reading only the exit code sees them. A failed
    /// rax.commandline/1 envelope carries the payload in <c>fault.data</c>;
    /// <c>--fail-on never</c> reports every completed inspection as a successful payload.
    /// </summary>
    internal static DoctorFailOn ParseFailOn(string value) =>
        value switch
        {
            "" or null => DoctorFailOn.Fail,
            "never" => DoctorFailOn.Never,
            "fail" => DoctorFailOn.Fail,
            "warn" => DoctorFailOn.Warn,
            _ => throw new DevUsageException("RAXTOOL1010", "--fail-on must be never, fail or warn."),
        };

    internal static CommandOutcome<DoctorCommandResult> Create(
        DoctorRun run,
        CommandOutputMode mode,
        DoctorFailOn failOn,
        CommandPath path,
        string report,
        string? boundedHumanOutput)
    {
        ArgumentNullException.ThrowIfNull(run);
        bool json = mode == CommandOutputMode.Json;
        DoctorStatus? threshold = failOn switch
        {
            DoctorFailOn.Fail => DoctorStatus.Failure,
            DoctorFailOn.Warn => DoctorStatus.Warning,
            _ => null,
        };
        bool failed = threshold is { } limit && run.Report.Checks.Any(check => check.Status >= limit);
        DoctorCommandResult result = DoctorCommandResult.Create(run.Project, run.Report, report, run.Target);
        if (!failed)
        {
            return json
                ? CommandOutcome.Success(result, DoctorCommandResult.CreateDiagnostics(run.Report, path))
                : CommandOutcome.Success(result);
        }

        const int maximumDetails = 32;
        var details = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DoctorCheck check in run.Report.Checks
            .Where(static check => check.Status >= DoctorStatus.Warning)
            .OrderByDescending(static check => check.Status))
        {
            if (details.Count == maximumDetails) break;
            details.TryAdd(check.Name, DoctorCommandResult.StatusName(check.Status));
        }
        // A failed envelope has no payload, so the checks travel in fault.data and JSON readers need no second run.
        return CommandOutcome.Failure<DoctorCommandResult>(
            CommandExitCategory.CommandFailure,
            new CommandFault(FaultCode, "Doctor checks failed.", details) { HelpUri = Program.HelpUri(FaultCode) },
            json ? DoctorCommandResult.CreateDiagnostics(run.Report, path, threshold) : [],
            json ? null : boundedHumanOutput,
            failureData: CommandFailureData.Create(PayloadTypeName, result, DoctorCommandJsonContext.Default.DoctorCommandResult));
    }
}

internal sealed record DoctorSummary(
    [property: JsonPropertyName("passed")] int Passed,
    [property: JsonPropertyName("warnings")] int Warnings,
    [property: JsonPropertyName("failed")] int Failed)
{
    /// <summary>The checks that do not apply (status skip), such as the JavaScript checks with a prebuilt frontend. Added in 0.24.</summary>
    [JsonPropertyName("skipped")]
    public int Skipped { get; init; }
}

internal sealed record DoctorCheckResult(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("remediation")] string? Remediation,
    // Added in 0.20: the check's section of the RunicArtifex.Tool README at this release.
    [property: JsonPropertyName("helpUri")] string HelpUri);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DoctorCommandResult))]
internal sealed partial class DoctorCommandJsonContext : JsonSerializerContext;
