using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class CopyCalls
{
    public static Method? Declared(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is MemberType member ? member.MethodsList.Find(CloneCalls.IsClone) ?? (member as ConcreteType)?.DerivedClone : null;
    }

    public static IEnumerable<(IMistType Type, Method? Method)> Targets(FlowGraphs flowGraphs, CloneExpression clone, CloneDerivation clones)
    {
        return clone.CopiesOwnedFields ? ForOwnedFields(flowGraphs, clone, clones)
            : Declared(clone.Type) is { } method ? [(clone.Type, method)] : [];
    }

    public static IEnumerable<(IMistType Type, Method? Method)> ForOwnedFields(FlowGraphs flowGraphs, CloneExpression clone, CloneDerivation clones)
    {
        if(flowGraphs.Check()?.RunsClone(clone) == false)
        {
            return [];
        }

        return CopiedTypes(OwnedStructCopies.Of(clone.Type, clones)).Select(type => (type, FieldCloneOf(type)));
    }

    private static IEnumerable<IMistType> CopiedTypes(OwnedCopy copy)
    {
        return copy.Kind switch
        {
            OwnedCopyKind.Clone when copy.Refusal is null => [copy.Type],
            OwnedCopyKind.Struct => copy.Slots.SelectMany(slot => CopiedTypes(slot.Copy)),
            OwnedCopyKind.Tuple or OwnedCopyKind.Union => copy.Elements.SelectMany(CopiedTypes),
            _ => [],
        };
    }

    internal static Method? FieldCloneOf(IMistType type)
    {
        var target = type is TypeParameter parameter
            ? CloneDerivation.ClonableBound(parameter) ?? OwnedTypes.ClassBound(parameter)
            : type;

        for(var current = target; current is not null; current = (PurityJudge.DefinitionOf(current) as ConcreteType)?.BaseType)
        {
            if(Declared(current) is { } method)
            {
                return method;
            }
        }

        return null;
    }

    public static Method? OfOperand(IMistType type)
    {
        var unwrapped = OwnedTypes.Unwrapped(OptionalUnion.InnerType(type) ?? type);

        for(var current = Definition(unwrapped); current is not null; current = Definition(current.BaseType))
        {
            if(Declared(current) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    internal static ConcreteType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ConcreteType;
    }
}