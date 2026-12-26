namespace Mist.Lowering;

/// <summary>
/// A step of a lowered body. Statements run in order; the only control flow is the structured kinds here.
/// </summary>
internal abstract class LoweredStatement(object? origin)
{
    /// <summary>
    /// The bound node this came from.
    /// </summary>
    public object? Origin { get; } = origin;
}

internal sealed class LoweredBlock(object? origin) : LoweredStatement(origin)
{
    public List<LoweredStatement> Statements { get; } = [];
}

/// <summary>
/// Brings a local into being for the rest of the enclosing block, holding the operation's value when there is one.
/// </summary>
internal sealed class Declare(object? origin, LoweredLocal local, Operation? initial) : LoweredStatement(origin)
{
    public LoweredLocal Local { get; } = local;

    public Operation? Initial { get; } = initial;
}

internal sealed class Store(object? origin, Place target, Operand value) : LoweredStatement(origin)
{
    public Place Target { get; } = target;

    public Operand Value { get; } = value;
}

/// <summary>
/// Runs an operation for what it does, dropping its value.
/// </summary>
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

/// <summary>
/// Repeats its body until a <see cref="Break"/> or a <see cref="Return"/> leaves it. Every loop of the source becomes
/// this, with its condition as a branch inside.
/// </summary>
internal sealed class Loop(object? origin, LoweredBlock body) : LoweredStatement(origin)
{
    public LoweredBlock Body { get; } = body;
}

/// <summary>
/// Leaves the nearest enclosing <see cref="Loop"/>.
/// </summary>
internal sealed class Break(object? origin) : LoweredStatement(origin);

/// <summary>
/// Starts the next round of the nearest enclosing <see cref="Loop"/>.
/// </summary>
internal sealed class Continue(object? origin) : LoweredStatement(origin);

/// <summary>
/// Control never arrives here: the analysis proved the branches before it cover every case.
/// </summary>
internal sealed class Unreachable(object? origin) : LoweredStatement(origin);

internal sealed class Return(object? origin, Operand? value) : LoweredStatement(origin)
{
    public Operand? Value { get; } = value;
}

/// <summary>
/// Ends the life of the value the local holds, running whatever its type runs at the end. The lowering writes one on
/// every path that leaves the local's scope while it still owns its value.
/// </summary>
internal sealed class Release(object? origin, LoweredLocal local) : LoweredStatement(origin)
{
    public LoweredLocal Local { get; } = local;
}

/// <summary>
/// The stretch of a block during which a local holds an owned value: from its declaration to the end of the block. The
/// life of what the local holds ends when control leaves the stretch by any way, a failure passing through included,
/// which separate <see cref="Release"/> statements on the ordinary ways out cannot say.
/// </summary>
internal sealed class Held(object? origin, LoweredLocal local, LoweredBlock during) : LoweredStatement(origin)
{
    public LoweredLocal Local { get; } = local;

    public LoweredBlock During { get; } = during;
}

/// <summary>
/// Waits for a started piece of work to finish. Control may leave the body here and come back.
/// </summary>
internal sealed class Suspend(object? origin, Operand awaited, LoweredLocal? result) : LoweredStatement(origin)
{
    public Operand Awaited { get; } = awaited;

    public LoweredLocal? Result { get; } = result;
}