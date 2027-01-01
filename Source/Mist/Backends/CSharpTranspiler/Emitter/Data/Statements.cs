namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal abstract class LoweredStatement(object? origin)
{
    public object? Origin { get; } = origin;
}

internal sealed class LoweredBlock(object? origin) : LoweredStatement(origin)
{
    public List<LoweredStatement> Statements { get; } = [];
}

internal sealed class Declare(object? origin, LoweredLocal local, Operation? initial) : LoweredStatement(origin)
{
    public LoweredLocal Local { get; } = local;

    public Operation? Initial { get; } = initial;
}

internal sealed class Store(object? origin, Place target, Operand value) : LoweredStatement(origin)
{
    public bool Rebind { get; init; }

    public Place Target { get; } = target;

    public Operand Value { get; } = value;
}

internal sealed class Evaluate(object? origin, Operation operation) : LoweredStatement(origin)
{
    public Operation Operation { get; } = operation;
}

internal sealed class Branch(object? origin, Operand condition, LoweredBlock then, LoweredBlock? otherwise) : LoweredStatement(origin)
{
    public Operand Condition { get; } = condition;

    public LoweredBlock Then { get; } = then;

    public LoweredBlock? Otherwise { get; } = otherwise;
}

internal sealed class Loop(object? origin, LoweredBlock body) : LoweredStatement(origin)
{
    public LoweredBlock Body { get; } = body;

    public bool FinishOnFailure { get; init; }
}

internal sealed class Break(object? origin) : LoweredStatement(origin);

internal sealed class Continue(object? origin) : LoweredStatement(origin);

internal sealed class Unreachable(object? origin) : LoweredStatement(origin);

internal sealed class Return(object? origin, Operand? value) : LoweredStatement(origin)
{
    public bool ByReference { get; init; }

    public Operand? Value { get; } = value;
}

internal sealed class Release(object origin, Place target, LoweredBlock? action = null) : LoweredStatement(origin)
{
    public Place Target { get; } = target;

    public LoweredBlock Action { get; } = action ?? new LoweredBlock(origin);
}

internal sealed class OnExit(object origin, LoweredBlock during, LoweredBlock cleanup) : LoweredStatement(origin)
{
    public LoweredBlock During { get; } = during;

    public LoweredBlock Cleanup { get; } = cleanup;
}

internal sealed class Suspend(object? origin, Operation work, LoweredLocal? result) : LoweredStatement(origin)
{
    public Operation Work { get; } = work;

    public LoweredLocal? Result { get; } = result;
}

internal sealed class DelegateConstruction(MethodKey target, IReadOnlyList<LoweredArgument> arguments) : LoweredStatement(target)
{
    public MethodKey Target { get; } = target;

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}