using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

// Keep the written target for diagnostics. Storage strips a spread, and Leaves splits a refused tuple for recovery.
internal readonly record struct SourceWrite(Expression Site, WriteKind Kind, Expression Target, Expression Value,
    Expression? OldRead = null, Expression? Peer = null, WriteResult Result = WriteResult.New)
{
    public bool Recovery => Site is AssignmentExpression && Target is TupleLiteralExpression;
    public bool Coalescing => Kind == WriteKind.Coalescing;
    public bool Exchange => Kind is WriteKind.Swap or WriteKind.Replace or WriteKind.TakeSource;
    public Expression Storage => Site is AssignmentExpression && Target is SpreadExpression spread ? spread.Operand : Target;
    public Expression Operand => Site is CompoundAssignmentExpression compound ? compound.Value : Value;
    public IReadOnlyList<Expression> Operands => [Target, Operand];
    public AccessorSlot TargetSlot => AccessorSlot.Of(Target);
    public SourceAccess Destination => SourceAccess.Of(Storage, Direction);
    public AccessDirection Direction => OldRead is null ? AccessDirection.Write : AccessDirection.ReadWrite;

    public Expression Computed(CompoundAssignments compounds)
    {
        return Site is CompoundAssignmentExpression compound ? compounds.LongForm(compound).Value : Value;
    }

    public static SourceWrite Of(AssignmentExpression assignment)
    {
        var target = assignment.Target;
        var take = TakeOf(assignment);
        var kind = assignment.IsCoalescing ? WriteKind.Coalescing : take is null ? WriteKind.Assign : WriteKind.TakeDestination;
        return new(assignment, kind, target, assignment.Value, assignment.IsCoalescing ? target : null,
            take?.Slot, assignment.IsCoalescing ? WriteResult.PresentOrNew : WriteResult.New);
    }

    public static SourceWrite Of(CompoundAssignmentExpression compound)
    {
        return new(compound, WriteKind.Compound, compound.Target, compound, compound.TargetRead,
            Result: compound.IncrementForm == IncrementForm.Postfix ? WriteResult.Old : WriteResult.New);
    }

    public static SourceWrite Of(ReplaceExpression replace)
    {
        return new(replace, replace.IsTake ? WriteKind.TakeSource : WriteKind.Replace,
            replace.Slot, replace.Value, replace.Slot, Result: WriteResult.Old);
    }

    public static Expression? Yielded(object node)
    {
        return node switch
        {
            AssignmentExpression assignment when !assignment.IsCoalescing => Of(assignment).Value,
            ReplaceExpression replace => Of(replace).OldRead,
            _ => null,
        };
    }

    public static SourceWrite? Update(object? node)
    {
        return node switch
        {
            AssignmentExpression assignment => Of(assignment),
            CompoundAssignmentExpression compound => Of(compound),
            _ => null,
        };
    }

    public static SourceWrite? Assignment(object? node)
    {
        return node is AssignmentExpression assignment ? Of(assignment) : null;
    }

    public static bool IsTarget(object? node, object child)
    {
        return node is not null && Direct(node).Any(write => ReferenceEquals(write.Target, child));
    }

    public static (Expression Left, Expression Right) Sides(SwapExpression swap)
    {
        return (swap.Left, swap.Right);
    }

    public static IReadOnlyList<SourceWrite> Exchanges(object node)
    {
        return node switch
        {
            SwapExpression swap => Swap(swap),
            ReplaceExpression replace => [Of(replace)],
            _ => [],
        };
    }

    private static IReadOnlyList<SourceWrite> Swap(SwapExpression swap)
    {
        var (left, right) = Sides(swap);
        return [side(left, right), side(right, left)];

        SourceWrite side(Expression target, Expression peer)
        {
            return new(swap, WriteKind.Swap, target, peer, target, peer, WriteResult.None);
        }
    }

    public static IReadOnlyList<SourceWrite> Direct(object node)
    {
        return Update(node) is { } update ? [update] : Exchanges(node);
    }

    public static IEnumerable<SourceWrite> Leaves(object node)
    {
        if(node is AssignmentExpression { Target: TupleLiteralExpression } assignment)
        {
            var write = Of(assignment);
            return Deconstructions.Pairs(assignment).Select(pair => write with
            {
                Target = pair.Target,
                Value = pair.Value,
                OldRead = write.Coalescing ? pair.Target : null,
            });
        }

        return Direct(node);
    }

    public static IEnumerable<(Expression Target, Expression Value)> Stores(object node)
    {
        return Leaves(node).Select(write => (write.Storage, write.Value));
    }

    public static IEnumerable<Expression> Targets(object node)
    {
        return Leaves(node).Select(write => write.Target);
    }

    public static IEnumerable<Expression> Exchanged(object node)
    {
        return Exchanges(node).Select(write => write.Target);
    }

    public static IEnumerable<(Expression Target, Expression Value)> ExchangePairs(object node)
    {
        return Exchanges(node).Select(write => (write.Target, write.Value));
    }

    public static ReplaceExpression? TakeOf(AssignmentExpression assignment)
    {
        return Taken(assignment.Value);
    }

    public static ReplaceExpression? Taken(Expression value)
    {
        return Unconverted(value) is ReplaceExpression { IsTake: true } take ? take : null;
    }

    private static Expression Unconverted(Expression value)
    {
        return value is ImplicitConversionExpression conversion ? Unconverted(conversion.Operand) : value;
    }

    public static void Record(Dictionary<object, Expression> assignedBy, object node, bool includeSpread)
    {
        foreach(var write in Direct(node))
        {
            assignedBy[write.Target] = write.Site;
            if(includeSpread && write.Storage != write.Target)
            {
                assignedBy[write.Storage] = write.Site;
            }
        }
    }

    public static AccessDirection Access(Expression site)
    {
        return Update(site)?.Direction ?? AccessDirection.ReadWrite;
    }
}