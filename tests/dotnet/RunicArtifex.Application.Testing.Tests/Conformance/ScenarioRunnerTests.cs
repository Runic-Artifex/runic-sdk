using System.Text;
using System.Text.Json.Nodes;
using RunicArtifex.Application.Views;
using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests.Conformance;

// The runner's own rules (specs/application/conformance/README.md, "Comparing messages" and "Steps"), which the P3
// scenarios do not reach yet: revisions by order, frame changes per field, ids, generators, held delivery and
// unordered groups.
public sealed class ScenarioRunnerTests
{
    private static readonly Dictionary<string, ScenarioId> Ids = new(StringComparer.Ordinal)
    {
        ["session"] = new("session", "wire", "s-1"),
        ["contract"] = new("contract", "provided", null),
    };

    [Test]
    public void RevisionsAreComparedByOrder()
    {
        var messages = new ScenarioMessages(Ids);
        messages.Match(Parse("""{"baseRevision":0,"revision":1}"""), Parse("""{"baseRevision":10,"revision":12}"""));
        messages.Match(Parse("""{"revision":1}"""), Parse("""{"revision":12}"""));
        messages.Match(Parse("""{"revision":5}"""), Parse("""{"revision":13}"""));
        Require(Fails(() => messages.Match(Parse("""{"revision":1}"""), Parse("""{"revision":13}"""))), "A revision mapped twice.");
        Require(Fails(() => messages.Match(Parse("""{"revision":3}"""), Parse("""{"revision":14}"""))), "A revision out of order matched.");
        Require(Fails(() => messages.Match(Parse("""{"count":1}"""), Parse("""{"count":12}"""))), "A number that is not a revision was mapped.");
    }

    [Test]
    public void FrameChangesAreComparedPerField()
    {
        var messages = new ScenarioMessages(Ids);
        var expected = Parse("""{"kind":"frame","changes":[{"field":"a","n":1},{"field":"b","n":1},{"field":"a","n":2}]}""");
        messages.Match(expected, Parse("""{"kind":"frame","changes":[{"field":"b","n":1},{"field":"a","n":1},{"field":"a","n":2}]}"""));
        Require(Fails(() => messages.Match(expected, Parse("""{"kind":"frame","changes":[{"field":"a","n":2},{"field":"b","n":1},{"field":"a","n":1}]}"""))),
            "Changes of one field matched out of order.");
        Require(Fails(() => messages.Match(expected, Parse("""{"kind":"frame","changes":[{"field":"a","n":1},{"field":"a","n":2}]}"""))),
            "A missing field matched.");
        // Outside a frame, an array named changes keeps its order.
        Require(Fails(() => messages.Match(Parse("""{"changes":[1,2]}"""), Parse("""{"changes":[2,1]}"""))), "Another array matched out of order.");
    }

    [Test]
    public void MatchersAndIdsWriteAndMatch()
    {
        var messages = new ScenarioMessages(Ids);
        var written = Encoding.UTF8.GetString(messages.Write(Parse(
            """{"session":{"$id":"session"},"name":{"$any":"string","default":"c"},"input":{"$json":"{\"limit\":2.0}"}}""")));
        Require(written == """{"session":"s-1","name":"c","input":{"limit":2.0}}""", $"The runner wrote {written}.");
        Require(Fails(() => messages.Write(Parse("""{"contract":{"$id":"contract"}}"""))), "An unprovided id was written.");
        Require(Fails(() => messages.Write(Parse("""{"x":{"$id":"undeclared"}}"""))), "An undeclared id was written.");

        messages.Match(Parse("""{"name":{"$any":"string"},"n":1}"""), Parse("""{"name":"producer","n":1.0}"""));
        Require(Fails(() => messages.Match(Parse("""{"name":{"$any":"string"}}"""), Parse("""{"name":1}"""))), "$any matched another type.");
        Require(Fails(() => messages.Match(Parse("""{"a":1}"""), Parse("""{"a":1,"b":2}"""))), "An extra member matched.");
        Require(Fails(() => messages.Match(Parse("""{"s":{"$id":"session"}}"""), Parse("""{"s":"s-2"}"""))), "Another wire id matched.");
        // A provided id binds the first time and must match after that; then the runner writes it.
        messages.Match(Parse("""{"c":{"$id":"contract"}}"""), Parse("""{"c":"Tests.Notes:fp-1"}"""));
        Require(Fails(() => messages.Match(Parse("""{"c":{"$id":"contract"}}"""), Parse("""{"c":"other"}"""))), "A provided id changed.");
        Require(Encoding.UTF8.GetString(messages.Write(Parse("""{"c":{"$id":"contract"}}"""))) == """{"c":"Tests.Notes:fp-1"}""",
            "The bound provided id was not written.");
    }

    [Test]
    public void GeneratorsExpandToRowsAndAdds()
    {
        var expanded = ConformanceCorpus.Expand(Parse("""{"rows":[{"$rows":[1,2,8]}],"changes":[{"$adds":[3,1]}]}"""))!.ToJsonString();
        const string Expected = """
            {"rows":[{"id":1,"label":"row 1..."},{"id":2,"label":"row 2..."}],"changes":[{"field":"rows","kind":"add","index":3,"oldIndex":-1,"keys":["3"],"items":[{"id":3,"label":"row 3"}]}]}
            """;
        Require(expanded == Expected, $"The generators expanded to {expanded}.");
    }

