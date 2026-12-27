using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

/// <summary>
/// The fresh relevant values made only to be used as a receiver. Each is owed like a local of its own type declared
/// where it is made (drop-semantics Requirement 4), so what the use returns never matters: an alias neither takes the
/// release nor moves it, and a relevant local is released even after an explicit <c>Drop</c>. Each evaluation of a loop's
/// condition or step is a scope of its own, so neither belongs to the statement. A payload pattern reads a Result through
/// a <c>Value</c> the source never wrote, so its subject is matched and is no receiver. A task started as an argument is
/// owed the same way, because the call leaves it to its caller (<see cref="PassedTasks"/>).
/// </summary>
internal static class FreshReceivers
{
    public static IEnumerable<Expression> In(FlowGraphs flowGraphs, Statement statement)
    {
        return statement switch
        {
            WhileStatement => [],
            ForStatement loop => loop.Initializer is { } initializer ? In(flowGraphs, initializer) : [],
            _ => Within(flowGraphs, statement),
        };
    }

    public static IEnumerable<Expression> Within(FlowGraphs flowGraphs, object root)
    {
        var found = new List<Expression>();
        Collect(flowGraphs, root, found);
        return found.Distinct<Expression>(ReferenceEqualityComparer.Instance);
    }

    public static IEnumerable<Expression> At(FlowGraphs flowGraphs, object node)
    {
        var receiver = node switch
        {
            MemberAccessExpression access when !ReadsPattern(access) => access.Receiver,
            IndexExpression element => element.Receiver,
            FunctionReferenceExpression function => function.Receiver,
            MethodGroupExpression group => group.Receiver,
            ExtensionPropertyAccessExpression property => property.Receiver,
            CloneExpression copy when flowGraphs.Check()?.RunsClone(copy) == true => copy.Source,
            _ => null,
        };

        return (receiver is null ? [] : Fresh(flowGraphs, receiver)).Concat(PassedTasks.StartedFor(flowGraphs, node).Select(passed => passed.Argument));
    }

    private static void Collect(FlowGraphs flowGraphs, object node, List<Expression> found)
    {
        if(node is Block or LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true })
        {
            return;
        }

        var made = node is IndexExpression element ? element.Receiver : null;
        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            Collect(flowGraphs, child, found);
            if(ReferenceEquals(child, made))
            {
                found.AddRange(At(flowGraphs, node));
            }
        }

        if(made is null)
        {
            found.AddRange(At(flowGraphs, node));
        }
    }

    private static bool ReadsPattern(MemberAccessExpression access)
    {
        return ReferenceEquals(access.Node, access.Receiver.Node) && ResultPatterns.Matched(access) is not null;
    }

    private static IEnumerable<Expression> Fresh(FlowGraphs flowGraphs, Expression value)
    {
        var made = Operands.Unwrapped(value);
        return made switch
        {
            SwitchExpression or CoalesceExpression => Operands.Selected(made).SelectMany(value => Fresh(flowGraphs, value)),
            ResultConstructionExpression construction => Fresh(flowGraphs, construction.Payload),
            ResultIdentityExpression identity => Fresh(flowGraphs, identity.Operand),
            ResultPropagationExpression propagation when !HeldOperands.IsFreshElement(flowGraphs, propagation) => Fresh(flowGraphs, propagation.Operand),
            _ when LocalLifetimes.IsRelevant(flowGraphs, made.Type) => IsMade(flowGraphs, made) ? [made] : [],
            _ => LocalLifetimes.IsRelevant(flowGraphs, value.Type) && IsMade(flowGraphs, made) ? [value] : [],
        };
    }

    private static bool IsMade(FlowGraphs flowGraphs, Expression value)
    {
        return EndedValues.IsTemporary(value) || value is ArrayLiteralExpression or DefaultExpression or ReplaceExpression { DisplacesLoan: false }
            || YieldedReads.Yields(flowGraphs, value);
    }
}