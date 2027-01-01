using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed class Attempt(object origin, Operand function, IReadOnlyList<Operand> arguments, IMistType type) : Operation(origin, type)
{
    public bool Awaits { get; init; }

    public Operand Function { get; } = function;

    public IReadOnlyList<Operand> Arguments { get; } = arguments;
}