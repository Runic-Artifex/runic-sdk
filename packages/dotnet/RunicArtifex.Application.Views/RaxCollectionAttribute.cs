using System.ComponentModel;
using System.Text.Json;

namespace RunicArtifex.Application.Views;

/// <summary>Publishes indexed changes for a collection whose items have a stable, unique key.</summary>
/// <remarks>
/// Supports immutable replacements and property notifications on row objects.
/// Notifications below a row remain supported through full snapshots. Keys must not change
/// during a row's lifetime. A list too large to publish whole is a <see cref="RaxQueryCollection{TRow, TKey}"/>, whose
/// rows each presentation reads for its own range.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RaxCollectionAttribute(string keyProperty) : Attribute
{
    /// <summary>The item property containing a string, Guid, Int32 or Int64 (<see langword="long"/>) key.</summary>
    public string KeyProperty { get; } = keyProperty;
}

internal sealed class BridgeCollectionChange(BridgeCollectionDescriptor descriptor, string kind, int index,
    int oldIndex, string[] keys, byte[][] items)
{
    public BridgeCollectionDescriptor Descriptor { get; } = descriptor;
    public string Kind { get; } = kind;
    public int Index { get; } = index;
    public int OldIndex { get; } = oldIndex;
    public string[] Keys { get; } = keys;
    public byte[][] Items { get; } = items;

    // The keys of Items (an add's or a replace's new rows), for field-paths/1, which observes only the changed rows.
    public string[] ItemKeys { get; init; } = kind == "add" ? keys : [];
}
