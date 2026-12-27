using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed class Attempt(object origin, Operand function, IReadOnlyList<Operand> arguments, IMistType type) : Operation(origin, type)
{
    public Operand Function { get; } = function;

    public IReadOnlyList<Operand> Arguments { get; } = arguments;
}