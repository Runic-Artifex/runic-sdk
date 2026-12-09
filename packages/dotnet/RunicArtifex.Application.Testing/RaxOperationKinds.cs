namespace RunicArtifex.Application.Testing;

/// <summary>
/// The status of an operation (<see cref="RaxOperationStatus.Kind"/>). The set is open: a minor release may add
/// statuses, so code that switches over it handles an unknown value, for example with a default arm.
/// </summary>
public enum RaxOperationStatusKind
{
    /// <summary>The window does not know the request (wire <c>unknown</c>).</summary>
    Unknown,
    /// <summary>The operation is running (wire <c>running</c>).</summary>
    Running,
    /// <summary>The operation completed; <see cref="RaxOperationStatus.Result"/> carries its result, if any (wire <c>succeeded</c>).</summary>
    Succeeded,
    /// <summary>The operation threw; <see cref="RaxOperationStatus.ErrorMessage"/> says why (wire <c>failed</c>).</summary>
    Failed,
    /// <summary>
    /// The operation ended with its declared failure (<c>[RaxFailure]</c>);
    /// <see cref="RaxOperationStatus.Failure"/> carries it (wire <c>domain-failed</c>).
    /// </summary>
    DomainFailed,
    /// <summary>The operation was cancelled (wire <c>cancelled</c>).</summary>
    Cancelled,
    /// <summary>The window no longer retains the operation's outcome (wire <c>expired</c>).</summary>
    Expired,
}

/// <summary>
/// How a <c>Start{Command}</c> route answered (<see cref="RaxTestOperation.Admission"/>). The set is open: a
/// minor release may add answers, so code that switches over it handles an unknown value.
/// </summary>
public enum RaxOperationAdmissionKind
{
    /// <summary>The operation started (wire <c>accepted</c>).</summary>
    Accepted,
    /// <summary>An operation with this request id and input already started; this is the same operation (wire <c>duplicate</c>).</summary>
    Duplicate,
    /// <summary>The request id belonged to an operation whose outcome is no longer retained (wire <c>expired</c>).</summary>
    Expired,
    /// <summary>
    /// The operation was not started, for example because the command cannot execute or its input is invalid;
    /// <see cref="RaxTestOperation.Reason"/> says why (wire <c>rejected</c>).
    /// </summary>
    Rejected,
    /// <summary>Starting the operation threw (wire <c>failed</c>).</summary>
    Failed,
    /// <summary>Starting the operation was cancelled (wire <c>cancelled</c>).</summary>
    Cancelled,
}

/// <summary>
/// How a checked field write ended (<see cref="RaxFieldWriteReceipt{TModel}.Kind"/>). The set is open: a minor
/// release may add outcomes, so code that switches over it handles an unknown value.
/// </summary>
public enum RaxFieldWriteReceiptKind
{
    /// <summary>The value was written (wire <c>applied</c>).</summary>
    Applied,
    /// <summary>The value was written, but its validation did not complete (wire <c>committed-with-error</c>).</summary>
    CommittedWithError,
    /// <summary>The baseline no longer matched; <see cref="RaxFieldWriteReceipt{TModel}.Value"/> is the current value (wire <c>conflict</c>).</summary>
    Conflict,
    /// <summary>The write was refused (wire <c>rejected</c>).</summary>
    Rejected,
    /// <summary>The route replied with an error instead of a receipt, for example after the window closed.</summary>
    Failed,
}

/// <summary>
/// How .NET answered a cancellation request (<see cref="RaxTestOperation.Cancel"/>). The set is open: a minor
/// release may add answers, so code that switches over it handles an unknown value.
/// </summary>
public enum RaxOperationCancelKind
{
    /// <summary>The running operation was asked to stop (wire <c>cancellation-requested</c>).</summary>
    CancellationRequested,
    /// <summary>The operation had already ended (wire <c>not-running</c>).</summary>
    NotRunning,
    /// <summary>The window does not know the request (wire <c>unknown</c>).</summary>
    Unknown,
    /// <summary>The window no longer retains the operation (wire <c>expired</c>).</summary>
    Expired,
}

// Wire tokens of the kinds above. RunicArtifex.Application.Testing references RunicArtifex.Application.Views at
// its exact version, so a token missing here is a protocol bug and fails loudly.
internal static class RaxOperationWire
{
    internal static RaxOperationStatusKind Status(string? token) => token switch
    {
        "unknown" => RaxOperationStatusKind.Unknown,
        "running" => RaxOperationStatusKind.Running,
        "succeeded" => RaxOperationStatusKind.Succeeded,
        "failed" => RaxOperationStatusKind.Failed,
        "domain-failed" => RaxOperationStatusKind.DomainFailed,
        "cancelled" => RaxOperationStatusKind.Cancelled,
        "expired" => RaxOperationStatusKind.Expired,
        _ => throw Unrecognized("operation status", token),
    };

    internal static RaxOperationAdmissionKind Admission(string? token) => token switch
    {
        "accepted" => RaxOperationAdmissionKind.Accepted,
        "duplicate" => RaxOperationAdmissionKind.Duplicate,
        "expired" => RaxOperationAdmissionKind.Expired,
        "rejected" => RaxOperationAdmissionKind.Rejected,
        "failed" => RaxOperationAdmissionKind.Failed,
        "cancelled" => RaxOperationAdmissionKind.Cancelled,
        // The route or window was released before the start was admitted.
        "released" => RaxOperationAdmissionKind.Rejected,
        _ => throw Unrecognized("operation admission", token),
    };

    internal static RaxFieldWriteReceiptKind Receipt(string? token) => token switch
    {
        "applied" => RaxFieldWriteReceiptKind.Applied,
        "committed-with-error" => RaxFieldWriteReceiptKind.CommittedWithError,
        "conflict" => RaxFieldWriteReceiptKind.Conflict,
        "rejected" => RaxFieldWriteReceiptKind.Rejected,
        _ => throw Unrecognized("field write receipt", token),
    };

    internal static RaxOperationCancelKind Cancel(string? token) => token switch
    {
        "cancellation-requested" => RaxOperationCancelKind.CancellationRequested,
        "not-running" => RaxOperationCancelKind.NotRunning,
        "unknown" => RaxOperationCancelKind.Unknown,
        "expired" => RaxOperationCancelKind.Expired,
        _ => throw Unrecognized("cancellation reply", token),
    };

    private static InvalidOperationException Unrecognized(string what, string? token) =>
        new($"The {what} '{token}' is not one RunicArtifex.Application.Testing knows; use the RunicArtifex.Application.Views version it was built with.");
}
