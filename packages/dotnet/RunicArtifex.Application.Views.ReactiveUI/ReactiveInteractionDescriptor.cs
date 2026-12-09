// Shared by RunicArtifex.Application.Views.ReactiveUI and, compiled with SYSTEM_REACTIVE,
// RunicArtifex.Application.Views.ReactiveUI.Reactive.
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
#if SYSTEM_REACTIVE
using ReactiveUI.Binding.Reactive;
#else
using ReactiveUI.Binding;
#endif
using RunicArtifex.Application.Views;

using RunicArtifex.Application.Views.Generated;
#if SYSTEM_REACTIVE
using RunicArtifex.Application.Views.ReactiveUI.Reactive;

namespace RunicArtifex.Application.Views.ReactiveUI.Reactive.Generated;
#else
using RunicArtifex.Application.Views.ReactiveUI;

namespace RunicArtifex.Application.Views.ReactiveUI.Generated;
#endif

/// <summary>
/// Factory used by generated ReactiveUI bridges to expose one typed interaction
/// to a mounted browser endpoint. It deliberately registers one ReactiveUI
/// handler per Interaction object, regardless of how many views or windows
/// present that object.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ReactiveInteractionDescriptor
{
    /// <summary>Creates the descriptor for one ReactiveUI interaction of a ViewModel.</summary>
    /// <param name="name">The interaction's member name.</param>
    /// <param name="contract">The interaction contract that a browser handler must implement.</param>
    /// <param name="getInteraction">Reads the interaction from the model.</param>
    /// <param name="encodeInput">Encodes interaction input for the browser.</param>
    /// <param name="decodeOutput">Decodes the browser's answer.</param>
    /// <param name="timeout">
    /// How long the browser may take to answer: by default two minutes, at most 24 hours, or
    /// <see cref="Timeout.InfiniteTimeSpan"/> for no deadline. The Bridge generator passes the property's
    /// <see cref="RaxInteractionTimeoutAttribute"/>. When it passes, <c>Interaction.Handle</c> throws
    /// <see cref="RaxInteractionTimeoutException"/>.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is not positive or exceeds 24 hours, and is not <see cref="Timeout.InfiniteTimeSpan"/>.
    /// </exception>
    public static BridgeInteractionDescriptor Create<TInput, TOutput>(
        string name,
        string contract,
        Func<object, IInteraction<TInput, TOutput>> getInteraction,
        Func<TInput, string> encodeInput,
        Func<JsonElement, TOutput> decodeOutput,
        TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(contract);
        ArgumentNullException.ThrowIfNull(getInteraction);
        ArgumentNullException.ThrowIfNull(encodeInput);
        ArgumentNullException.ThrowIfNull(decodeOutput);
        // As RunicArtifex.Application.Views checks it (InteractionLifetime), whose internals this assembly cannot see.
        if (timeout is { } value && value != Timeout.InfiniteTimeSpan
            && (value <= TimeSpan.Zero || value > TimeSpan.FromMilliseconds(RaxInteractionTimeoutAttribute.MaximumMilliseconds)))
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout,
                "An interaction timeout must be positive and at most 24 hours, or Timeout.InfiniteTimeSpan for none.");
        return new Descriptor<TInput, TOutput>(name, contract, getInteraction, encodeInput, decodeOutput, timeout);
    }

    private sealed class Descriptor<TInput, TOutput>(string name, string contract,
        Func<object, IInteraction<TInput, TOutput>> getInteraction,
        Func<TInput, string> encodeInput, Func<JsonElement, TOutput> decodeOutput,
        TimeSpan? timeout) : BridgeInteractionDescriptor
    {
        public override IDisposable Attach(WindowContentSession session, object model, string route)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(model);
            ArgumentException.ThrowIfNullOrWhiteSpace(route);
            var interaction = getInteraction(model) ?? throw new InvalidOperationException(
                $"The interaction '{name}' resolved to null.");
            var routeLease = session.Interactions.Register(route, name, contract, encodeInput, decodeOutput,
                timeout: timeout);
            try
            {
                var handlerLease = SharedHandlers<TInput, TOutput>.Attach(interaction,
                    new Binding<TInput, TOutput>(session, route, name, contract, encodeInput, decodeOutput, timeout));
                return new CompositeLease(routeLease, handlerLease);
            }
            catch
            {
                routeLease.Dispose();
                throw;
            }
        }
    }

    private sealed record Binding<TInput, TOutput>(WindowContentSession Session, string Route, string Name,
        string Contract, Func<TInput, string> EncodeInput, Func<JsonElement, TOutput> DecodeOutput, TimeSpan? Timeout);

    private static class SharedHandlers<TInput, TOutput>
    {
        private static readonly ConditionalWeakTable<IInteraction<TInput, TOutput>, Handler> Handlers = new();

        public static IDisposable Attach(IInteraction<TInput, TOutput> interaction,
            Binding<TInput, TOutput> binding) =>
            Handlers.GetValue(interaction, static key => new Handler(key)).Attach(binding);

        private sealed class Handler(IInteraction<TInput, TOutput> interaction)
        {
            private readonly object _gate = new();
            private readonly List<Binding<TInput, TOutput>> _bindings = [];
            private IDisposable? _registration;

            public IDisposable Attach(Binding<TInput, TOutput> binding)
            {
                lock (_gate)
                {
                    var conflicting = _bindings.FirstOrDefault(existing => ReferenceEquals(existing.Session, binding.Session)
                        && string.Equals(existing.Route, binding.Route, StringComparison.Ordinal)
                        && (!string.Equals(existing.Name, binding.Name, StringComparison.Ordinal)
                            || !string.Equals(existing.Contract, binding.Contract, StringComparison.Ordinal)));
                    if (conflicting is not null)
                        throw new InvalidOperationException("The same ReactiveUI Interaction instance cannot be exposed by multiple generated interaction members on one bridge route.");
                    if (_registration is null)
                        _registration = interaction.RegisterHandler(HandleAsync);
                    _bindings.Add(binding);
                }
                return new HandlerLease(this, binding);
            }

            private async Task HandleAsync(IInteractionContext<TInput, TOutput> context)
            {
                var invocation = RaxInteractionInvocation.Current;
                if (invocation is null) return;
                // Only routes of the invoking window. The window's router selects among all of them: a command's own
                // page, preferring its own route, or in the window scope (a close decision, a menu-bar command,
                // EnterWindow) the window's one presentation that handles the interaction on any of its routes.
                Binding<TInput, TOutput>[] bindings;
                lock (_gate) bindings = [.. _bindings.Where(candidate => ReferenceEquals(candidate.Session, invocation.Session))];
                foreach (var group in bindings.GroupBy(candidate => (candidate.Name, candidate.Contract)))
                {
                    var binding = group.First();
                    var request = binding.Session.Interactions.TryRequest(group.Select(member => member.Route).ToArray(),
                        binding.Name, binding.Contract, context.Input, binding.EncodeInput, binding.DecodeOutput, binding.Timeout,
                        CancellationToken.None);
                    if (request is null) continue;
                    context.SetOutput(await request.ConfigureAwait(false));
                    return;
                }
            }

            private void Remove(Binding<TInput, TOutput> binding)
            {
                lock (_gate)
                {
                    _bindings.Remove(binding);
                    if (_bindings.Count != 0 || _registration is null) return;
                    _registration.Dispose();
                    _registration = null;
                }
            }

            private sealed class HandlerLease(Handler owner, Binding<TInput, TOutput> binding) : IDisposable
            {
                private Handler? _owner = owner;
                public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Remove(binding);
            }
        }
    }

    private sealed class CompositeLease(IDisposable first, IDisposable second) : IDisposable
    {
        private IDisposable? _first = first;
        private IDisposable? _second = second;
        public void Dispose()
        {
            var second = Interlocked.Exchange(ref _second, null);
            var first = Interlocked.Exchange(ref _first, null);
            try { second?.Dispose(); }
            finally { first?.Dispose(); }
        }
    }
}
