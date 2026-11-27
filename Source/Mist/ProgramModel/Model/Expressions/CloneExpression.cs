using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// An inserted copy at an owned position: either a whole-type Clone or a struct construction that
/// copies only its owned objects. The distinction is observable because plain fields may still share.
/// A clone the binder could not decide is pending: Stage 5 applies it only where the local it fills
/// is inferred owned and its source does not already own the value (ownership-v3 Requirement 6.5).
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