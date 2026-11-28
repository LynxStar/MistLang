using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// An inserted copy at an owned position: either a whole-type Clone or a struct construction that
/// copies only its owned objects. The distinction is observable because plain fields may still share.
/// A lifted clone copies an optional's value when it has one.
/// A clone the binder could not decide is pending, and <see cref="ProgramAnalysis.LocalOwnership.IsElided"/> answers for it.
/// </summary>
internal sealed class CloneExpression(SyntaxNode node, Expression source, bool copiesOwnedFields = false) : Expression(node)
{
    public Expression Source { get; } = source;

    public bool CopiesOwnedFields { get; } = copiesOwnedFields;

    public LocalVariable? PendingInto { get; init; }

    public LocalVariable? PendingFrom { get; init; }

    public bool PendingSelf { get; init; }

    public bool IsPending => PendingInto is not null || PendingFrom is not null || PendingSelf;

    public bool IsLifted => !CopiesOwnedFields && OptionalUnion.InnerType(Source.Type) is not null;

    public override IMistType Type { get; } = source.Type;
}