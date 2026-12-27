using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed partial class MemberBody(object origin, string name, IMistType result, MemberModifiers modifiers, List<Parameter>? parameters = null)
    : Method(name, result, parameters ?? [], modifiers)
{
    public object Origin { get; } = origin;

    public static MethodKey? Initializer(Field field, IMistType owner)
    {
        if(field.Initializer is not { } value)
        {
            return null;
        }

        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Private };
        var method = new MemberBody(field, $"Initialize_{field.Name}", field.Type, modifiers)
        {
            DeclaringType = field.DeclaringType,
            Body = Returning(value, field.Type, field.Name),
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

    private static Block Returning(Expression? value, IMistType type, string name, bool byReference = false)
    {
        if(value is null)
        {
            throw new UnsupportedConstructException($"missing body for {name}");
        }

        return new Block(new BlockNode()) { Statements = [new ReturnStatement(value, type, byReference)] };
    }
}