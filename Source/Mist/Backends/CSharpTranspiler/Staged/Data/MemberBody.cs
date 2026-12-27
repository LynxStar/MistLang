using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    public static Method Entry(Method method, MistAssembly project, IMistType integer)
    {
        var owner = new ClassType("__MistEntry", "", null, null, null)
        {
            Assembly = project,
            Modifiers = method.Modifiers,
        };
        var main = new Method(method.Name, integer, method.ParametersList, method.Modifiers)
        {
            DeclaringType = owner,
            Body = method.Body,
            IsTopLevelProgram = true,
        };
        owner.MethodsList.Add(main);
        return main;
    }

    public static MethodKey Initializer(EnumMember member, EnumType owner)
    {
        return Initializer(member, member.Name, owner.UnderlyingType!, member.Value, null, owner)
            ?? throw new UnsupportedConstructException($"missing initializer for {owner.Name}.{member.Name}");
    }

    public static MethodKey Initializer(DefaultValueEntry entry, IMistType owner, IMistType type)
    {
        return Initializer(entry, entry.FieldName, type, entry.Value, (MemberType)TypeClasses.Declaration(owner), owner)!;
    }

    public static MethodKey? Initializer(Field field, IMistType owner)
    {
        var value = field.Initializer;
        if(value is null && field.Modifiers.IsStatic && field.Type is ConstructedType { Definition: StructType structure }
            && structure.TypeParametersList.Any(slot => slot.IsDependent))
        {
            value = new DefaultExpression(field.DeclarationNode ?? new BlockNode(), field.Type);
        }

        return Initializer(field, field.Name, field.Type, value, field.DeclaringType, owner);
    }

    private static MethodKey? Initializer(object origin, string name, IMistType type, Expression? value, MemberType? declaring, IMistType owner)
    {
        if(value is null)
        {
            return null;
        }

        var modifiers = new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Internal };
        var method = new MemberBody(origin, $"Initialize_{name}", type, modifiers)
        {
            DeclaringType = declaring,
            Body = Returning(value, type, name),
        };
        return new MethodKey(method, owner, []);
    }

    public static MethodKey ValueSlot(TypeParameter slot, IMistType owner)
    {
        var method = new MemberBody(slot, $"Read_{slot.Name}", slot.Domain!, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = (MemberType)slot.DeclaringType!,
            Body = new Block(new BlockNode()),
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