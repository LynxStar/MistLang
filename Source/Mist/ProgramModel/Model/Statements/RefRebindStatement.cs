using Mist.ProgramModel.Model.Expressions;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Statements;

internal sealed class RefRebindStatement(SyntaxNode node, Expression target, Expression source) : Statement
{
    public SyntaxNode Node { get; } = node;

    public Expression Target { get; } = target;

    public Expression Source { get; } = source;

    public LocalVariable? Local => Target is LocalReferenceExpression { Local: { IsRef: true, Parameter: null } local } ? local : null;
}