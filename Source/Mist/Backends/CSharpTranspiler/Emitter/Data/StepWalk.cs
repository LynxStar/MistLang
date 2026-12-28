namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

/// <summary>
/// Reads one body's steps without entering the functions it makes: a function is its own body, with its own waits and
/// its own locals. <see cref="Functions"/> names them so a caller can walk each in turn.
/// </summary>
internal static class StepWalk
{
    public static IEnumerable<LoweredStatement> Statements(LoweredStatement? statement)
    {
        var steps = new List<LoweredStatement>();
        if(statement is not null)
        {
            _ = Walk(statement, steps, static (step, list, _) => list.Add(step));
        }

        return steps;
    }

    public static LoweredBlock Rewrite(LoweredBlock block, Func<LoweredStatement, LoweredStatement> rewrite)
    {
        return (LoweredBlock)Walk<object?>(block, null, rewrite: rewrite);
    }

    public static void Visit<T>(LoweredBlock block, T scope, Action<LoweredStatement, T, int> visit,
        Func<T, LoweredStatement, LoweredBlock, int?, T>? enter = null, Action<T, LoweredStatement, T>? leave = null)
    {
        _ = Walk(block, scope, (step, current, index) =>
        {
            if(index is { } position)
            {
                visit(step, current, position);
            }
        }, enter, leave);
    }

    private static LoweredStatement Walk<T>(LoweredStatement root, T scope,
        Action<LoweredStatement, T, int?>? visit = null,
        Func<T, LoweredStatement, LoweredBlock, int?, T>? enter = null,
        Action<T, LoweredStatement, T>? leave = null,
        Func<LoweredStatement, LoweredStatement>? rewrite = null)
    {
        LoweredBlock nested(T outer, LoweredStatement parent, LoweredBlock block, int? index)
        {
            var inner = enter is null ? outer : enter(outer, parent, block, index);
            if(parent != block)
            {
                visit?.Invoke(block, inner, null);
            }

            var copy = rewrite is null ? null : new LoweredBlock(block.Origin);
            for(var i = 0; i < block.Statements.Count; i++)
            {
                var child = walk(block.Statements[i], inner, i);
                copy?.Statements.Add(child);
            }

            leave?.Invoke(outer, parent, inner);
            return copy ?? block;
        }

        LoweredStatement walk(LoweredStatement step, T current, int? index)
        {
            visit?.Invoke(step, current, index);
            LoweredBlock child(LoweredBlock block)
            {
                return nested(current, step, block, index);
            }

            switch(step)
            {
                case LoweredBlock block:
                    return child(block);

                case Branch branch:
                    var positive = child(branch.Then);
                    var negative = branch.Otherwise is null ? null : child(branch.Otherwise);
                    return rewrite is null ? branch : new Branch(branch.Origin, branch.Condition, positive, negative);

                case Loop loop:
                    var body = child(loop.Body);
                    return rewrite is null ? loop : new Loop(loop.Origin, body) { FinishOnFailure = loop.FinishOnFailure };

                case OnExit held:
                    var during = child(held.During);
                    var cleanup = child(held.Cleanup);
                    return rewrite is null ? held : new OnExit(held.Origin!, during, cleanup);

                case Release release:
                    var action = child(release.Action);
                    return rewrite is null ? release : new Release(release.Origin!, release.Target, action);

                default:
                    return rewrite is null ? step : rewrite(step);
            }
        }

        return walk(root, scope, null);
    }

    public static Operation? OperationOf(LoweredStatement statement)
    {
        return statement switch
        {
            Declare declare => declare.Initial,
            Evaluate evaluate => evaluate.Operation,
            Suspend wait => wait.Work,
            _ => null,
        };
    }

    public static LoweredLocal? Declared(LoweredStatement statement)
    {
        return statement switch
        {
            Declare declare => declare.Local,
            Suspend wait => wait.Result,
            _ => null,
        };
    }

    public static IEnumerable<LoweredFunction> Functions(LoweredBlock block)
    {
        return Statements(block).Select(OperationOf).Select(FunctionOf).OfType<LoweredFunction>();
    }

    public static LoweredFunction? FunctionOf(Operation? operation)
    {
        return operation switch
        {
            MakeFunction made => made.Function,
            Start started => started.Work,
            _ => null,
        };
    }

    public static IEnumerable<Operand> Operands(LoweredStatement statement)
    {
        var direct = statement switch
        {
            Store store => [store.Target, store.Value],
            Branch branch => [branch.Condition],
            Return { Value: { } value } => [value],
            Release release => [release.Target],
            DelegateConstruction chain => chain.Arguments.Select(argument => argument.Value),
            _ => [],
        };
        return direct.Concat(DirectOperands(OperationOf(statement)) ?? []).OfType<Operand>().SelectMany(Parts);
    }

    public static IEnumerable<LoweredLocal> Locals(LoweredStatement statement)
    {
        var read = Operands(statement).Select(LocalOf).OfType<LoweredLocal>();
        return FunctionOf(OperationOf(statement)) is { } function ? read.Concat(function.Captures) : read;
    }

    public static IEnumerable<Operand>? DirectOperands(Operation? operation)
    {
        return operation switch
        {
            null or StorageDefault or MakeFunction or Start => [],
            Copy copy => [copy.Value],
            Read read => [read.Place],
            UnaryOperation unary => [unary.Operand],
            BinaryOperation binary => [binary.Left, binary.Right],
            Call call => call.Arguments.Select(argument => argument.Value).Prepend(call.Receiver).OfType<Operand>(),
            Attempt attempt => [attempt.Function, .. attempt.Arguments],
            Invoke invoke => invoke.Arguments.Select(argument => argument.Value).Prepend(invoke.Function),
            GetProperty get => get.Receiver is { } receiver ? [receiver] : [],
            Construct construct => construct.Arguments.Select(argument => argument.Value),
            Convert convert => [convert.Value],
            Clone clone => [clone.Value],
            Test test => [test.Value],
            AllocateArray allocation => [allocation.Size],
            RangeOffset offset => [offset.Range, offset.Length],
            ArrayLength length => [length.Array],
            _ => null,
        };
    }

    public static LoweredLocal? LocalOf(Operand operand)
    {
        return operand switch
        {
            LocalValue value => value.Local,
            LocalPlace place => place.Local,
            _ => null,
        };
    }

    public static IEnumerable<Operand> Parts(Operand operand)
    {
        var parts = new List<Operand>();
        WalkParts(operand, (part, _) => parts.Add(part));
        return parts;
    }

    internal enum Part
    {
        Root,
        Holder,
        Value,
    }

    public static void WalkParts(Operand? operand, Action<Operand, Part> visit, Action<Operand>? leave = null, Part role = Part.Root)
    {
        if(operand is null)
        {
            return;
        }

        visit(operand, role);
        switch(operand)
        {
            case MemberPlace member:
                WalkParts(member.Holder, visit, leave, Part.Holder);
                break;

            case PayloadPlace payload:
                WalkParts(payload.Optional, visit, leave, Part.Holder);
                break;

            case StaticPlace storage:
                foreach(var key in storage.Keys)
                {
                    WalkParts(key, visit, leave, Part.Value);
                }

                break;

            case ElementPlace element:
                WalkParts(element.Holder, visit, leave, Part.Value);
                WalkParts(element.Index, visit, leave, Part.Value);
                break;

            case ChosenPlace chosen:
                WalkParts(chosen.Choice, visit, leave, Part.Value);
                foreach(var place in chosen.Places)
                {
                    WalkParts(place, visit, leave, Part.Holder);
                }

                break;
        }

        leave?.Invoke(operand);
    }
}