namespace Mist.Backends.CSharpTranspiler.Staged.Data;

/// <summary>
/// Reads one body's steps without entering the functions it makes: a function is its own body, with its own waits and
/// its own locals. <see cref="Functions"/> names them so a caller can walk each in turn.
/// </summary>
internal static class StepWalk
{
    public static IEnumerable<LoweredStatement> Statements(LoweredStatement? statement)
    {
        if(statement is null)
        {
            return [];
        }

        var nested = statement switch
        {
            LoweredBlock block => block.Statements.SelectMany(Statements),
            Branch branch => Statements(branch.Then).Concat(Statements(branch.Otherwise)),
            Loop loop => Statements(loop.Body),
            OnExit held => Statements(held.During).Concat(Statements(held.Cleanup)),
            Release release => Statements(release.Action),
            _ => [],
        };
        return nested.Prepend(statement);
    }

    public static IReadOnlyList<LoweredBlock> Blocks(LoweredStatement statement)
    {
        return statement switch
        {
            LoweredBlock block => [block],
            Branch { Otherwise: { } otherwise } branch => [branch.Then, otherwise],
            Branch branch => [branch.Then],
            Loop loop => [loop.Body],
            OnExit held => [held.During, held.Cleanup],
            Release release => [release.Action],
            _ => [],
        };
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