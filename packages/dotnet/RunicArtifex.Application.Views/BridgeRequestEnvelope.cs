using System.Text.Json;

namespace RunicArtifex.Application.Views;

// One Views protocol 5 request whose envelope was read and checked against the message catalogue
// (specs/application/README.md, "Message catalogue"): the members each kind requires, their JSON types and the
// identifier, integer, route and contract grammars. Whether a route or member exists is the route handler's question.
// Handlers read the other members (value, input, handlers, output) from Root; a member the catalogue requires is
// present with its JSON type. The document is disposed when the request completes.
internal sealed class BridgeRequestEnvelope : IDisposable
{
    // The JSON profile: I-JSON with nesting depth at most 64 (specs/application/values.md, "JSON profile").
    internal const int MaximumDepth = 64;
    internal const int MaximumIdentifierLength = 128;
    internal const int MaximumRouteLength = 128;
    internal const long MaximumSafeInteger = 9_007_199_254_740_991;
    // Reserved routes belong to host services. The rename window (specs/application/README.md, "Rename window")
    // reserves the renamed prefix rax. beside today's rax., so a page of either spelling reaches a host service.
    internal const string FormerReservedRoutePrefix = "runic.";  // rax-rename: keep
    internal const string RenamedReservedRoutePrefix = "rax.";

    private static readonly JsonDocumentOptions ReaderOptions = new()
    {
        MaxDepth = MaximumDepth,
        AllowDuplicateProperties = false,
    };

    private readonly JsonDocument _document;

    private BridgeRequestEnvelope(JsonDocument document, string kind)
    {
        _document = document;
        Kind = kind;
    }

    internal JsonElement Root => _document.RootElement;
    internal string Kind { get; }
    // Present for every kind but hello and receive.
    internal string? Route { get; private set; }
    // Present for the kinds that name a member.
    internal string? Member { get; private set; }
    // A command's epoch (presentation-epoch/1): whether the request has one, and its value when it is a non-negative safe
    // integer. Whether an epoch that is not one is invalid depends on the connection (BridgeDispatcher).
    internal bool HasEpoch { get; private set; }
    internal long? Epoch { get; private set; }

    // navigation-path/1: the longest route path a navigation request may carry.
    internal const int MaximumNavigationPath = 2048;

    internal bool IsServiceRoute => Route is { } route && ReservedPrefixLength(route) > 0;

    public void Dispose() => _document.Dispose();

    // The request kinds of Views routes. hello and receive belong to the connection, and reserved routes (rax.*, rax.*)
    // define their own kinds.
    internal const int MaximumFieldPathSegments = 64;
    internal const int MaximumFieldPathSegmentLength = 2_048;

    internal static bool IsViewKind(string kind) => kind switch
    {
        "open" or "snapshot" or "close" or "set" or "write" or "command" or "can" or "start" or "status" or "watch"
            or "unwatch" or "cancel" or "stream" or "interactions" or "interaction-reply" or "view-requests" or "region" => true,
        _ => IsQueryKind(kind),
    };

    // The request kinds of query-collections/1.
    internal static bool IsQueryKind(string kind) => kind is "query-rows" or "query-set" or "query-index";

    // The requests that observe or cancel an operation by its identity.
    internal static bool IsOperationObservation(string kind) =>
        kind is "status" or "watch" or "unwatch" or "cancel" or "stream";

