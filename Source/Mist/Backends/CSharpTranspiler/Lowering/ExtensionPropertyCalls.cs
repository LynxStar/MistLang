using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A read of an extension property on a block its receiver closes is the call of the carrier's getter that the block's
/// methods are, closed the same way, so the block's type arguments and the slot values it carries reach the getter
/// through the one path a closed extension call takes rather than a second one that would have to agree with it.
/// </summary>
internal static class ExtensionPropertyCalls
{
    public static InvocationExpression? Getter(ExtensionPropertyAccessExpression access)
    {
        if(access is not { Block: { DeclarationNode: not null } block, BlockClosing: { } closing })
        {
            return null;
        }

        var property = access.Property;
        var getter = new Method($"get_{property.Name}", access.Type, [], property.Modifiers)
        {
            BlockClosing = closing,
            ClosedBlock = block,
            DeclaringBlock = block,
            DeclaringType = property.DeclaringType,
            DeclarationNode = property.DeclarationNode,
        };
        var callee = new MemberAccessExpression(access.Node, access.Receiver, getter.Name, access.Type);

        return new InvocationExpression(access.Node, callee, [], access.Type, getter, []);
    }
}