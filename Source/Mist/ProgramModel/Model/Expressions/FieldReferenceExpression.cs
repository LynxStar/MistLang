using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// A field of the enclosing type referenced by its bare name, as opposed to through an
/// explicit receiver. <c>this.field</c> binds to a <see cref="MemberAccessExpression"/>
/// over a <see cref="ThisExpression"/> instead; only the implicit form reaches here.
/// <see cref="Through"/> is the access a body bound away from that type is emitted as: the node stays the bare
/// name, so every rule judges it as it does in the type's own body.
/// </summary>
internal sealed class FieldReferenceExpression(
    SyntaxNode node,
    Field field,
    IMistType? type = null) : Expression(node)
{
    public Field Field { get; } = field;

    public IMistType? ImplicitReceiver { get; init; }

    public MemberAccessExpression? Through { get; init; }

    public override IMistType Type => type ?? Field.Type;
}