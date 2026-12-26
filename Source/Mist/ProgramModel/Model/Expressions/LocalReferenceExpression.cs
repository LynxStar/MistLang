using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// An operator may close a tuple position for this reference alone. Only a flow narrowing after <c>??=</c>
/// needs a proof that the optional local still holds a value.
/// </summary>
internal sealed class LocalReferenceExpression(SyntaxNode node, LocalVariable local, IMistType? narrowed = null, IMistType? element = null) : Expression(node)
{
    public LocalVariable Local { get; } = local;

    public override IMistType Type { get; } = narrowed ?? element ?? local.Type;

    public bool IsNarrowed { get; } = narrowed is not null && !ReferenceEquals(narrowed, local.Type);
}