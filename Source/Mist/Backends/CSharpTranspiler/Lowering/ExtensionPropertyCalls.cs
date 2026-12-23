using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
        if(access is not { Block: { DeclarationNode: not null } block }
            || (access.BlockClosing is null && !StructReceivers.ByLocation(access.Property)))
        {
            return null;
        }

        var property = access.Property;
        var getter = new ExtensionGetter(property, access.Type)
        {
            BlockClosing = access.BlockClosing ?? TypeSubstitution.Empty,
            ClosedBlock = access.BlockClosing is null ? null : block,
            DeclaringBlock = block,
            DeclaringType = property.DeclaringType,
            DeclarationNode = property.DeclarationNode,
        };
        var callee = new MemberAccessExpression(access.Node, access.Receiver, getter.Name, access.Type);

        return new InvocationExpression(access.Node, callee, [], access.Type, getter, []);
    }
}

internal sealed class ExtensionGetter(Property property, IMistType type) : Method($"get_{property.Name}", type, [], property.Modifiers)
{
    public Property Property { get; } = property;

    public static ExtensionGetter Declared(Property property, ExtensionBlock block)
    {
        var getter = new ExtensionGetter(property, property.Type) { DeclaringBlock = block, DeclarationNode = property.DeclarationNode };
        getter.TypeParametersList.AddRange(block.TypeParametersList);
        return getter;
    }
}