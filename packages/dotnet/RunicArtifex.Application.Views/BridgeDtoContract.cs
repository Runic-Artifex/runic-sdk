using System.Reflection;
using System.Text.Json.Serialization;

namespace RunicArtifex.Application.Views;

// One exclusion rule for the build-time codecs, their subscription/validation
// metadata, and the reflection shape used by Hot Reload. The opt-out belongs to
// the model assembly, not to each DTO's assembly.
//
// Attributes are matched by name (see BridgeAttributeNames) and before the
// property's signature is resolved: an excluded property may have a type that
// the code generator cannot load, such as a WPF ImageSource.
internal static class BridgeDtoContract
{
    private const string RaxIgnore = "RunicArtifex.Application.Views.RaxIgnoreAttribute";
    private const string RaxIncludeJsonIgnored = "RunicArtifex.Application.Views.RaxIncludeJsonIgnoredAttribute";
    private const string JsonIgnore = "System.Text.Json.Serialization.JsonIgnoreAttribute";
    private const string JsonExtensionData = "System.Text.Json.Serialization.JsonExtensionDataAttribute";

    // System.Text.Json's ignores apply unless the model assembly opts out.
    internal static bool HonorsJsonIgnore(Assembly modelAssembly) =>
        !BridgeAttributeNames.Has(modelAssembly, RaxIncludeJsonIgnored);

    // [RaxIgnore] on the property or on a base property it overrides: an
    // attribute on a property is inherited by its overrides. The ValidationContext
    // of a ReactiveUI.Validation IValidatableViewModel is left out too: the
    // validation projection represents it.
    internal static bool IsRaxIgnored(PropertyInfo property) =>
        InheritanceChain(property).Any(declared => BridgeAttributeNames.Has(declared, RaxIgnore))
        || ReactiveValidationConventions.IsContextProperty(property);

    // Unless the assembly opts out: an unconditional [JsonIgnore] (Condition is Always, its
    // default; the nearest declaration wins, as with GetCustomAttribute(inherit:
    // true)), or [JsonExtensionData], whose members System.Text.Json keeps for
    // round-tripping unknown JSON members and which is .NET-only too.
    internal static bool IsIgnored(PropertyInfo property, bool honorJsonIgnore) =>
        IsRaxIgnored(property) ||
        honorJsonIgnore && (IsUnconditionalJsonIgnore(property)
            || InheritanceChain(property).Any(declared => BridgeAttributeNames.Has(declared, JsonExtensionData)));

    private static bool IsUnconditionalJsonIgnore(PropertyInfo property) =>
        InheritanceChain(property).Select(declared => BridgeAttributeNames.Find(declared, JsonIgnore))
                .FirstOrDefault(entry => entry is not null) is { } jsonIgnore
            && (jsonIgnore.NamedArguments().TryGetValue(nameof(JsonIgnoreAttribute.Condition), out var condition)
                ? Convert.ToInt32(condition, System.Globalization.CultureInfo.InvariantCulture) : (int)JsonIgnoreCondition.Always) == (int)JsonIgnoreCondition.Always;

    /// <summary>
    /// The property, then each base property it overrides, nearest first: the
    /// properties whose attributes <c>GetCustomAttribute(inherit: true)</c>
    /// reads. Reflection finds a base property by its signature, which resolves
    /// the property type; this matches the accessors' virtual slot instead.
    /// </summary>
    internal static IEnumerable<PropertyInfo> InheritanceChain(PropertyInfo property)
    {
        for (PropertyInfo? current = property; current is not null; current = Overridden(current))
            yield return current;
    }

    private static PropertyInfo? Overridden(PropertyInfo property)
    {
        var accessor = property.GetMethod ?? property.SetMethod;
        if (accessor is not { IsVirtual: true } || accessor.DeclaringType is not { IsInterface: false } declaring) return null;
        var root = accessor.GetBaseDefinition();
        if (SameMethod(root, accessor)) return null;
        for (var type = declaring.BaseType; type is not null; type = type.BaseType)
            foreach (var candidate in type.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (candidate.Name == property.Name
                    && (property.GetMethod is null ? candidate.SetMethod : candidate.GetMethod) is { IsVirtual: true } other
                    && SameMethod(other.GetBaseDefinition(), root))
                    return candidate;
        return null;
    }

    private static bool SameMethod(MethodInfo left, MethodInfo right) =>
        left.MetadataToken == right.MetadataToken && left.Module.Equals(right.Module);
}
