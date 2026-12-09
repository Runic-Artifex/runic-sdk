using System.Reflection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Generated;

internal static class PublicationChecks
{
    private static readonly HashSet<(Module Module, int Token)> ReportedUnpublishableIncludes = [];

    // #1320: the publication declarations of a ViewModel. A RaxPublicationMode value that is not defined is RAXBRIDGE007;
    // [RaxInclude] with [RaxIgnore] on one property is RAXBRIDGE077; [RaxInclude] where the Bridge publishes nothing
    // (a field, a static or non-public property, an indexer, the ReactiveUI.Validation context, or a property of a base class
    // that is not itself a generated ViewModel) is warning RAXBRIDGE078, in either mode.
    internal static void Check(Type model, (Type Model, string Name)[] knownModels)
    {
        if (BridgePublication.DeclaredMode(model) is var mode && !Enum.IsDefined(typeof(RaxPublicationMode), mode))
            throw new BridgeDiagnosticException(BridgeDiagnosticCodes.ViewModel,
                $"{model.Name}: {mode} is not a RaxPublicationMode value; use RaxPublicationMode.Implicit or RaxPublicationMode.Explicit.", model);
        const BindingFlags AllDeclared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic;
        var published = model.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public);
        foreach (var property in model.GetProperties(AllDeclared).OrderBy(property => property.MetadataToken))
        {
            if (!BridgePublication.IsIncluded(property)) continue;
            if (BridgeDtoContract.InheritanceChain(property).Any(declared => BridgeAttributeNames.Has(declared, "RunicArtifex.Application.Views.RaxIgnoreAttribute")))
                throw new BridgeDiagnosticException(BridgeDiagnosticCodes.IncludeIgnored,
                    $"{model.Name}.{property.Name}: [RaxInclude] and [RaxIgnore] contradict each other; the Bridge cannot tell whether to publish it. Remove one of them.",
                    property);
            var reason = !published.Any(candidate => Same(candidate, property)) ? "only a public instance property is published"
                : BridgeDtoContract.IsRaxIgnored(property) ? "the ReactiveUI.Validation context is published as the validation state"
                : property.GetIndexParameters().Length != 0 ? "an indexer is not published"
                : null;
            if (reason is not null) WarnUnpublishableInclude(model, property, reason);
        }
        foreach (var field in model.GetFields(AllDeclared).OrderBy(field => field.MetadataToken))
            if (BridgeAttributeNames.Has(field, BridgePublication.IncludeAttribute))
                WarnUnpublishableInclude(model, field, "a field is not published; on a CommunityToolkit [ObservableProperty] field, write [property: RaxInclude]");
        // Only the properties a ViewModel class declares are published, so one that a base class declares, and the ViewModel
        // does not override, is published only where that base class is a generated ViewModel itself.
        for (var owner = model.BaseType; owner is not null && owner != typeof(object) && !BridgeContractShape.IsFrameworkBase(owner); owner = owner.BaseType)
        {
            if (knownModels.Any(known => known.Model == owner)) break;
            foreach (var property in owner.GetProperties(AllDeclared).OrderBy(property => property.MetadataToken))
                if (BridgeAttributeNames.Has(property, BridgePublication.IncludeAttribute)
                    && !model.GetProperties(AllDeclared).Any(own => own.Name == property.Name && BridgeDtoContract.InheritanceChain(own).Any(chained => Same(chained, property))))
                    WarnUnpublishableInclude(model, property,
                        $"{owner.Name} declares it, and the Bridge publishes only the properties that the ViewModel class declares; override it in {model.Name}, or move it there");
        }
    }

    private static bool Same(MemberInfo left, MemberInfo right) =>
        left.MetadataToken == right.MetadataToken && left.Module.Equals(right.Module);

    private static void WarnUnpublishableInclude(Type model, MemberInfo member, string reason)
    {
        if (ReportedUnpublishableIncludes.Add((member.Module, member.MetadataToken)))
            Diagnostics.Warn(BridgeDiagnosticCodes.IncludeUnpublishable,
                $"{model.Name}.{member.Name}: [RaxInclude] has no effect here: {reason}.", member);
    }
}
