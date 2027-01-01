using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

/// <summary>
/// A body that runs later than the steps around it: once per call of the value it becomes, or once as started work.
/// A capture is a local of an enclosing body named by identity, so both bodies read and write the same storage.
/// </summary>
internal sealed class LoweredFunction(
    object origin, IReadOnlyList<LoweredLocal> parameters, LoweredBlock block, IMistType result, IReadOnlyList<LoweredLocal> captures, bool waits = false)
{
    public object Origin { get; } = origin;

    public IReadOnlyList<LoweredLocal> Parameters { get; } = parameters;

    public LoweredBlock Block { get; } = block;

    public IMistType Result { get; } = result;

    public IReadOnlyList<LoweredLocal> Captures { get; } = captures;

    public bool Waits { get; } = waits;
}

internal sealed class MakeFunction(object origin, LoweredFunction function, IMistType type) : Operation(origin, type)
{
    public LoweredFunction Function { get; } = function;

    public bool Quoted { get; init; }
}

internal sealed class Start(object origin, LoweredFunction work, IMistType type) : Operation(origin, type)
{
    public LoweredFunction Work { get; } = work;
}

internal sealed class Invoke(object origin, Operand function, IReadOnlyList<LoweredArgument> arguments, IMistType type) : Operation(origin, type)
{
    public Operand Function { get; } = function;

    public IReadOnlyList<LoweredArgument> Arguments { get; } = arguments;
}