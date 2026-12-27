using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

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
            && (repeated || Operands.Unwrapped(source) is FieldReferenceExpression or PropertyReferenceExpression
                or MemberAccessExpression { Member: FieldResult or PropertyResult });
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
            && PurityJudge.ScopeNodes(body).SelectMany(node => Of(flowGraphs, node)).Any(handoff => ReferenceEquals(ParameterAt(handoff.Operands[handoff.Index]), parameter));
    }

    public static IEnumerable<(IReadOnlyList<Expression> Operands, int Index)> Of(FlowGraphs flowGraphs, object node)
    {
        switch(node)
        {
            case ReturnStatement { Value: { } returned }:
                yield return ([returned], 0);
                break;

            case NewExpression creation:
                for(var i = 0; i < creation.Arguments.Count; i++)
                {
                    if(!PassedTasks.Keeps(flowGraphs, creation, i))
                    {
                        yield return (creation.Arguments, i);
                    }
                }

                break;

            case InvocationExpression call:
                for(var i = 0; i < call.Arguments.Count; i++)
                {
                    if((call.Parameters is not { } parameters || i >= parameters.Count || !parameters[i].Modifier.IsRef) && !PassedTasks.Keeps(flowGraphs, call, i))
                    {
                        yield return (call.Arguments, i);
                    }
                }

                if(call is { Method.Name: "Drop", Receiver: MemberAccessExpression { Receiver: var dropped } } && !Repeats(dropped.Type))
                {
                    yield return ([dropped], 0);
                }

                break;

            case IndexExpression or AssignmentExpression when IndexHandoffs.OperandsOf(node) is [var index, ..] operands && !TaskResult.Awaits(index.Type):
                yield return (operands, 0);
                break;
        }
    }

    /// <summary>
    /// Whether <paramref name="operands"/> are what <paramref name="node"/> passes by value. An argument read from a slot is
    /// an alias or a copy, so unlike a return it leaves the slot's own release where it was (drop-semantics Requirement 6.5).
    /// </summary>
    public static bool PassesArgument(object node, IReadOnlyList<Expression> operands)
    {
        return node switch
        {
            InvocationExpression call => ReferenceEquals(call.Arguments, operands),
            NewExpression or IndexExpression or AssignmentExpression => true,
            _ => false,
        };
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