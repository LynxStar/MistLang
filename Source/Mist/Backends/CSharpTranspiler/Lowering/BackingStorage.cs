using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Access = Mist.ProgramModel.Model.Enums.Accessibility;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// C# exposes a synthesized backing field only inside its accessors. Replacing stores in a constructor
/// or a declared Drop need a reference to storage without running a setter, so they use a declared field.
/// Authored accessors and set-only auto-properties also require one. Generated field names prevent
/// constructor locals from capturing the unqualified storage writes.
/// </summary>
internal static class BackingStorage
{
    public static string? DeclaredField(Property property)
    {
        if(ReplacementLifetimes.ReplacesInConstructors(EmissionFlow.Graphs, property) || ReplacedProperties.Contains(property) || ReplacesInDrop(property))
        {
            return IdentifierSpelling.Generated("__field", MemberName(property));
        }

        return property is { IsSupplied: false, HasBackingStorage: true }
            && (IsSetOnly(property) || !(AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter)))
            ? $"__{MemberName(property)}_field"
            : null;
    }

    private static bool ReplacesInDrop(Property property)
    {
        return property is { Modifiers.IsStatic: false, Getter.IsAuto: true, DeclaringType: ConcreteType owner }
            && TrackedPropertyEmitter.Replaces(property)
            && owner.MethodsList.Exists(method => method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, Body: { } body }
                && BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>().Any(store => Stores(store, property)));
    }

    private static bool Stores(AssignmentExpression assignment, Property property)
    {
        return !assignment.IsCoalescing && assignment.Target switch
        {
            PropertyReferenceExpression reference => ReferenceEquals(reference.Property, property),
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => ReferenceEquals(found.Property, property),
            _ => false,
        };
    }

    /// <summary>
    /// A replace may stand in any type that can use both accessors, so its storage is reachable from all of them.
    /// </summary>
    public static string Accessibility(Property property)
    {
        return (ReplacedProperties.Contains(property), property.Modifiers.Accessibility) switch
        {
            (false, _) or (_, Access.Private) => "private",
            (_, Access.Protected) => "private protected",
            _ => "internal",
        };
    }

    public static string MetadataName(Property property)
    {
        return DeclaredField(property) ?? $"<{MemberName(property)}>k__BackingField";
    }

    public static string Slot(Property property)
    {
        return DeclaredField(property) ?? MemberName(property);
    }

    public static string Slot(InstanceStorage storage)
    {
        return storage.Property is { } property && DeclaredField(property) is { } field ? field : IdentifierSpelling.Of(MemberName(storage));
    }

    public static string MemberName(Property property)
    {
        return property.ImplementedClosing is null ? property.Name : QualifiedCall.HiddenName(property);
    }

    public static string MemberName(InstanceStorage storage)
    {
        return storage.Property is { } property ? MemberName(property) : storage.Name;
    }

    private static bool IsSetOnly(Property property)
    {
        return property is { Getter: null, Setter.IsAuto: true, DeclaringType: not AbstractType };
    }
}