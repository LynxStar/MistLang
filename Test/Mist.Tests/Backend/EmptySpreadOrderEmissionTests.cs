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
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class EmptySpreadOrderEmissionTests
{
    private readonly StructType number = Struct("Number");
    private readonly ClassType box = Class("Box");
    private readonly LocalVariable n;
    private readonly LocalVariable b;

    public EmptySpreadOrderEmissionTests()
    {
        BodyEmitter.ResetTemporaries();
        n = new LocalVariable("n", number);
        b = new LocalVariable("b", box);
    }

    [Fact]
    public void ALocalReadBeforeAnEmptySpreadThatWritesItIsStoredFirst()
    {
        var call = Spreading(Static("Take", number), [Read(n), Read(n)], before: 1, Bump(n));

        Assert.Equal("Number __e1 = n;\nSystem.ValueTuple __e2 = Bump(ref n);\nreturn Take(__e1, n);\n", Statement(call));
    }

    [Fact]
    public void ALocalReadBeforeAnEmptySpreadThatWritesItIsHeldInline()
    {
        var call = Spreading(Static("Take", number), [Read(n), Read(n)], before: 1, Bump(n));

        Assert.Equal("(((Number)(n)) is var __e1 && ((System.ValueTuple)(Bump(ref n))) is var __e2 ? Take(__e1, n) : default!)", Text(call));
    }

    [Fact]
    public void AClassReceiverInALocalIsReadBeforeAnEmptySpreadThatReplacesIt()
    {
        var call = Spreading(On(Read(b), "Get"), [], before: 0, Bump(b));

        Assert.Equal("Box __e1 = b;\nSystem.ValueTuple __e2 = Bump(ref b);\nreturn __e1.Get();\n", Statement(call));
    }

    [Fact]
    public void AnOperandBesideACallWithAnEmptySpreadIsStoredFirst()
    {
        var sum = new BinaryExpression(Node(), Read(n), BinaryOperatorKind.Add, Spreading(Static("Zero", number), [], before: 0, Bump(n)), number);

        Assert.Equal("Number __e1 = n;\nSystem.ValueTuple __e2 = Bump(ref n);\nreturn __e1 + Zero();\n", Statement(sum));
    }

    [Fact]
    public void ACompoundTargetIsReadBeforeAnEmptySpreadInItsValue()
    {
        var value = Spreading(Static("Zero", number), [], before: 0, Bump(n));
        var update = new CompoundAssignmentExpression(Node(), Read(n), BinaryOperatorKind.Add, value, number, null, IncrementForm.None);

        Assert.Equal("return n += (((System.ValueTuple)(Bump(ref n))) is var __e1 ? Zero() : default!);\n", Statement(update));
    }

    [Fact]
    public void ACompoundTargetIsStoredFirstWhereItsValueAlsoNeedsAStatement()
    {
        var unit = new StructType("Void", "Standard", null, null, null);
        var value = Spreading(Static("Take", number), [ByRef("Poke", unit, n)], before: 1, Bump(n));
        var update = new CompoundAssignmentExpression(Node(), Read(n), BinaryOperatorKind.Add, value, number, null, IncrementForm.None);

        var text = Statement(update);

        Assert.StartsWith("var __e1 = n;\nPoke(ref n);\n", text);
        Assert.Contains("return n = (__e1 += Take(", text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATargetReturnedByReferenceIsEvaluatedOnceBeforeAnEmptySpread(bool compound)
    {
        var method = new Method("Slot", number, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var target = Invoke((new MethodReferenceExpression(Node(), method), method), []);
        var value = Spreading(Static("Zero", number), [], before: 0, Invoke(Static("None", new TupleType([])), []));
        Expression update = compound
            ? new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, value, number, null, IncrementForm.None)
            : new AssignmentExpression(Node(), target, value, number);

        var parts = Statement(update).Split("Slot()");

        Assert.Equal(2, parts.Length);
        Assert.DoesNotContain("None()", parts[0]);
        Assert.Contains("None()", parts[1]);
    }

    [Fact]
    public void ALocalReadBeforeAUnitCallThatWritesItIsStoredFirst()
    {
        var unit = new StructType("Void", "Standard", null, null, null);
        var call = Invoke(Static("Take", number), [Read(n), ByRef("Poke", unit, n), Read(n)]);

        Assert.Equal("Number __e1 = n;\nPoke(ref n);\nreturn Take(__e1, Standard.Void.Instance, n);\n", Statement(call));
    }

    [Fact]
    public void AStructFieldReceiverStaysInPlaceWhereAnEmptySpreadRunsInline()
    {
        var call = Spreading(On(Field(Read(b)), "Get"), [], before: 0, Invoke(Static("None", new TupleType([])), []));

        Assert.Equal("(((System.ValueTuple)(None())) is var __e1 ? b.Inner.Get() : default!)", Text(call));
    }

    [Fact]
    public void TheOwnerOfAStructFieldReceiverIsHeldWhereAnEmptySpreadRunsInline()
    {
        var call = Spreading(On(Field(Invoke(Static("Make", box), [])), "Get"), [], before: 0, Invoke(Static("None", new TupleType([])), []));

        Assert.Equal("(((Box)(Make())) is var __e1 && ((System.ValueTuple)(None())) is var __e2 ? __e1.Inner.Get() : default!)", Text(call));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASwitchGuardRunsAnEmptySpreadOnceBeforeTheCall(bool conditional)
    {
        var none = Invoke(Static("None", new TupleType([])), []);
        var call = conditional
            ? Spreading(On(Read(b), "Get", conditional: true), [], before: 0, none)
            : Spreading(On(Field(Read(b)), "Get"), [], before: 0, none);
        var integer = new StructType("Int32", "Standard", null, null, null);
        var guard = Invoke(Static("Check", new StructType("Boolean", "Standard", null, null, null)), [call]);
        var arms = new SwitchArm[]
        {
            new(Node(), new ComparisonPattern(Node(), integer, ComparisonKind.Equal, Literal(integer, 1L)), guard, Literal(integer, 2L)),
            new(Node(), new CatchAllPattern(Node(), integer, null), null, Literal(integer, 3L)),
        };

        var parts = Statement(new SwitchExpression(Node(), Read(new LocalVariable("one", integer)), arms, integer)).Split("None()");

        Assert.Equal(2, parts.Length);
        Assert.DoesNotContain("Get()", parts[0]);
        Assert.Contains("Get()", parts[1]);
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private static InvocationExpression Bump(LocalVariable local)
    {
        return ByRef("Bump", new TupleType([]), local);
    }

    private static InvocationExpression ByRef(string name, IMistType returns, LocalVariable local)
    {
        var slot = new Parameter("slot", local.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var method = new Method(name, returns, [slot], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), [Read(local)], returns, method, [local.Type]);
    }

    private static (Expression Callee, Method Method) Static(string name, IMistType returns)
    {
        var method = new Method(name, returns, [], new MemberModifiers { IsStatic = true });
        return (new MethodReferenceExpression(Node(), method), method);
    }

    private (Expression Callee, Method Method) On(Expression receiver, string name, bool conditional = false)
    {
        var method = new Method(name, number, [], default) { DeclaringType = receiver.Type as MemberType };
        return (new MemberAccessExpression(Node(), receiver, name, number, isConditional: conditional), method);
    }

    private MemberAccessExpression Field(Expression owner)
    {
        var inner = new Field("Inner", number, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        return new MemberAccessExpression(Node(), owner, "Inner", number, member: new FieldResult(inner, box, []));
    }

    private static InvocationExpression Invoke((Expression Callee, Method Method) target, Expression[] arguments)
    {
        return new InvocationExpression(Node(), target.Callee, arguments, target.Method.ReturnType, target.Method, null);
    }

    private static InvocationExpression Spreading((Expression Callee, Method Method) target, Expression[] arguments, int before, Expression operand)
    {
        return new InvocationExpression(Node(), target.Callee, arguments, target.Method.ReturnType, target.Method, null)
        {
            EmptySpreads = [new EmptySpread(before, new SpreadExpression(Node(), operand, new TupleType([])))],
        };
    }

    private static string Statement(Expression value)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.EmitSequenced(value, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n");
    }

    private static string Text(Expression expression)
    {
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return text;
    }
}