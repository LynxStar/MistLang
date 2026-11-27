using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// An inserted copy at an owned position: either a whole-type Clone or a struct construction that
/// copies only its owned objects. The distinction is observable because plain fields may still share.
/// A clone the binder could not decide is pending, and <see cref="ProgramAnalysis.LocalOwnership.Applies"/> decides it.
/// </summary>
internal sealed class CloneExpression(SyntaxNode node, Expression source, bool copiesOwnedFields = false) : Expression(node)
{
    public Expression Source { get; } = source;

    public bool CopiesOwnedFields { get; } = copiesOwnedFields;

    public LocalVariable? PendingInto { get; init; }

    public LocalVariable? PendingFrom { get; init; }

    public bool IsPending => PendingInto is not null || PendingFrom is not null;

    public bool IsElided { get; internal set; }

    public override IMistType Type { get; } = source.Type;
}