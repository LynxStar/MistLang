using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Expressions;

/// <summary>
/// Its own node rather than a <see cref="MemberAccessExpression"/> because the two do not EMIT
/// alike: this becomes a call to the carrier's generated getter with the receiver as its argument.
/// </summary>
internal sealed class ExtensionPropertyAccessExpression(
    SyntaxNode node,
    Expression receiver,
    Property property,
    string carrierName,
    IMistType type) : Expression(node), IBlockPropertyRead
{
    public Expression Receiver { get; } = receiver;

    public Property Property { get; } = property;

    public ExtensionBlock? Block { get; init; }

    IExtensionBlock? IBlockPropertyRead.ReadBlock => Block;

    public TypeSubstitution? BlockClosing { get; init; }

    public string CarrierName { get; } = carrierName;

    public override IMistType Type { get; } = type;
}