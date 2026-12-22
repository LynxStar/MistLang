using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// <c>slot =: value</c>, yielding the slot's old value. A take, <c>a := b</c>, is bound as the assignment of
/// <c>b =: default</c> to <c>a</c>, and a take into a new local as that local's initializer; <see cref="IsTake"/>
/// marks the replace a take stands on, whose <see cref="Value"/> is the source's default rather than anything
/// written.
/// </summary>
internal sealed class ReplaceExpression(SyntaxNode node, Expression slot, Expression value, IMistType type, bool isTake = false) : Expression(node)
{
    public Expression Slot { get; } = slot;

    public Expression Value { get; } = value;

    public bool IsTake { get; } = isTake;

    public bool DisplacesLoan => !IsTake && BorrowedElements.DisplacedLoan(Slot) is not null;

    public override IMistType Type { get; } = type;
}