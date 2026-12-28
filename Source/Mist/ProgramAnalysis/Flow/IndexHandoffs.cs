using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// An index is an argument to the accessor that takes it. A plain read or write enters one accessor, which receives the
/// index as a call receives its argument. A read-modify-write enters two with the same index. Each accessor owns the copy it
/// gets of a value payload, so the statement holds nothing for one. A reference is a single object, so neither may release
/// it: both borrow it, and the statement that made it ends it after the second one returns.
/// </summary>
internal static class IndexHandoffs
{
    public static Parameter? ParameterOf(IndexExpression index)
    {
        return index is { Slice: null, FromEnd: null } && ArgumentInput.SingleIndex(index) is { } parameter && TakesValue(parameter) ? parameter : null;
    }

    public static bool Receives(FlowGraphs flowGraphs, Parameter parameter)
    {
        return TakesValue(parameter) && LocalLifetimes.EntersRelevant(flowGraphs, parameter.Type);
    }

    public static bool IsCopied(IMistType index)
    {
        return (UnionMembers.Of(index) ?? [index]).Where(member => !OptionalUnion.IsVoid(member)).All(member => PurityJudge.DefinitionOf(member) is StructType);
    }

    public static IReadOnlyList<Expression> OperandsOf(object node)
    {
        return node switch
        {
            IndexExpression index when ParameterOf(index) is not null => [index.Index],
            AssignmentExpression { IsCoalescing: false, Target: IndexExpression { Indexer.Modifiers.IsRef: false } stored } assignment
                when ParameterOf(stored) is not null => [stored.Index, assignment.Value],
            _ => [],
        };
    }

    public static IndexExpression? Repeated(FlowGraphs flowGraphs, object node)
    {
        var target = node switch
        {
            AssignmentExpression { IsCoalescing: true } assignment => assignment.Target,
            CompoundAssignmentExpression compound => compound.Target,
            _ => null,
        };

        return target is IndexExpression { Indexer.Modifiers.IsRef: false } index && ParameterOf(index) is { } parameter && Receives(flowGraphs, parameter) ? index : null;
    }

    private static bool TakesValue(Parameter parameter)
    {
        return parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) };
    }
}