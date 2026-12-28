using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Flow;

internal enum HandoffRole
{
    Argument,
    Receiver,
    ImplicitReceiver,
    Drop,
    Entry,
    ArrayElement,
    TupleElement,
    Index,
    RepeatedIndex,
    Declaration,
    Return,
    Assignment,
    Replacement,
    TakeSource,
    ArgumentLoan,
    LocationLoan,
    ReceiverLoan,
    RetainedReceiver,
    DeclarationLoan,
}

internal sealed record ValueHandoff(object Site, Expression Value, object Recipient, HandoffRole Role, HandoffTime Time = default)
{
    public bool IsLoan => Role is HandoffRole.ArgumentLoan or HandoffRole.LocationLoan or HandoffRole.ReceiverLoan
        or HandoffRole.RetainedReceiver or HandoffRole.DeclarationLoan;

    public bool IsOperand => Role is HandoffRole.Argument or HandoffRole.Receiver or HandoffRole.Entry or HandoffRole.ArrayElement
        or HandoffRole.TupleElement or HandoffRole.Index or HandoffRole.RepeatedIndex;

    public bool Pending => IsOperand && (Time.Pending || Role == HandoffRole.RepeatedIndex);

    public bool EndsWithInitializer(IReadOnlySet<Expression> kept)
    {
        return Role == HandoffRole.ReceiverLoan && (Site is CloneExpression || !kept.Contains((Expression)Site));
    }

    public Expression Mark => Time.After ?? Value;

    public Expression? DeferredUntil => Time.Pending && Role is HandoffRole.Receiver or HandoffRole.Argument or HandoffRole.Entry ? Mark : null;

    public InvocationExpression? Call => Role == HandoffRole.Argument ? Site as InvocationExpression : null;

    public HandoffSource Source => new(Value);

    public IEnumerable<Expression> Held(FlowGraphs graphs)
    {
        if(Role == HandoffRole.RepeatedIndex)
        {
            return HandoffValues.Held(graphs, Value, tuple: false).Where(leaf => !IndexHandoffs.IsCopied(leaf.Type));
        }

        return Pending ? HandoffValues.Held(graphs, Value, Role == HandoffRole.TupleElement) : [];
    }

    public IEnumerable<Expression> Lent(FlowGraphs graphs)
    {
        return Role switch
        {
            HandoffRole.ReceiverLoan or HandoffRole.RetainedReceiver => HandoffValues.Receiver(graphs, Value),
            HandoffRole.ArgumentLoan or HandoffRole.LocationLoan => HandoffValues.Argument(graphs, Value, Role == HandoffRole.LocationLoan),
            HandoffRole.DeclarationLoan => HandoffValues.Fresh(graphs, Value),
            _ => [],
        };
    }
}

// A propagating initializer runs before construction but has no argument mark of its own.
internal readonly record struct HandoffTime(Expression? After, ObjectInitializerAssignment? Propagation)
{
    public bool Pending => LastExit is not null;

    public Expression? LastExit => Propagation?.Value ?? After;

    public static ObjectInitializerAssignment? LastPropagation(object node)
    {
        return node is NewExpression creation ? creation.Initializer.LastOrDefault(StatementExits.Propagates) : null;
    }

    public static HandoffTime In(FlowGraphs graphs, IReadOnlyList<Expression> operands, int index,
        ObjectInitializerAssignment? propagation = null, ProvenOffsets? offsets = null)
    {
        for(var last = operands.Count - 1; last > index; last--)
        {
            var later = operands[last];
            if(offsets is null ? MayThrow(graphs, later) : StatementExits.CanLeave(graphs, later, offsets))
            {
                return new(later, propagation);
            }
        }

        return new(null, propagation);
    }

    private static bool MayThrow(FlowGraphs graphs, Expression argument)
    {
        return argument switch
        {
            TupleLiteralExpression tuple => tuple.Elements.Any(element => MayThrow(graphs, element)),
            SpreadExpression spread => MayThrow(graphs, spread.Operand),
            _ => LocalLifetimes.MayThrow(graphs, argument),
        };
    }
}