    // Reads one request. A message that is not one JSON object of the profile, or has no string kind, fails with
    // invalid-request; so does a known kind whose members do not match the catalogue. An unknown kind is returned as
    // read: the dispatcher answers it after the handshake check.
    internal static BridgeRequestEnvelope? TryRead(ReadOnlyMemory<byte> message, out string? error)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(message, ReaderOptions); }
        catch (JsonException exception)
        {
            error = $"The request is not one JSON object: {exception.Message}";
            return null;
        }
        catch (ArgumentException exception)
        {
            error = $"The request is not one JSON object: {exception.Message}";
            return null;
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("kind", out var kindElement)
            || kindElement.ValueKind != JsonValueKind.String
            || kindElement.GetString() is not { Length: > 0 } kind)
        {
            document.Dispose();
            error = "The request is not a JSON object with a kind.";
            return null;
        }

        var envelope = new BridgeRequestEnvelope(document, kind);
        error = envelope.Check();
        if (error is null) return envelope;
        envelope.Dispose();
        return null;
    }

    // Checks the members of a kind of the catalogue. Unknown kinds and the kinds of reserved routes pass with only
    // their route read, when they have one.
    private string? Check()
    {
        var root = Root;
        switch (Kind)
        {
            case "hello":
                // The protocol is read first, so that a hello of another protocol version, whatever its shape, is
                // refused with protocol-mismatch rather than invalid-request (BridgeDispatcher).
                return null;
            case "receive":
            // closing-reply (presented/1) has no members.
            case "closing-reply":
                return null;
            // navigation (navigation-path/1): the window's Back, or a route path to open; it names no route.
            case "navigation":
                if (root.TryGetProperty("route", out _)) return "A navigation request names no route.";
                if (String(root, "action") is { } noAction) return noAction;
                return root.GetProperty("action").GetString() switch
                {
                    "back" => null,
                    "open" => String(root, "path") ?? (root.GetProperty("path").GetString()!.Length > MaximumNavigationPath
                        ? $"The navigation path is longer than {MaximumNavigationPath} characters." : null),
                    _ => "The navigation request's action is not back or open.",
                };
            // flush-reply (field-flush/1): the id of the flush it answers.
            case "flush-reply":
                return root.TryGetProperty("id", out var flushId) && flushId.ValueKind == JsonValueKind.String
                    && IsIdentifier(flushId.GetString()!) ? null : "The flush-reply's id is not an identifier.";
        }

        if (root.TryGetProperty("route", out var routeElement))
        {
            if (routeElement.ValueKind != JsonValueKind.String || !IsRoute(routeElement.GetString()!))
                return "The request's route is not a route name.";
            Route = routeElement.GetString();
        }
        // client-error (client-errors/1): a page's error report, without a route of its own.
        if (Kind == "client-error") return BridgeClientErrors.Check(root);
        // presented (presented/1): the revision a page painted of a route.
        if (Kind == "presented")
            return Route is null ? "The request has no route." : Integer(root, "revision", minimum: 0);
        if (!IsViewKind(Kind)) return null;
        if (Route is null) return "The request has no route.";
        if (IsServiceRoute) return null;

        switch (Kind)
        {
            case "open":
                return Identifier(root, "presentation")
                    ?? (root.TryGetProperty("handlers", out var handlers) ? Handlers(handlers) : null);
            case "snapshot":
                return null;
            case "close":
                return Identifier(root, "presentation");
            case "set":
                return ReadMember(root)
                    ?? SetValue(root)
                    ?? Integer(root, "edit", minimum: 1);
            case "write":
                return ReadMember(root)
                    ?? Identifier(root, "requestId")
                    ?? Integer(root, "expectedVersion", minimum: 0)
                    ?? WriteValue(root);
            case "command":
                if (root.TryGetProperty("epoch", out var epoch))
                {
                    HasEpoch = true;
                    Epoch = TryReadInteger(epoch, out var value) && value >= 0 ? value : null;
                }
                return ReadMember(root);
            case "can":
                return ReadMember(root);
            // region (region-collections/1): select or close the region of a region collection that a key names.
            case "region":
                return ReadMember(root)
                    ?? String(root, "key")
                    ?? (String(root, "action") ?? (root.GetProperty("action").GetString() is "select" or "close"
                        ? null : "The region request's action is not select or close."));
            case "start":
            case "status":
            case "watch":
            case "unwatch":
            case "cancel":
                return ReadMember(root) ?? Identifier(root, "operation") ?? Contract(root);
            case "stream":
                return ReadMember(root) ?? Identifier(root, "operation") ?? Contract(root)
                    ?? Integer(root, "cursor", minimum: 0);
            case "interactions":
                return Identifier(root, "presentation")
                    ?? Integer(root, "generation", minimum: 0)
                    ?? (root.TryGetProperty("handlers", out var registered)
                        ? Handlers(registered) : "The request has no handlers.");
            case "view-requests":
                return Identifier(root, "presentation")
                    ?? Integer(root, "generation", minimum: 1)
                    ?? (root.TryGetProperty("requests", out var requests)
                        ? requests.ValueKind == JsonValueKind.Array && requests.GetArrayLength() > MaximumViewRequests
                            ? $"The request lists more than {MaximumViewRequests} view requests." : Handlers(requests)
                        : "The request has no requests.");
            // query-collections/1 (specs/application/README.md, "Query collections").
            case "query-rows":
                return ReadMember(root) ?? Integer(root, "start", minimum: 0) ?? Integer(root, "count", minimum: 0);
            case "query-set":
                return ReadMember(root) ?? (root.TryGetProperty("query", out var query) && query.ValueKind == JsonValueKind.Object
                    ? null : "The request has no query object.");
            case "query-index":
                return ReadMember(root) ?? String(root, "key");
            case "interaction-reply":
                return Identifier(root, "presentation")
                    ?? Identifier(root, "requestId")
                    ?? Integer(root, "ownerSequence", minimum: 0)
                    ?? String(root, "name")
                    ?? String(root, "contract")
                    ?? Outcome(root);
            default:
                return null;
        }
    }

    private string? ReadMember(JsonElement root)
    {
        if (String(root, "member") is { } error) return error;
        Member = root.GetProperty("member").GetString();
        return null;
    }

    private static string? Outcome(JsonElement root)
    {
        if (String(root, "outcome") is { } error) return error;
        return root.GetProperty("outcome").GetString() switch
        {
            "answered" => Present(root, "output"),
            "cancelled" or "failed" => null,
            _ => "The interaction reply's outcome is not answered, cancelled or failed.",
        };
    }

    // A set carries its value, or a text splice (text-splice/1): exactly one of them.
    private static string? SetValue(JsonElement root)
    {
        var hasValue = root.TryGetProperty("value", out _);
        if (!root.TryGetProperty("splice", out var splice)) return hasValue ? null : "The request has no value.";
        if (hasValue) return "The request has both a value and a splice.";
        if (splice.ValueKind != JsonValueKind.Object) return "The request's splice is not an object.";
        var bases = (splice.TryGetProperty("baseEdit", out _) ? 1 : 0) + (splice.TryGetProperty("baseRevision", out _) ? 1 : 0);
        if (bases != 1) return "The request's splice does not have exactly one of baseEdit and baseRevision.";
        return (splice.TryGetProperty("baseEdit", out _) ? Integer(splice, "baseEdit", minimum: 1) : Integer(splice, "baseRevision", minimum: 0))
            ?? Integer(splice, "length", minimum: 0)
            ?? Integer(splice, "index", minimum: 0)
            ?? Integer(splice, "delete", minimum: 0)
            ?? String(splice, "text");
    }

    // A checked write carries expectedValue and value, or a text splice of the field's value at expectedVersion
    // (text-splice/1): exactly one of value and splice, and no expectedValue with a splice.
    private static string? WriteValue(JsonElement root)
    {
        // field-paths/1: a path below the member, of 1 to 64 nonempty strings (row keys and member wire names).
        if (root.TryGetProperty("path", out var path))
        {
            if (path.ValueKind != JsonValueKind.Array || path.GetArrayLength() is < 1 or > MaximumFieldPathSegments)
                return $"The request's path is not an array of 1 to {MaximumFieldPathSegments} segments.";
            foreach (var segment in path.EnumerateArray())
                if (segment.ValueKind != JsonValueKind.String || segment.GetString() is not { Length: > 0 and <= MaximumFieldPathSegmentLength })
                    return $"The request's path segments are not nonempty strings of at most {MaximumFieldPathSegmentLength} characters.";
            if (root.TryGetProperty("splice", out _)) return "A write with a path has no splice.";
        }
        if (!root.TryGetProperty("splice", out var splice)) return Present(root, "expectedValue") ?? Present(root, "value");
        if (root.TryGetProperty("value", out _)) return "The request has both a value and a splice.";
        if (root.TryGetProperty("expectedValue", out _)) return "The request has both an expectedValue and a splice.";
        if (splice.ValueKind != JsonValueKind.Object) return "The request's splice is not an object.";
        if (splice.TryGetProperty("baseEdit", out _) || splice.TryGetProperty("baseRevision", out _))
            return "The splice of a checked write has no baseEdit or baseRevision: its base is the field's value at expectedVersion.";
        return Integer(splice, "length", minimum: 0)
            ?? Integer(splice, "index", minimum: 0)
            ?? Integer(splice, "delete", minimum: 0)
            ?? String(splice, "text");
    }

    // view-requests/1: the view requests one registration lists.
    internal const int MaximumViewRequests = 64;

    private static string? Handlers(JsonElement handlers)
    {
        if (handlers.ValueKind != JsonValueKind.Array) return "The request's handlers are not an array.";
        foreach (var handler in handlers.EnumerateArray())
            if (handler.ValueKind != JsonValueKind.Object || String(handler, "name") is not null || String(handler, "contract") is not null)
                return "A handler is not an object with a name and a contract.";
        return null;
    }

    private static string? Contract(JsonElement root)
    {
        if (String(root, "contract") is { } error) return error;
        return IsContract(root.GetProperty("contract").GetString()!) ? null : "The request's contract is not {view}:{fingerprint}.";
    }

    private static string? Present(JsonElement root, string name) =>
        root.TryGetProperty(name, out _) ? null : $"The request has no {name}.";

    private static string? String(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? null : $"The request's {name} is not a string.";

    private static string? Identifier(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && IsIdentifier(value.GetString()!)
            ? null : $"The request's {name} is not an identifier of 1 to {MaximumIdentifierLength} printable ASCII characters.";

    private static string? Integer(JsonElement root, string name, long minimum) =>
        root.TryGetProperty(name, out var value) && TryReadInteger(value, out var integer) && integer >= minimum
            ? null : $"The request's {name} is not an integer from {minimum} to 2^53-1.";

    // Integers are read by value: 1.0 and 1e2 are integers (specs/application/values.md).
    internal static bool TryReadInteger(JsonElement value, out long integer)
    {
        integer = 0;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number)) return false;
        if (double.IsNaN(number) || double.IsInfinity(number) || Math.Floor(number) != number) return false;
        if (number < -MaximumSafeInteger || number > MaximumSafeInteger) return false;
        integer = (long)number;
        return true;
    }

    // Sessions, presentation ids, operation ids and request ids: 1 to 128 characters from U+0021 to U+007E.
    internal static bool IsIdentifier(string value)
    {
        if (value.Length is 0 or > MaximumIdentifierLength) return false;
        foreach (var character in value)
            if (character is < '!' or > '~') return false;
        return true;
    }

    // The length of the reserved prefix a route starts with, "rax." or "rax.", or 0.
    internal static int ReservedPrefixLength(string route) =>
        route.StartsWith(FormerReservedRoutePrefix, StringComparison.Ordinal) ? FormerReservedRoutePrefix.Length
            : route.StartsWith(RenamedReservedRoutePrefix, StringComparison.Ordinal) ? RenamedReservedRoutePrefix.Length
            : 0;

    // A route is [A-Za-z0-9_-]{1,128}, or a reserved route of a host service, which starts with "rax." or "rax.".
    internal static bool IsRoute(string value)
    {
        if (value.Length is 0 or > MaximumRouteLength) return false;
        var start = ReservedPrefixLength(value);
        if (start == value.Length) return false;
        for (var index = start; index < value.Length; index++)
        {
            var character = value[index];
            if (!(char.IsAsciiLetterOrDigit(character) || character is '_' or '-' || (start > 0 && character == '.'))) return false;
        }
        return true;
    }

    // {view}:{fingerprint}: the fingerprint is an identifier without ':' after the last ':'; the view is not empty.
    internal static bool IsContract(string value)
    {
        var separator = value.LastIndexOf(':');
        if (separator <= 0 || separator == value.Length - 1) return false;
        return IsIdentifier(value[(separator + 1)..]);
    }
}
