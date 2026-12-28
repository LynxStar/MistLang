using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct ReleaseHandoff(object Site, IReadOnlyList<Expression> Operands, int Index, HandoffRole Role)
{
    public Expression Value => Operands[Index];

    // An argument read from a slot is an alias or a copy, so unlike a return it leaves the slot's release in place.
    public bool PassesArgument => Role is HandoffRole.Argument or HandoffRole.Index;

    public bool Transfers(FlowGraphs graphs)
    {
        return Role != HandoffRole.Argument || !PassedTasks.Keeps(graphs, Site, Index);
    }
}

/// <summary>
/// The positions that hand a relevant parameter on. A relevant value may be aliased, so none of them moves it: a path
/// through one leaves the release to whoever received the value, and every other path to the end still owes it. A body
/// that hands the parameter on along all of them owes nothing, and a throw ahead of the hand-off does not change that.
/// </summary>
internal static class RelevantHandoffs
{
    public static bool Retained(Expression source, IMistType type, bool repeated)
    {
        return ValueEndings.IsRelevant(type) && !IndexHandoffs.IsCopied(type)
            && (repeated || SourcePlace.Of(Operands.Unwrapped(source)).Member is not null);
    }

    public static bool ProducesFresh(FlowGraphs graphs, Expression? source)
    {
        return source is not null && Operands.Unwrapped(source) is InvocationExpression
        {
            Method: { ClrReceiver: not null, Name: "Select" },
            Arguments: [LambdaExpression { Result: { } result }]
        } && HeldOperands.IsFreshElement(graphs, result);
    }

    public static bool Follows(FlowGraphs flowGraphs, Parameter parameter, object body)
    {
        return parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }
            && LocalLifetimes.EntersRelevant(flowGraphs, parameter.Type)
            && BodyWalker.ScopeNodes(body).SelectMany(node => Of(flowGraphs, node)).Any(handoff => ReferenceEquals(ParameterAt(handoff.Value), parameter));
    }

    public static IEnumerable<ReleaseHandoff> Of(FlowGraphs graphs, object node)
    {
        if(node is IndexExpression or AssignmentExpression && IndexHandoffs.OperandsOf(node) is [var index, ..] operands && !TaskResult.Awaits(index.Type))
        {
            return [new(node, operands, 0, HandoffRole.Index)];
        }

        return Direct(node).Where(handoff => handoff.Transfers(graphs));
    }

    public static IEnumerable<ReleaseHandoff> Direct(object node)
    {
        if(node is ReturnStatement { Value: { } returned })
        {
            yield return new(node, [returned], 0, HandoffRole.Return);
        }

        if(node is not (InvocationExpression or NewExpression))
        {
            yield break;
        }

        var arguments = node is InvocationExpression call ? call.Arguments : ((NewExpression)node).Arguments;
        foreach(var input in ArgumentInput.Of(node))
        {
            if(node is NewExpression || !input.Modifier.IsRef)
            {
                yield return new(node, arguments, input.Index, HandoffRole.Argument);
            }
        }

        if(node is InvocationExpression { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var dropped } } && !Repeats(dropped.Type))
        {
            yield return new(node, [dropped], 0, HandoffRole.Drop);
        }
    }

    public static Parameter? ParameterAt(Expression operand)
    {
        return operand is LocalReferenceExpression { Local.Parameter: { } parameter } ? parameter : null;
    }

    private static bool Repeats(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Relevant };
    }
}