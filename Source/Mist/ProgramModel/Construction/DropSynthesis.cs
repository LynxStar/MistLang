using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

/// <summary>
/// The one home of drop-semantics Requirement 10.1: which types get a <c>Drop</c> they never declared. The binder finds
/// the member <see cref="Run"/> gives each of them, Stage 5 judges a call to it as the drops it runs, and a backend
/// emits it, so all three read the same decision. Only a type with a single holder to release what it holds has one:
/// a linear or relevant type, or an Owned_Type.
/// </summary>
internal static class DropSynthesis
{
    [ThreadStatic]
    private static HashSet<ConcreteType>? deciding;

    public static void Run(IEnumerable<IMistType> sourceTypes, IMistType voidType)
    {
        foreach(var type in WithNested(sourceTypes.OfType<MistType>()).OfType<ConcreteType>().Distinct().Where(Synthesizes).ToList())
        {
            type.SynthesizedDrop = new Method("Drop", voidType, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = type,
                Scope = new MethodScope(type.Scope),
                IsSynthesizedDrop = true,
            };
        }
    }

    public static bool Synthesizes(ConcreteType type)
    {
        if(Declares(type))
        {
            return false;
        }

        deciding ??= new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        if(!deciding.Add(type))
        {
            return false;
        }

        try
        {
            return HoldsDrops(type) && InstanceStorage.Of(type).Any(slot => Droppable(slot.Type));
        }
        finally
        {
            _ = deciding.Remove(type);
        }
    }

    public static bool HoldsDrops(ConcreteType type)
    {
        return type.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant || OwnedDeclarations.IsOwned(type);
    }

    public static bool Droppable(IMistType type)
    {
        return Releases(type) || IsDisciplinedParameter(type) || TaskResult.Awaits(type);
    }

    private static bool Releases(IMistType type)
    {
        if(ResultTransfers.Payloads(type).Any(Droppable))
        {
            return true;
        }

        if(UnionMembers.Union(type) is { } union)
        {
            return OptionalUnion.InnerType(union) is { } inner
                ? Releases(inner)
                : union.Constituents.Any(member => Releases(member) || TaskResult.IsTask(member));
        }

        return Definition(type) is ConcreteType concrete
            && (concrete.IsDisposableDrop || Declares(concrete) || Synthesizes(concrete) || Inherits(concrete));
    }

    private static bool Inherits(ConcreteType type)
    {
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(var current = Definition(type.BaseType) as ConcreteType; current is not null && visited.Add(current); current = Definition(current.BaseType) as ConcreteType)
        {
            if(Declares(current) || Synthesizes(current))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Declares(ConcreteType type)
    {
        return !type.IsIntrinsic && type.MethodsList.Exists(method => method is { Name: "Drop", ParametersList.Count: 0 });
    }

    private static bool IsDisciplinedParameter(IMistType type)
    {
        var parameter = type as TypeParameter ?? (UnionMembers.Union(type) is { } union ? OptionalUnion.InnerType(union) : null) as TypeParameter;

        return parameter is not null && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant or TypeParameterConstraintKind.Owned,
        });
    }

    private static IMistType? Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IEnumerable<MistType> WithNested(IEnumerable<MistType> types)
    {
        foreach(var type in types)
        {
            yield return type;

            if(type is MemberType member)
            {
                foreach(var nested in WithNested(member.NestedTypes.OfType<MistType>()))
                {
                    yield return nested;
                }
            }
        }
    }
}