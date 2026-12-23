using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DelegateInvocationEmissionTests
{
    [Theory]
    [InlineData(ByRefDirection.None, "callback(value)")]
    [InlineData(ByRefDirection.Ref, "callback(ref value)")]
    [InlineData(ByRefDirection.In, "callback(in value)")]
    [InlineData(ByRefDirection.Out, "callback(out value)")]
    public void AValueCallSpellsTheProjectedInvokePassingDirection(ByRefDirection direction, string expected)
    {
        var integer = Type("Int32", "Standard");
        var nominal = Type("Callback", "Fixture");
        var parameter = new Parameter("value", integer,
            new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, OwnershipKind.Unrestricted, direction));
        var invoke = new Method("Invoke", integer, [parameter], new MemberModifiers { IsClrProjected = true });
        var call = new InvocationExpression(null!, Local("callback", nominal), [Local("value", integer)], integer, null, [integer])
        {
            InvokeMethod = invoke,
        };

        Assert.Null(call.Method);
        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.Equal("Fixture.Callback", TypeNameEmitter.Emit(call.Receiver.Type));
    }

    [Theory]
    [InlineData(false, "((System.Func<int, int>)((int x) => x))(value)")]
    [InlineData(true, "((System.Func<int, int>)(static (int x) => x))(value)")]
    public void AnInvokedLambdaIsCastToItsDelegateTypeBeforeItsArguments(bool isStatic, string expected)
    {
        var integer = Type("Int32", "Standard");
        var parameter = new LocalVariable("x", integer);
        var lambda = new LambdaExpression(null!, [parameter], new LocalReferenceExpression(null!, parameter), null, isStatic,
            new FunctionType([integer], integer));
        var call = new InvocationExpression(null!, lambda, [Local("value", integer)], integer, null, [integer]);

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Fact]
    public void GenericInvokeCoercionUsesTheClosedArgumentTarget()
    {
        var integer = Type("Int32", "Standard");
        var predicate = Type("Predicate", "Fixture");
        predicate.BaseType = Type("MulticastDelegate", "System");
        var parameter = new TypeParameter("T", 0, new Scope(null), predicate);
        predicate.TypeParametersList.Add(parameter);
        predicate.MethodsList.Add(new Method("Invoke", integer, [new Parameter("input", parameter)], default));
        var open = new ConstructedType(predicate, [parameter]);
        var closed = new ConstructedType(predicate, [integer]);
        var invoke = new Method("Invoke", integer, [new Parameter("handler", open)], new MemberModifiers { IsClrProjected = true });
        var function = new FunctionType([integer], integer);
        var call = new InvocationExpression(null!, Local("callback", Type("Callback", "Fixture")), [Local("handler", function)], integer, null, [closed])
        {
            InvokeMethod = invoke,
        };

        Assert.Equal("callback(new Fixture.Predicate<int>((handler).Invoke))", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("func value", "source.Keep(new Fixture.Predicate(handler.Invoke))")]
    [InlineData("the delegate itself", "source.Keep(handler)")]
    [InlineData("switch over func values", "source.Keep(value switch { var _ => new Fixture.Predicate(handler.Invoke) })")]
    public void AFunctionValueEntersAClrDelegateParameterThroughItsConstruction(string argument, string expected)
    {
        var integer = Type("Int32", "Standard");
        var predicate = Type("Predicate", "Fixture");
        var element = new TypeParameter("T", 0, new Scope(null), null);
        var open = new FunctionType([element], integer, clrDelegateType: predicate);
        var closed = new FunctionType([integer], integer, clrDelegateType: predicate);
        var handler = Local("handler", argument == "the delegate itself" ? closed : new FunctionType([integer], integer));
        Expression passed = argument == "switch over func values"
            ? new SwitchExpression(null!, Local("value", integer), [new SwitchArm(null!, new CatchAllPattern(null!, integer, null), null, handler)], closed)
            : handler;
        var source = Type("Source", "Fixture");
        var keep = new Method("Keep", integer, [new Parameter("match", open)], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = source };
        var call = new InvocationExpression(null!, new MemberAccessExpression(null!, Local("source", source), "Keep", integer, member: new MethodGroupResult([keep])), [passed], integer, keep, [closed]);

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false, "(value, new Fixture.Predicate((handler).Invoke))")]
    [InlineData(true, "(value, (value, new Fixture.Predicate((handler).Invoke)))")]
    public void ADelegateTupleSlotUsesScalarConstruction(bool nested, string expected)
    {
        var integer = Type("Int32", "Standard");
        var predicate = Type("Predicate", "Fixture");
        predicate.BaseType = Type("MulticastDelegate", "System");
        predicate.MethodsList.Add(new Method("Invoke", integer, [new Parameter("input", integer)], default));
        var function = new FunctionType([integer], integer);
        var literal = Tuple(Local("value", integer), Local("handler", function));
        var target = new TupleType([integer, predicate]);
        if(nested)
        {
            literal = Tuple(Local("value", integer), literal);
            target = new TupleType([integer, target]);
        }

        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(literal, target, writer, new DiagnosticBag());

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("func value", "new Fixture.Predicate(handler.Invoke)")]
    [InlineData("switch over func values", "value switch { var _ => new Fixture.Predicate(handler.Invoke) }")]
    [InlineData("the delegate itself", "handler")]
    [InlineData("the delegate a CLR member answers", "handler")]
    [InlineData("the delegate into a func", "new System.Func<int, int>(handler.Invoke)")]
    [InlineData("the delegate into what a CLR member takes", "handler")]
    public void AFunctionValueEntersADelegateSlotThroughItsConstruction(string shape, string expected)
    {
        var integer = Type("Int32", "Standard");
        var predicate = Type("Predicate", "Fixture");
        predicate.BaseType = Type("MulticastDelegate", "System");
        predicate.MethodsList.Add(new Method("Invoke", integer, [new Parameter("input", integer)], default));
        var function = new FunctionType([integer], integer);
        var remembered = new FunctionType([integer], integer, clrDelegateType: predicate);
        var handler = Local("handler", shape switch
        {
            "func value" or "switch over func values" => function,
            "the delegate a CLR member answers" => remembered,
            _ => predicate,
        });
        Expression value = shape == "switch over func values"
            ? new SwitchExpression(null!, Local("value", integer), [new SwitchArm(null!, new CatchAllPattern(null!, integer, null), null, handler)], predicate)
            : handler;
        IMistType slot = shape switch
        {
            "the delegate into a func" => function,
            "the delegate into what a CLR member takes" => remembered,
            _ => predicate,
        };

        var writer = new CSharpWriter();
        BodyEmitter.EmitEntering(value, slot, writer, new DiagnosticBag());

        Assert.Equal(expected, writer.ToString());
    }

    private static TupleLiteralExpression Tuple(Expression first, Expression second)
    {
        return new TupleLiteralExpression(null!, [first, second], [null, null], new TupleType([first.Type, second.Type]));
    }

    private static ClassType Type(string name, string namespaceName)
    {
        return new ClassType(name, namespaceName, null, null, null) { Assembly = MistAssembly.Ambient };
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(null!, new LocalVariable(name, type));
    }
}