using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class CloneFragments
{
    public static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    public CloneFragments()
    {
        Clonable = new AbstractType("IClonable<>", "Standard", new Scope(null), null, null);
        var t = new TypeParameter("T", 0, Clonable.Scope, Clonable);
        Clonable.TypeParametersList.Add(t);
        Slot = new Method("Clone", t, [], Public) { DeclaringType = Clonable };
        Clonable.MethodsList.Add(Slot);
        Int = new StructType("Int32", "Standard", new Scope(null), null, null);
        Probe = HandBuiltModel.Class("Probe");
    }

    public HandBuiltModel Model { get; } = new();

    public AbstractType Clonable { get; }

    public Method Slot { get; }

    public StructType Int { get; }

    public ClassType Probe { get; }

    public static ClassType Class(string name, bool owned = false, SubstructuralDiscipline discipline = SubstructuralDiscipline.None)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
        {
            Modifiers = Public with { IsOwned = owned, Discipline = discipline },
        };
        _ = Constructor(type);
        return type;
    }

    public ConstructedType ClonableOf(IMistType type)
    {
        return Model.Interner.GetOrCreateConstructedType(Clonable, [type]);
    }

    public static Constructor Constructor(ConcreteType owner)
    {
        var constructor = new Constructor(owner.Name, owner, [], Public) { DeclaringType = owner, Body = HandBuiltModel.Block() };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    public static Method Method(MemberType owner, string name, IMistType returns, Block? body, MemberModifiers? modifiers = null, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers ?? Public) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    public static Method Clone(ConcreteType owner, params Statement[] body)
    {
        return Method(owner, "Clone", owner, HandBuiltModel.Block(body));
    }

    public static CastOperator CopyConversion(ConcreteType owner, MistType source, MistType target, bool isImplicit)
    {
        var copy = new CastOperator(target, new Parameter("value", source), isImplicit, Public with { IsStatic = true })
        {
            DeclaringType = owner,
            CopiesClone = true,
        };
        owner.CastOperatorsList.Add(copy);
        return copy;
    }

    public static NewExpression New(ConcreteType type)
    {
        return new NewExpression(HandBuiltModel.Node(), type, [], type.ConstructorsList[0], [], []);
    }

    public static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    public static InvocationExpression Call(Method method, Expression? receiver, int offset, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(HandBuiltModel.Node(), method)
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(offset), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    public static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }
}