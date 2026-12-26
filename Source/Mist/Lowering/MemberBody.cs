using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed class MemberBody(object origin, string name, IMistType result, MemberModifiers modifiers)
    : Method(name, result, [], modifiers)
{
    public object Origin { get; } = origin;

    public static MethodKey Getter(Property property, IMistType owner)
    {
        if(property is not { Getter: { } getter, Setter: null, UsesBackingField: false, IsSupplied: false })
        {
            throw new UnsupportedConstructException($"property {property.Name} without a standalone getter");
        }

        var method = new MemberBody(property, property.Name, property.Type, property.Modifiers)
        {
            DeclaringType = property.DeclaringType,
            Body = getter.IsAuto || (property.DeclaringType is AbstractType && getter.Body is null && getter.ExpressionBody is null)
                ? null : getter.Body ?? Returning(getter.ExpressionBody, property.Type, property.Name),
        };
        return new MethodKey(method, TypeClasses.Unaliased(owner), []);
    }

    public static MethodKey? Initializer(Field field, IMistType owner)
    {
        return Initializer(field, field.Name, field.Type, field.Initializer, field.DeclaringType, owner);
    }

    public static MethodKey? Initializer(Property property, IMistType owner)
    {
        return Initializer(property.Getter!, property.Name, property.Type, property.Initializer, property.DeclaringType, owner);
    }

    private static MethodKey? Initializer(object origin, string name, IMistType type, Expression? value, MemberType? declaring, IMistType owner)
    {
        if(value is null)
        {
            return null;
        }

        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Private };
        var method = new MemberBody(origin, $"Initialize_{name}", type, modifiers)
        {
            DeclaringType = declaring,
            Body = Returning(value, type, name),
        };
        return new MethodKey(method, owner, []);
    }

    public static MethodKey Routine(IMistType owner, IMistType unit)
    {
        var declaring = (MemberType)TypeClasses.Declaration(owner);
        var method = new MemberBody(declaring, "ReleaseChain", unit, new MemberModifiers { Accessibility = Accessibility.Internal })
        {
            DeclaringType = declaring,
            Body = new Block(new BlockNode()),
        };
        return new MethodKey(method, TypeClasses.Unaliased(owner), []);
    }

    private static Block Returning(Expression? value, IMistType type, string name)
    {
        if(value is null)
        {
            throw new UnsupportedConstructException($"missing body for {name}");
        }

        return new Block(new BlockNode()) { Statements = [new ReturnStatement(value, type)] };
    }
}