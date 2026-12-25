using Storm.Runtime;

namespace Mist.ProgramModel.Model.Statements;

internal sealed class BreakStatement : Statement
{
    public SyntaxNode? Node { get; init; }
}