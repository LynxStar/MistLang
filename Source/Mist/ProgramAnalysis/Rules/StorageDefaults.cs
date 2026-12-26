using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Construction uses the slot initializer or type default, independently of the owner's default block.
/// </summary>
internal static class StorageDefaults
{
    public static bool HasConstructorDefault(InstanceStorage slot)
    {
        return slot.TypeIsFailed || slot.Initializer is not null
            || Fills(slot.Type);
    }

    public static bool Fills(IMistType type)
    {
        return Defaultability.HasDefault(Requirement.Unrefined(type)) && ZeroAdmitted(type);
    }

    public static bool HasDefault(IMistType type)
    {
        return Defaultability.HasDefault(type) && ZeroAdmitted(type);
    }

    public static bool Constructs(IMistType type, IReadOnlyCollection<object> assigned)
    {
        if(Defaultability.NewtypeShape(type) is { } shape)
        {
            var assignedNames = assigned.OfType<Field>().Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
            return TupleNewtypes.Elements(shape, spread => PackTupleElements.Positions([spread])!)
                .Select((element, index) => (element.Type, Name: TupleNewtypes.StorageName(element.Label, index)))
                .All(element => assignedNames.Contains(element.Name) || (Defaultability.HasZero(element.Type) && ZeroAdmitted(element.Type)));
        }

        return ZeroAdmitted(type) || (RefusedZeroes(type).ToList() is { Count: > 0 } refused && refused.TrueForAll(assigned.Contains));
    }

    public static IMistType? BaseWithRefusedZero(ConcreteType type)
    {
        return type.BaseType is { } parent && Defaultability.DeclarationOf(parent) is { Assembly.Kind: not MistAssemblyKind.Ambient } && !ZeroAdmitted(parent)
            ? parent
            : null;
    }

    private static IEnumerable<object> RefusedZeroes(IMistType type)
    {
        var reached = type;
        while(Defaultability.DeclarationOf(reached) is { } declaration)
        {
            var closing = TypeSubstitution.ForReceiver(reached as ConstructedType);
            foreach(var slot in InstanceStorage.Of(declaration))
            {
                if(!slot.TypeIsFailed && Defaultability.ZeroSource(declaration, slot) is { } source && !ZeroAdmitted(closing.Apply(source, interner: null)))
                {
                    yield return slot.Member;
                }
            }

            if(declaration.BaseType is not { } parent)
            {
                yield break;
            }

            reached = closing.Apply(parent, interner: null);
        }
    }

    /// <summary>
    /// The slots a base that declares no constructor leaves to the one deriving from it: those with a default for some
    /// closing of the base and none for the closing derived from. A base with a constructor answers for its own slots.
    /// </summary>
    public static IEnumerable<(object Member, IMistType Type)> InheritedWithoutDefault(ConcreteType owner)
    {
        var closing = TypeSubstitution.Empty;
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance) { owner };

        for(var written = owner.BaseType; written is not null; written = Defaultability.DeclarationOf(written)!.BaseType)
        {
            var reached = closing.Apply(written, interner: null);
            if(Defaultability.DeclarationOf(reached) is not { Assembly.Kind: not MistAssemblyKind.Ambient } declaration
                || Defaultability.NeedsSentinel(declaration) || !seen.Add(declaration))
            {
                yield break;
            }

            closing = TypeSubstitution.ForReceiver(reached as ConstructedType);
            foreach(var slot in InstanceStorage.Of(declaration))
            {
                var type = closing.Apply(slot.Type, interner: null);
                if(!slot.TypeIsFailed && Defaultability.StartsFromZero(declaration, slot) && Defaultability.StorageHasDefault(declaration, slot)
                    && !Fills(type))
                {
                    yield return (slot.Member, type);
                }
            }
        }
    }

    public static bool ZeroRefused(ConcreteType owner, InstanceStorage slot)
    {
        return !slot.TypeIsFailed && Defaultability.StartsFromZero(owner, slot) && !ZeroAdmitted(slot.Type);
    }

    /// <summary>
    /// Asked only of a type <see cref="Defaultability"/> gives a default, whose expansion is finite.
    /// </summary>
    public static bool ZeroAdmitted(IMistType type)
    {
        return ZeroAdmitted(type, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool ZeroAdmitted(IMistType type, HashSet<IMistType> admitted)
    {
        if(type is RefinedType)
        {
            return RefinedZero.IsAdmitted(type);
        }

        if(type is ITupleType tuple)
        {
            return tuple.ElementTypes.All(element => ZeroAdmitted(element, admitted));
        }

        if(Defaultability.DeclarationOf(type) is not { } declaration || admitted.Contains(type))
        {
            return true;
        }

        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        if(!Defaultability.StorageZeroSources(declaration).All(source => ZeroAdmitted(closing.Apply(source, interner: null), admitted)))
        {
            return false;
        }

        _ = admitted.Add(type);
        return true;
    }

    public static IEnumerable<(object Member, IMistType Type, SyntaxNode? Node)> StaticWithoutRefinementValue(ConcreteType owner)
    {
        foreach(var field in owner.FieldsList)
        {
            if(field is { Modifiers: { IsStatic: true, IsIntrinsic: false }, Initializer: null }
                && RefinementClosings.StorageNeedsValue(field.Type))
            {
                yield return (field, field.Type, field.DeclarationNode);
            }
        }

        foreach(var property in owner.PropertiesList)
        {
            if(property is { Modifiers: { IsStatic: true, IsIntrinsic: false }, HasBackingStorage: true, Initializer: null }
                && RefinementClosings.StorageNeedsValue(property.Type))
            {
                yield return (property, property.Type, property.DeclarationNode);
            }
        }
    }
}