using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class WriteEffects
{
    public static IEnumerable<Expression> Filled(FlowStep step)
    {
        return step is { Kind: FlowStepKind.Evaluate, Node: InvocationExpression { CatchAdapter: null } or NewExpression { Initializer.Count: 0 } }
            or { Kind: FlowStepKind.Run, Node: NewExpression } ? ArgumentInput.Outputs(step.Node) : [];
    }

    public static IEnumerable<Expression> Writable(object node)
    {
        return ArgumentInput.Of(node).Where(input => input.Writable).Select(input => input.Source);
    }

    public static IEnumerable<Expression> MayOverwrite(object node)
    {
        var inputs = node switch
        {
            Expression expression => ArgumentInput.Of(expression),
            ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry => ArgumentInput.Bind([entry.Value], add.ParametersList),
            _ => [],
        };
        foreach(var input in inputs)
        {
            if(input.Formal is { } parameter && SlotBorrowArguments.IsSlotBorrow(parameter))
            {
                yield return SlotBorrowArguments.Location(input.Source);
            }
            else if(input.MayWrite)
            {
                yield return input.Source;
            }
        }
    }

    public static IEnumerable<Expression> Referents(Expression expression)
    {
        foreach(var place in Passed(expression, writable: false))
        {
            yield return place;
        }

        if(expression is InvocationExpression invocation && Operands.ReceiverOf(invocation) is { Type: StructType } receiver)
        {
            yield return receiver;
        }
    }

    public static IEnumerable<Expression> Passed(Expression expression, bool writable)
    {
        foreach(var input in ArgumentInput.Of(expression))
        {
            if(writable ? input.Writable : input.SuppliesPlace)
            {
                foreach(var place in SourcePlace.Of(input.Source).RefCall ? Referents(input.Source) : [input.Source])
                {
                    yield return place;
                }
            }
        }
    }

    public static IEnumerable<Expression> Redirected(object node)
    {
        var stores = SourceWrite.Targets(node);
        return node is Expression expression ? stores.Concat(Passed(expression, writable: true)) : stores;
    }

    public static IEnumerable<(Expression Target, Expression? Value)> Captured(object node, CompoundAssignments compounds)
    {
        if(SourceBinding.Of(node) is { BindsReference: true } binding)
        {
            return [(binding.Source, null)];
        }

        if(node is not Expression expression)
        {
            return [];
        }

        if(expression is AssignmentExpression or CompoundAssignmentExpression or SwapExpression or ReplaceExpression)
        {
            return SourceWrite.Leaves(expression).Select(write => (write.Target, (Expression?)write.Computed(compounds)));
        }

        var places = SourcePlace.Of(expression).RefCall || RefStructs.Is(expression.Type) ? Referents(expression) : Writable(expression);
        return places.Select(target => (target, (Expression?)null));
    }

    public static IEnumerable<Expression> Lent(object node, CompoundAssignments compounds)
    {
        var places = node switch
        {
            AssignmentExpression assignment => SplitTargets(assignment),
            CompoundAssignmentExpression => [],
            SwapExpression or ReplaceExpression => SourceWrite.Exchanged(node).OfType<LocalReferenceExpression>(),
            _ when SourceBinding.Exposure(node) is { } exposed => [exposed],
            _ => Captured(node, compounds).Select(store => store.Target),
        };

        return places.Concat(MayOverwrite(node));
    }

    private static IEnumerable<Expression> SplitTargets(AssignmentExpression assignment)
    {
        var targets = SourceWrite.Targets(assignment).ToArray();
        return targets.Length > 1 ? targets : [];
    }

    public static IEnumerable<(Expression Target, Expression Value)> Escaping(object node, CompoundAssignments compounds)
    {
        return SourceWrite.Direct(node).Where(write => !write.Coalescing).Select(write => (write.Target, write.Computed(compounds)));
    }
}