    [Test]
    public async Task HeldPushesWaitForReleaseInOrderAsync()
    {
        using var transport = new ScenarioTransport();
        using var serving = transport.Serve(new EchoHandler());
        var first = transport.Connect("c1");
        var second = transport.Connect("c2");
        transport.Send(first, "{}"u8.ToArray(), "r1");
        transport.Hold();
        var broadcast = transport.BroadcastAsync("""{"n":1}"""u8.ToArray()).AsTask();
        var targeted = transport.SendAsync(second.Key, """{"n":2}"""u8.ToArray()).AsTask();
        // Replies are not held.
        transport.Send(first, "{}"u8.ToArray(), "r2");
        Require(!broadcast.IsCompleted && !targeted.IsCompleted, "A held push completed.");
        transport.Release();
        Require(await targeted.WaitScaledAsync(TimeSpan.FromSeconds(5)), "The held targeted push was not delivered.");
        await broadcast.WaitScaledAsync(TimeSpan.FromSeconds(5));
        var received = Drain(first);
        Require(received.SequenceEqual(["r1 {}", "r2 {}", "push {\"n\":1}"]), $"The first connection received [{string.Join(", ", received)}].");
        received = Drain(second);
        Require(received.SequenceEqual(["push {\"n\":1}", "push {\"n\":2}"]), $"The second connection received [{string.Join(", ", received)}].");
        transport.Disconnect(second);
        Require(!await transport.SendAsync(second.Key, "{}"u8.ToArray()), "A closed connection took a push.");
    }

    // The reply to r1 and the push of r2 form an unordered group: either order passes, a push the group does not
    // expect fails, and a client expectation inside the group does not end it.
    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [DisplayName("UnorderedReceivesMatchInAnyOrderAsync(replyFirst: $replyFirst, wrongPush: $wrongPush)")]
    public async Task UnorderedReceivesMatchInAnyOrderAsync(bool replyFirst, bool wrongPush)
    {
        var scenario = new ConformanceScenario("runner.unordered.v1", "runner", "scripted",
            new Dictionary<string, ScenarioId>(StringComparer.Ordinal)
            {
                ["c1"] = new("c1", "connection", null),
                ["r1"] = new("r1", "request", null),
                ["r2"] = new("r2", "request", null),
            },
            [], null, null,
            [
                Step("""{"connect":"c1"}"""),
                Step("""{"send":{"n":1},"id":"r1"}"""),
                Step("""{"send":{"n":2},"id":"r2"}"""),
                Step("""{"receive":{"ok":true,"revision":1},"replyTo":"r1","unordered":true}"""),
                Step("""{"expect":{"call":{"id":"x","pending":true}}}"""),
                Step("""{"receive":{"kind":"frame","revision":2},"unordered":true}"""),
                Step("""{"receive":{"ok":true,"revision":2},"replyTo":"r2"}"""),
            ]);
        var views = new ScriptedViews(replyFirst, wrongPush);
        var failed = false;
        try { await ProducerScenarioRunner.RunAsync(scenario, views); }
        catch (ScenarioFailure) { failed = true; }
        Require(failed == wrongPush, wrongPush ? "A push the group does not expect matched." : "The group did not match.");
    }

    private static JsonObject Step(string json) => JsonNode.Parse(json)!.AsObject();

    // A window whose producer answers r1 and r2: the frame of r2 is broadcast before or after the reply to r1.
    private sealed class ScriptedViews(bool replyFirst, bool wrongPush) : IConformanceViews
    {
        public IConformanceWindow CreateWindow(string view, JsonObject model, ConformanceWindowSettings settings) =>
            new Window(settings.Transport.Serve(new Handler(settings.Transport, replyFirst, wrongPush)));

        private sealed class Window(IDisposable serving) : IConformanceWindow
        {
            public Task MutateAsync(JsonArray mutations, bool eachUnit) => Task.CompletedTask;
            public JsonNode? ReadMember(string member) => null;
            public JsonNode? Provide(string id) => null;
            public Task<bool> Wait(string id) => throw new NotSupportedException();
            public Task<RaxWindowCloseResult> CloseAsync(TimeSpan timeout) => throw new NotSupportedException();

            public Task<bool> FlushFieldsAsync() => throw new NotSupportedException();
            public void Dispose() => serving.Dispose();
        }

        private sealed class Handler(IBridgeTransport transport, bool replyFirst, bool wrongPush) : IBridgeRequestHandler
        {
            private readonly TaskCompletionSource<ReadOnlyMemory<byte>> _first = new();

            public async ValueTask<ReadOnlyMemory<byte>> HandleAsync(BridgeRequest request, CancellationToken cancellationToken)
            {
                if (Encoding.UTF8.GetString(request.Message.Span) == """{"n":1}""") return await _first.Task;
                if (replyFirst) _first.SetResult("""{"ok":true,"revision":1}"""u8.ToArray());
                await transport.BroadcastAsync(wrongPush ? """{"kind":"state","revision":2}"""u8.ToArray()
                    : """{"kind":"frame","revision":2}"""u8.ToArray(), cancellationToken);
                if (!replyFirst) _first.SetResult("""{"ok":true,"revision":1}"""u8.ToArray());
                return """{"ok":true,"revision":2}"""u8.ToArray();
            }

            public void ConnectionClosed(string connectionKey) { }
        }
    }

    private static List<string> Drain(ScenarioConnection connection)
    {
        var messages = new List<string>();
        while (connection.Messages.Reader.TryRead(out var message)) messages.Add($"{message.ReplyTo ?? "push"} {message.Json}");
        return messages;
    }

    private static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    private static bool Fails(Action action)
    {
        try { action(); return false; }
        catch (ScenarioFailure) { return true; }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // Answers every request with the request itself.
    private sealed class EchoHandler : IBridgeRequestHandler
    {
        public ValueTask<ReadOnlyMemory<byte>> HandleAsync(BridgeRequest request, CancellationToken cancellationToken) =>
            new(request.Message.ToArray());

        public void ConnectionClosed(string connectionKey) { }
    }
}
