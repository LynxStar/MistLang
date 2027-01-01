using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct HandoffSource(Expression Value)
{
    public bool IsSelection => Operands.Alternatives(Operands.Unwrapped(Value)) is not null;

    public IEnumerable<Expression> Leaves => Operands.Selected(Value);

    public IEnumerable<Expression> Payloads => Operands.SelectedPayloads(Value);

    public HandoffSource Taken(FlowGraphs graphs)
    {
        return new(HandoffValues.Payload(graphs, Value));
    }
}

internal static class HandoffValues
{
    public static Expression Payload(FlowGraphs graphs, Expression source)
    {
        return Operands.Unwrapped(CloneCalls.Taken(graphs, source)) switch
        {
            ResultConstructionExpression construction => Payload(graphs, construction.Payload),
            ResultIdentityExpression identity => Payload(graphs, identity.Operand),
            var bare => bare,
        };
    }

    public static IEnumerable<Expression> Elements(FlowGraphs graphs, Expression source)
    {
        return Leaves(graphs, source, tuple: true).Select(part => part.Value);
    }

    private static IEnumerable<(Expression Value, Expression? Selection)> Leaves(
        FlowGraphs graphs, Expression source, bool tuple, Expression? selection = null)
    {
        var value = tuple ? Payload(graphs, source) : selection is null ? Operands.Unwrapped(CloneCalls.Taken(graphs, source)) : source;
        if(value is ResultConstructionExpression or ResultIdentityExpression
            && (LocalLifetimes.IsTracked(graphs, value.Type) || LocalLifetimes.IsRelevant(graphs, value.Type)))
        {
            value = Payload(graphs, value);
        }

        if(tuple && value is ResultPropagationExpression propagation
            && Payload(graphs, propagation.Operand) is var selected && Operands.Alternatives(selected) is not null)
        {
            value = selected;
        }

        var input = new HandoffSource(value);
        return input.IsSelection
            ? input.Leaves.SelectMany(leaf => Leaves(graphs, leaf, tuple, value))
            : [(value, selection)];
    }

    public static IEnumerable<Expression> Held(FlowGraphs graphs, Expression source, bool tuple)
    {
        if(tuple && LocalLifetimes.IsRelevant(graphs, source.Type))
        {
            return Elements(graphs, source).Where(leaf => HeldOperands.IsFreshElement(graphs, leaf));
        }

        return Leaves(graphs, source, tuple: false).SelectMany(held);

        IEnumerable<Expression> held((Expression Value, Expression? Selection) part)
        {
            var (leaf, selection) = part;
            if(FreshRelevant(graphs, leaf) || (selection is null ? FreshLinear(graphs, leaf) : Temporary(graphs, leaf)))
            {
                return [leaf];
            }

            return selection is not null && leaf is LocalReferenceExpression ? PatternBindings.YieldedOwners(graphs, selection, leaf) : [];
        }
    }

    private static bool Temporary(FlowGraphs graphs, Expression value)
    {
        return (Operands.Unwrapped(value) is ArrayLiteralExpression && LocalLifetimes.IsTracked(graphs, value.Type))
            || PatternBindings.Temporary(graphs, value);
    }

    internal static bool FreshRelevant(FlowGraphs graphs, Expression value)
    {
        return LocalLifetimes.EntersRelevant(graphs, value.Type) && (EndedValues.IsTemporary(value) || value is ArrayLiteralExpression or DefaultExpression);
    }

    private static bool FreshLinear(FlowGraphs graphs, Expression leaf, bool loan = false, bool byLocation = false)
    {
        return LocalLifetimes.IsTracked(graphs, leaf.Type) && leaf switch
        {
            InvocationExpression { Method.ReturnsWholeLoan: true } => false,
            InvocationExpression call => loan ? !byLocation || call.Signature?.Modifiers.IsRef != true : call.Signature?.Modifiers.IsRef == false,
            NewExpression or CloneExpression or ArrayLiteralExpression => true,
            ReplaceExpression replace => loan && !replace.DisplacesLoan,
            CompoundAssignmentExpression compound => byLocation && StorageLocations.NotALocation(SourceWrite.Of(compound).Target) is not null,
            _ => loan && LentValues.IsConversionCall(leaf),
        };
    }

    public static IEnumerable<Expression> Receiver(FlowGraphs graphs, Expression source)
    {
        var input = new HandoffSource(source);
        if(!input.IsSelection)
        {
            return held(source) ? [source] : [];
        }

        return input.Leaves.SelectMany<Expression, Expression>(leaf =>
            held(leaf) ? [leaf] : PatternBindings.YieldedOwners(graphs, source, leaf))
            .Concat(PatternBindings.LentTemporaries(graphs, source));

        bool held(Expression value)
        {
            return Temporary(graphs, value) && (Operands.Unwrapped(value) is not ResultPropagationExpression propagation
                || LentValues.ResultCarrierOf(graphs, propagation) is not null);
        }
    }

    public static IEnumerable<Expression> Argument(FlowGraphs graphs, Expression source, bool byLocation)
    {
        return PatternBindings.YieldedBy(graphs, source)
            .Concat(Fresh(graphs, source, byLocation, yieldedOwners: true))
            .Concat(PatternBindings.LentTemporaries(graphs, source)).Distinct();
    }

    public static IEnumerable<Expression> Fresh(FlowGraphs graphs, Expression source, bool byLocation = false, bool yieldedOwners = false)
    {
        return new HandoffSource(source).Payloads.SelectMany<Expression, Expression>(leaf =>
            FreshLinear(graphs, leaf, loan: true, byLocation) ? [leaf] : yieldedOwners ? PatternBindings.YieldedOwners(graphs, source, leaf) : []);
    }
}