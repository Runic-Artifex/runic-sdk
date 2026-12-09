using RunicArtifex.Platform;

namespace RunicArtifex.Application.Testing;

/// <summary>One message box the application showed and how it was answered.</summary>
/// <param name="MessageBox">The box as the application passed it.</param>
/// <param name="Outcome">How it ended.</param>
/// <param name="Answer">The button chosen, or <see langword="null"/>.</param>
/// <param name="Scripted">Whether a scripted answer ended it; <see langword="false"/> when the queue was empty.</param>
public sealed record RaxMessageBoxCall(DesktopMessageBox MessageBox, RaxTestOutcome Outcome, DesktopMessageBoxButton? Answer, bool Scripted);

/// <summary>
/// Scripted <see cref="IDesktopMessageBoxes"/> for tests: each box takes the next queued answer and is recorded.
/// </summary>
/// <remarks>
/// <para>
/// Queue the button the user chooses, by its id, with <see cref="EnqueueAnswer"/> before the action that shows the box.
/// A box shown with an empty queue is answered as the user pressing Esc would: with its
/// <see cref="DesktopMessageBoxButtonRole.Cancel"/> button, or <see langword="null"/> when it has none. A scripted id
/// the box does not have throws <see cref="InvalidOperationException"/> from <see cref="ShowAsync"/>.
/// </para>
/// <para>
/// Boxes are checked with the rules of the real ones. When the test window closes, they report
/// <see cref="PlatformUnavailableReason.OwnerClosed"/>. The type is safe to use from any thread.
/// </para>
/// </remarks>
public sealed class RaxTestMessageBoxes : IDesktopMessageBoxes
{
    private static readonly IDesktopMessageBoxes s_checks = DesktopMessageBoxes.Unavailable(PlatformUnavailableReason.OwnerUnavailable);
    private readonly object _gate = new();
    private readonly Queue<Answer> _answers = new();
    private readonly List<RaxMessageBoxCall> _calls = [];
    private readonly RaxTestPlatform _platform;

    internal RaxTestMessageBoxes(RaxTestPlatform platform) => _platform = platform;

    /// <summary>The boxes shown so far, oldest first.</summary>
    public IReadOnlyList<RaxMessageBoxCall> Calls
    {
        get { lock (_gate) return [.. _calls]; }
    }

    /// <summary>The number of answers still queued.</summary>
    public int Pending
    {
        get { lock (_gate) return _answers.Count; }
    }

    /// <summary>Queues the button the user chooses in the next box.</summary>
    /// <param name="buttonId">The <see cref="DesktopMessageBoxButton.Id"/>, or <see langword="null"/> for a box closed without a button.</param>
    public void EnqueueAnswer(string? buttonId) => Enqueue(new Answer(RaxTestOutcome.Selected, buttonId, null, null));

    /// <summary>Queues unavailability for the next box.</summary>
    /// <param name="reason">The reason it reports.</param>
    public void EnqueueUnavailable(PlatformUnavailableReason reason)
    {
        if (!Enum.IsDefined(reason)) throw new ArgumentOutOfRangeException(nameof(reason));
        Enqueue(new Answer(RaxTestOutcome.Unavailable, null, reason, null));
    }

    /// <summary>Queues a failure for the next box.</summary>
    /// <param name="code">The failure it reports.</param>
    public void EnqueueFailed(PlatformFailureCode code)
    {
        if (code == PlatformFailureCode.Unknown) throw new ArgumentOutOfRangeException(nameof(code), "Runic Artifex never reports Unknown.");
        Enqueue(new Answer(RaxTestOutcome.Failed, null, null, code));
    }

    /// <inheritdoc />
    public async ValueTask<PlatformResult<DesktopMessageBoxButton?>> ShowAsync(DesktopMessageBox messageBox, CancellationToken cancellationToken = default)
    {
        // The rules and the cancellation check of the real boxes.
        await s_checks.ShowAsync(messageBox, cancellationToken).ConfigureAwait(false);
        if (_platform.IsClosed)
            return Record(messageBox, RaxTestOutcome.Unavailable, null, false,
                new PlatformResult<DesktopMessageBoxButton?>.Unavailable(PlatformUnavailableReason.OwnerClosed));
        _platform.Pump();
        bool scripted;
        Answer? answer;
        lock (_gate) scripted = _answers.TryDequeue(out answer);
        var buttons = messageBox.Buttons.IsDefault ? [] : messageBox.Buttons;
        switch (answer)
        {
            case null:
                var cancel = buttons.FirstOrDefault(static button => button.Role == DesktopMessageBoxButtonRole.Cancel);
                return Record(messageBox, RaxTestOutcome.Dismissed, cancel, false, new PlatformResult<DesktopMessageBoxButton?>.Success(cancel));
            case { Outcome: RaxTestOutcome.Unavailable, Reason: { } reason }:
                return Record(messageBox, RaxTestOutcome.Unavailable, null, scripted, new PlatformResult<DesktopMessageBoxButton?>.Unavailable(reason));
            case { Outcome: RaxTestOutcome.Failed, Code: { } code }:
                return Record(messageBox, RaxTestOutcome.Failed, null, scripted, new PlatformResult<DesktopMessageBoxButton?>.Failed(code));
            case { ButtonId: null }:
                return Record(messageBox, RaxTestOutcome.Dismissed, null, scripted, new PlatformResult<DesktopMessageBoxButton?>.Success(null));
            default:
                var chosen = buttons.FirstOrDefault(button => button.Id == answer.ButtonId)
                    ?? throw new InvalidOperationException(
                        $"The scripted answer '{answer.ButtonId}' is not a button of the message box '{messageBox.Message}', whose buttons are " +
                        $"{(buttons.IsEmpty ? "none" : string.Join(", ", buttons.Select(static button => $"'{button.Id}'")))}.");
                return Record(messageBox, RaxTestOutcome.Selected, chosen, scripted, new PlatformResult<DesktopMessageBoxButton?>.Success(chosen));
        }
    }

    internal void EnqueueScripted(string operation, IReadOnlyDictionary<string, string?> values)
    {
        switch (operation)
        {
            case "answer": EnqueueAnswer(values.GetValueOrDefault("button")); break;
            case "unavailable": EnqueueUnavailable(Enum.Parse<PlatformUnavailableReason>(RaxTestFileDialogs.Required(values, "reason"))); break;
            case "failed": EnqueueFailed(Enum.Parse<PlatformFailureCode>(RaxTestFileDialogs.Required(values, "code"))); break;
            default: throw new InvalidOperationException($"Unknown scripted message box operation '{operation}'.");
        }
    }

    private void Enqueue(Answer answer)
    {
        lock (_gate) _answers.Enqueue(answer);
    }

    private PlatformResult<DesktopMessageBoxButton?> Record(DesktopMessageBox box, RaxTestOutcome outcome, DesktopMessageBoxButton? answer,
        bool scripted, PlatformResult<DesktopMessageBoxButton?> result)
    {
        lock (_gate) _calls.Add(new RaxMessageBoxCall(box, outcome, answer, scripted));
        _platform.Record("messageBoxes", "show", [
            ("message", box.Message), ("title", box.Title), ("detail", box.Detail), ("kind", box.Kind.ToString()),
            ("outcome", outcome.ToString()), ("button", answer?.Id),
        ]);
        return result;
    }

    private sealed record Answer(RaxTestOutcome Outcome, string? ButtonId, PlatformUnavailableReason? Reason, PlatformFailureCode? Code);
}
