using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructWritesTests
{
    private readonly IMistType integer = new HandBuiltModel().Type("Int32");
    private readonly StructType structure = Struct("Q");
    private readonly StructType inner = Struct("I");
    private readonly ClassType shared = Class("Cnt");

    [Theory]
    [InlineData("n = 1", true)]
    [InlineData("Up()", true)]
    [InlineData("this.Up()", true)]
    [InlineData("Id(Up())", true)]
    [InlineData("Twice()", true)]
    [InlineData("I.Up()", true)]
    [InlineData("I.Tick", true)]
    [InlineData("I[0]", true)]
    [InlineData("Put(ref n)", true)]
    [InlineData("Unknown()", true)]
    [InlineData("n", false)]
    [InlineData("Id(n)", false)]
    [InlineData("Look()", false)]
    [InlineData("Around()", false)]
    [InlineData("I.t", false)]
    [InlineData("C.v = 1", false)]
    [InlineData("C.Tick", false)]
    public void AGetterWritesItsStructOnlyWhereItReachesTheStructsOwnStorage(string body, bool writes)
    {
        var n = Field(structure, "n", integer);
        var i = Read(Field(structure, "I", inner));
        var c = Read(Field(structure, "C", shared));
        var t = Field(inner, "t", integer);
        var v = Field(shared, "v", integer);
        var up = Method(structure, "Up", Store(Read(n)));
        var around = new Method("Around", integer, [], default) { DeclaringType = structure, Body = Block() };
        around.Body.Statements = [Return(Call(around))];
        var program = Class("Program");
        var id = Method(program, "Id", null, new Parameter("x", integer));
        var put = Method(program, "Put", null, new Parameter("x", integer, new ParameterModifier(false, true, default, ByRefDirection.Ref)));

        Expression value = body switch
        {
            "n = 1" => Store(Read(n)),
            "Up()" => Call(up),
            "this.Up()" => Call(up, new ThisExpression(Node(), structure)),
            "Id(Up())" => Call(id, null, Call(up)),
            "Twice()" => Call(Method(structure, "Twice", Call(up))),
            "I.Up()" => Call(Method(inner, "Up", Store(Read(t))), i),
            "I.Tick" => Access(i, Getter(inner, Store(Read(t)))),
            "I[0]" => new IndexExpression(Node(), i, Literal(integer, 0), integer)
            {
                Indexer = new Indexer(integer, [new Parameter("at", integer)], default) { DeclaringType = inner, Getter = Getter(inner, Store(Read(t))).Getter },
            },
            "Put(ref n)" => Call(put, null, Read(n)),
            "Unknown()" => Call(Method(structure, "Unknown", null)),
            "n" => Read(n),
            "Id(n)" => Call(id, null, Read(n)),
            "Look()" => Call(Method(structure, "Look", Read(n))),
            "Around()" => Call(around),
            "I.t" => Access(i, t),
            "C.v = 1" => Store(Access(c, v)),
            _ => Access(c, Getter(shared, Store(Read(v)))),
        };

        Assert.Equal(writes, StructWrites.ByGetter(Getter(structure, value)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAbstractMemberMayBeFilledByOneThatWritesItsStruct(bool promises)
    {
        var modifiers = new MemberModifiers { IsReadonly = promises };
        var counter = new AbstractType("ICounter", "Probe", new Scope(null), null, null);
        var property = new Property("Tick", integer, modifiers) { DeclaringType = counter, Getter = new PropertyAccessor() };
        var indexer = new Indexer(integer, [new Parameter("at", integer)], modifiers) { DeclaringType = counter, Getter = new PropertyAccessor() };

        Assert.Equal(!promises, StructWrites.ByMember(property));
        Assert.Equal(!promises, StructWrites.ByMember(indexer));
    }

    private static Field Field(MemberType owner, string name, IMistType type)
    {
        return new Field(name, type, default, default) { DeclaringType = owner };
    }

    private static FieldReferenceExpression Read(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }

    private static MemberAccessExpression Access(Expression receiver, Property property)
    {
        return new MemberAccessExpression(Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private AssignmentExpression Store(Expression target)
    {
        return new AssignmentExpression(Node(), target, Literal(integer, 1), integer);
    }

    private ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, integer);
    }

    private Property Getter(MemberType owner, Expression value)
    {
        return new Property("Tick", integer, default) { DeclaringType = owner, Getter = new PropertyAccessor { Body = Block(Return(value)) } };
    }

    private Method Method(MemberType owner, string name, Expression? value, params Parameter[] parameters)
    {
        return new Method(name, integer, [.. parameters], new MemberModifiers { IsStatic = owner.Name == "Program" })
        {
            DeclaringType = owner,
            Body = value is null ? null : Block(Return(value)),
        };
    }

    private InvocationExpression Call(Method method, Expression? receiver = null, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, integer, member: new MethodGroupResult([method]));
        return new InvocationExpression(Node(), callee, arguments, integer, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}