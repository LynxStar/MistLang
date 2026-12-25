using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// A braced body lifted into a task: <c>async { ... }</c>, or <c>async valuetask { ... }</c> where the
/// hint names which task. The block's own <c>return</c> statements say what the task produces, exactly
/// as a lambda's do.
/// </summary>
internal sealed class AsyncBlockExpression(
    SyntaxNode node, Block body, IMistType type, bool isValueTask) : Expression(node)
{
    public Block Body { get; } = body;

    public bool IsValueTask { get; } = isValueTask;

    public bool IsTargetTyped { get; init; }

    public override IMistType Type { get; } = type;
}