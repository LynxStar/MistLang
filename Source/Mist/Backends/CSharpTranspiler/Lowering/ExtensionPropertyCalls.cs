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

        var getter = Getter(access.Property, block, access.Type, access.BlockClosing);
        var callee = new MemberAccessExpression(access.Node, access.Receiver, getter.Name, access.Type);

        return new InvocationExpression(access.Node, callee, [], access.Type, getter, []);
    }

    public static ExtensionGetter Getter(Property property, ExtensionBlock block, IMistType type, TypeSubstitution? closing)
    {
        return new ExtensionGetter(property, type)
        {
            BlockClosing = closing ?? TypeSubstitution.Empty,
            ClosedBlock = closing is null ? null : block,
            DeclaringBlock = block,
            DeclaringType = property.DeclaringType,
            DeclarationNode = property.DeclarationNode,
            Body = property.Getter?.Body,
        };
    }
}

internal sealed class ExtensionGetter(Property property, IMistType type) : Method($"get_{property.Name}", type, [], property.Modifiers)
{
    public Property Property { get; } = property;

    public override bool Equals(object? obj)
    {
        return obj is ExtensionGetter other && ReferenceEquals(Property, other.Property);
    }

    public override int GetHashCode()
    {
        return Property.GetHashCode();
    }
}