using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class HeldOperandLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AFreshOperandIsHeldUntilTheLastLaterOperandThatMayThrowHasRun(string taker)
    {
        var fresh = f.New(1);
        var (statement, later) = Taking(taker, fresh, mayThrow: true);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal([new LifetimeMark(fresh, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Empty(plan.MarksAfter(fresh));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AFreshOperandNoLaterOperandCanAbandonIsNotHeld(string taker)
    {
        var fresh = f.New(1);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Taking(taker, fresh, mayThrow: false).Statement));

        Assert.False(plan.HoldsOperand(fresh));
    }

    [Theory]
    [InlineData("direct", true)]
    [InlineData("direct", false)]
    [InlineData("switch", true)]
    [InlineData("coalesce", true)]
    public void AnOwnedArrayLiteralIsHeldAsAWholeOnlyAcrossALaterExit(string selection, bool propagates)
    {
        var array = Literal(f.New(1), f.New(2));
        var argument = selection switch
        {
            "direct" => array,
            "switch" => f.Selected("switch", array, Ref(f.Local("other", array.Type))),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), Ref(f.Local("optional", new UnionType([array.Type, f.Void]))), array, array.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(selection)),
        };
        var take = new Method("TakeArray", f.Void,
            [new Parameter("items", array.Type, new ParameterModifier(false, false, OwnershipKind.Owned)), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var shapes = new ResultModel();
        var result = shapes.Result(shapes.Integer, shapes.Text);
        Expression later = propagates ? shapes.Propagate(Ref(f.Local("outcome", result)), result) : HandBuiltModel.Literal(f.Int32, 2);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(f.Call(take, argument, later))));

        Assert.Equal(propagates, plan.HoldsOperand(array));
        Assert.False(plan.HoldsOperand(array.Elements[1]));
        Assert.Equal(propagates ? [new LifetimeMark(array, Owned: false, AtArgument: true)] : [], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("made", true)]
    [InlineData("made", false)]
    [InlineData("returned", true)]
    [InlineData("default", true)]
    [InlineData("default", false)]
    [InlineData("wrapped", true)]
    [InlineData("wrapped", false)]
    [InlineData("wrappedSelection", true)]
    [InlineData("selectedWrapper", true)]
    [InlineData("selectedWrapper", false)]
    [InlineData("nestedWrapper", true)]
    [InlineData("array", true)]
    [InlineData("selected", true)]
    [InlineData("propagated", true)]
    [InlineData("propagated", false)]
    public void AFreshRelevantArgumentIsHeldOnlyAcrossALaterExit(string made, bool propagates)
    {
        var shapes = new ResultModel();
        var fresh = FreshRelevant(made, shapes);
        var later = Later(shapes, propagates);
        var argument = Argument(made, fresh, shapes);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(f.Call(Keeping(argument.Type), argument, later))));

        Assert.Equal(propagates, plan.HoldsOperand(fresh));
        Assert.Equal(propagates ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(later, atArgument: true));
        Assert.All(BodyWalker.DescendantsAndSelf(argument).OfType<Expression>(), part => Assert.Empty(plan.MarksAfter(part)));
    }

    [Theory]
    [InlineData("argument", true)]
    [InlineData("argument", false)]
    [InlineData("entry", true)]
    [InlineData("entry", false)]
    public void AFreshRelevantValueOfAConstructionIsHeldOnlyWhereALaterEntryPropagates(string position, bool propagates)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1, f.Shared);
        var count = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Count", Later(shapes, propagates), f.Int32);
        var field = new Field("Kept", f.Shared, default, default) { DeclaringType = f.Box };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, fresh, f.Shared, member: new FieldResult(field, f.Box, []));
        var constructor = new Constructor("Box", f.Box, [new Parameter("s", f.Shared)], default) { DeclaringType = f.Box };
        var creation = position == "argument"
            ? new NewExpression(HandBuiltModel.Node(), f.Box, [fresh], constructor, [count], [f.Shared])
            : new NewExpression(HandBuiltModel.Node(), f.Box, [], null, [entry, count], []);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(creation)));

        Assert.Equal(propagates, plan.HoldsOperand(fresh));
        Assert.Equal(propagates ? [new LifetimeMark(fresh, Owned: false, AtArgument: true)] : [], plan.MarksAfter(fresh, atArgument: true));
    }

    [Theory]
    [InlineData("propagated")]
    [InlineData("default")]
    public void ARelevantValueIsHeldBeforeTheLaterOperandCanLeave(string made)
    {
        var shapes = new ResultModel();
        var fresh = FreshRelevant(made, shapes);
        var later = Later(shapes, propagates: true);
        var body = HandBuiltModel.Block(Run(f.Call(Keeping(fresh.Type), fresh, later)));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(fresh);
        plan.HoldOperand(fresh);
        plan.Enter(fresh, Holding.Unowned);
        plan.Owe(fresh);
        plan.Mark(later, fresh, owned: false, atArgument: true);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(body);

        var held = emitted.IndexOf("MistOwnership.Taken(", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < emitted.LastIndexOf(".IsSuccess", StringComparison.Ordinal), emitted);
    }

    [Theory]
    [InlineData("made")]
    [InlineData("propagated")]
    public void AFreshRelevantReceiverIsReleasedByItsStatementOnceEvenWhenAnArgumentPropagates(string made)
    {
        var shapes = new ResultModel();
        var fresh = FreshRelevant(made, shapes);
        var count = new Method("Count", f.Int32, [new Parameter("n", f.Int32)], default) { DeclaringType = f.Shared };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), fresh, count.Name, f.Int32);
        var body = HandBuiltModel.Block(Run(new InvocationExpression(HandBuiltModel.Node(), callee, [Later(shapes, propagates: true)], f.Int32, count, [f.Int32])));
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>()));

        var emitted = Emitted(body);

        var held = emitted.IndexOf("MistOwnership.Taken(", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < emitted.LastIndexOf(".IsSuccess", StringComparison.Ordinal), emitted);
        Assert.True(emitted.IndexOf("finally", StringComparison.Ordinal) < emitted.IndexOf(".Drop();", StringComparison.Ordinal), emitted);
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData(nameof(ReceiverCarry.None), "Drop Risky")]
    [InlineData(nameof(ReceiverCarry.Scope), "Risky Drop")]
    [InlineData(nameof(ReceiverCarry.Beyond), "Risky")]
    public void AReceiverBehindARefLocalIsReleasedWhereItsPlanSays(string carry, string order)
    {
        var fresh = f.New(1, f.Shared);
        var field = new Field("V", f.Int32, default, default) { DeclaringType = f.Shared };
        var part = new MemberAccessExpression(HandBuiltModel.Node(), fresh, field.Name, f.Int32, member: new FieldResult(field, f.Shared, []));
        var body = HandBuiltModel.Block(Declare(new LocalVariable("r", f.Int32) { IsRef = true }, part), Run(f.Call(f.Risky)));
        using var active = LifetimeLowering.Enter(new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>())
        {
            Carried = new Dictionary<Expression, ReceiverCarry> { [fresh] = Enum.Parse<ReceiverCarry>(carry) },
        });

        var emitted = Emitted(body);

        var risky = emitted.IndexOf("Risky(", StringComparison.Ordinal);
        Assert.Equal(order.StartsWith("Drop", StringComparison.Ordinal), emitted[..risky].Contains(".Drop();", StringComparison.Ordinal));
        Assert.Equal(order != "Risky", emitted[risky..].Contains(".Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("plain", "Equals(answer, held)")]
    [InlineData("interface", "Equals(answer, held)")]
    [InlineData("array", "Exists(answer, ")]
    [InlineData("tuple", "Equals(answer.Item2, held)")]
    [InlineData("nested", "Equals(item0.Item2, held)")]
    [InlineData("interface result", "Equals(answer.Value.Payload, held)")]
    [InlineData("optional", "Equals(answer, held)")]
    [InlineData("result", "Equals(answer.Value.Payload, held)")]
    [InlineData("part", ", ref ")]
    public void AReceiverTheCallMayAnswerWithIsHeldAcrossItsArgumentsAndTakenOnlyByThatAnswer(string returned, string taken)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1, f.Shared);
        var contract = new AbstractType("ILook", "Probe", null, null, null);
        var type = returned switch
        {
            "interface" => contract,
            "array" => new ConstructedType(f.Model.Type("Array<,>"), [contract]),
            "tuple" => new TupleType([f.Int32, contract]),
            "nested" => new ConstructedType(f.Model.Type("Array<,>"), [new TupleType([f.Int32, contract])]),
            "interface result" => shapes.Result(contract, shapes.Text),
            "optional" => new UnionType([f.Shared, f.Void]),
            "result" => shapes.Result(f.Shared, shapes.Text),
            _ => (IMistType)f.Shared,
        };
        var next = new Method("Next", type, [new Parameter("n", f.Int32)], default) { DeclaringType = f.Shared };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), fresh, next.Name, type);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [Later(shapes, propagates: true)], type, next, [f.Int32]);
        var body = HandBuiltModel.Block(Declare(f.Local("kept", type), call));
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.AnswerWith(call, new ReceiverAnswer([fresh], type, returned == "part" ? ReceiverReach.Part : ReceiverReach.Whole));
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(body);

        var held = emitted.IndexOf("MistOwnership.Taken(", StringComparison.Ordinal);
        Assert.True(held >= 0 && held < emitted.IndexOf(".IsSuccess", StringComparison.Ordinal), emitted);
        var answered = emitted.IndexOf(returned == "part" ? "MistOwnership.Handed(" : "MistOwnership.Answered(", StringComparison.Ordinal);
        Assert.True(answered > held && emitted.IndexOf(taken, answered, StringComparison.Ordinal) > answered, emitted);
    }

    [Fact]
    public void AFreshOperandLentToAFrozenParameterIsNotHeldAsAHandedOne()
    {
        var fresh = f.New(1);
        var glance = new Method("Glance", f.Void,
            [new Parameter("t", f.Token, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Frozen)), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var call = f.Call(glance, fresh, f.Call(f.Risky));
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(call)));

        Assert.False(plan.HoldsOperand(fresh));
        Assert.Empty(HeldOperands.Of(call));
    }

    [Fact]
    public void AFreshLeafOfASelectionIsHeldAndANamedOneStaysItsOwners()
    {
        var fresh = f.New(1);
        var spare = Ref(f.Local("spare", new UnionType([f.Token, f.Void])));
        var later = f.Call(f.Risky);
        var call = f.Call(f.Pair, new CoalesceExpression(HandBuiltModel.Node(), spare, fresh, f.Token), later);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Run(call)));

        Assert.Equal([fresh], HeldOperands.Of(call));
        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal([new LifetimeMark(fresh, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void EachFreshLeafOfASwitchIsHeldUntilTheLastLaterOperandThatMayThrowHasRun(string taker)
    {
        var first = f.New(1);
        var second = f.New(2);
        var (statement, later) = Taking(taker, f.Selected("switch", first, second), mayThrow: true);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(first));
        Assert.True(plan.HoldsOperand(second));
        Assert.Equal(
            [new LifetimeMark(first, Owned: false, AtArgument: true), new LifetimeMark(second, Owned: false, AtArgument: true)],
            plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void AnOnlyArmsOwnBindingIsHeldWhereTheArmYieldsIt(string taker)
    {
        var binding = f.Local("selected", ownership: OwnershipKind.Owned);
        var yielded = Ref(binding);
        var single = new SwitchExpression(HandBuiltModel.Node(), f.New(1),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, binding), null, yielded)], f.Token);
        var (statement, later) = Taking(taker, single, mayThrow: true);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(yielded));
        Assert.Equal([new LifetimeMark(yielded, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData("call")]
    [InlineData("construction")]
    [InlineData("array")]
    [InlineData("deconstruction")]
    public void TheHeldOperandIsReleasedByItsStatementUnlessTheLaterOperandHandsItOn(string taker)
    {
        var body = HandBuiltModel.Block(Taking(taker, f.New(1), mayThrow: true).Statement);
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(body));

        var emitted = Emitted(body);

        var made = emitted.IndexOf("MistOwnership.Taken(__e1 = new Token(1), ref __e2)", StringComparison.Ordinal);
        var handed = emitted.IndexOf("(), ref __e2)", StringComparison.Ordinal);
        var release = emitted.IndexOf("finally\n{\n    if (__e2)\n    {\n        __e1.Drop();", StringComparison.Ordinal);
        Assert.True(made >= 0 && made < handed && handed < release, emitted);
        Assert.Contains("MistOwnership.Handed", emitted[made..handed], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStackOnlyOperandIsHeldOnlyWhereNothingSuspendsWhileItIsHeld(bool suspends)
    {
        var make = new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var keep = new Method("Keep", f.Void, [new Parameter("lease", f.Lease), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var fresh = f.Call(make);
        Expression later = suspends ? Drop(f.Local("pending", f.Task)) : f.Call(f.Risky);
        var body = HandBuiltModel.Block(Run(f.Call(keep, fresh, later)));
        var plan = LocalLifetimes.Plan(body);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(body);

        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal(!suspends, emitted.Contains(".Drop();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("statement")]
    [InlineData("return")]
    [InlineData("declaration")]
    [InlineData("condition")]
    public void AStackOnlyOperandOfASuspendingBodyIsHeldForItsOwnExpression(string holder)
    {
        var make = new Method("MakeLease", f.Lease, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var keep = new Method("Keep", f.Boolean, [new Parameter("lease", f.Lease), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var call = f.Call(keep, f.Call(make), f.Call(f.Risky));
        Statement first = holder switch
        {
            "statement" => Run(call),
            "return" => new ReturnStatement(call, f.Boolean, false),
            "declaration" => Declare(f.Local("kept", f.Boolean), call),
            _ => new IfStatement(call, HandBuiltModel.Block(Run(Drop(f.Local("inner", f.Task)))), null),
        };
        var body = HandBuiltModel.Block(first, Run(Drop(f.Local("pending", f.Task))));
        using var active = LifetimeLowering.Enter(LocalLifetimes.Plan(body));

        var emitted = "";
        BodyEmitter.WithCleanupAwaits(asynchronous: true, body, () => emitted = Emitted(body));

        var ended = emitted.IndexOf(".Drop();", StringComparison.Ordinal);
        Assert.True(ended >= 0 && ended < emitted.IndexOf("await ", StringComparison.Ordinal), emitted);
        Assert.Equal(1, emitted.Split(".Drop();").Length - 1);
    }

    [Fact]
    public void ANamedLocalStoredInAnArrayIsHandedOnAtTheLastElementThatMayThrow()
    {
        var t = f.Local("t");
        var later = f.Call(f.Make);
        var body = HandBuiltModel.Block(Declare(t, f.New(1)), Run(f.Call(f.Risky)), Declare(f.Local("all", Array()), Literal(Ref(t), later)));
        var plan = LocalLifetimes.Plan(body);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(body);

        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
        Assert.Contains("{ t, MistOwnership.Handed<Token>(Sink.Make(), ref __e1) }", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ANamedLocalDeconstructedFromATupleIsHandedOnAtTheLastElementThatMayThrow()
    {
        var t = f.Local("t");
        var element = Ref(t);
        var later = f.Call(f.Risky);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)),
            new TupleDeconstructionStatement([f.Local("kept"), f.Local("n", f.Int32)], f.Tuple(element, later))));

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(t));
        Assert.Empty(plan.MarksAfter(element));
        Assert.Equal([new LifetimeMark(t, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCallerOwesAHeldOperandsDropAtItsExitOnlyWhereItHoldsOne(bool mayThrow)
    {
        var fresh = f.New(1);
        var body = HandBuiltModel.Block(Taking("call", fresh, mayThrow).Statement);

        var exits = PurityJudge.ExitDrops(body, member: null).ToList();

        Assert.Equal(mayThrow ? ["held operand"] : [], exits.Select(exit => exit.Name));
        Assert.All(exits, exit => Assert.Same(fresh.Node, exit.At));
    }

    private Expression FreshRelevant(string made, ResultModel shapes)
    {
        return made switch
        {
            "default" => new DefaultExpression(HandBuiltModel.Node(), f.RelevantStruct("S")),
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [f.New(1, f.Shared)], new ConstructedType(f.Model.Type("Array<,>"), [f.Shared])),
            "propagated" => shapes.Propagate(Ref(f.Local("made", shapes.Result(f.Shared, shapes.Text))), shapes.Result(shapes.Integer, shapes.Text)),
            _ => f.New(1, f.Shared),
        };
    }

    private Expression Argument(string made, Expression fresh, ResultModel shapes)
    {
        return made switch
        {
            "selected" => selectValue(fresh),
            "wrapped" => wrap(fresh),
            "wrappedSelection" => wrap(selectValue(fresh)),
            "selectedWrapper" => selectValue(wrap(fresh)),
            "nestedWrapper" => selectValue(selectValue(wrap(fresh))),
            _ => fresh,
        };

        Expression selectValue(Expression value)
        {
            return f.Selected("switch", value, Ref(f.Local("other", value.Type)));
        }

        Expression wrap(Expression value)
        {
            return new ResultConstructionExpression(HandBuiltModel.Node(), value, shapes.Result(value.Type, shapes.Text), ResultCase.Success);
        }
    }

    private Expression Later(ResultModel shapes, bool propagates)
    {
        var result = shapes.Result(shapes.Integer, shapes.Text);
        return propagates ? shapes.Propagate(Ref(f.Local("outcome", result)), result) : HandBuiltModel.Literal(f.Int32, 2);
    }

    private Method Keeping(IMistType type)
    {
        return new Method("Keep", f.Void, [new Parameter("s", type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private (Statement Statement, Expression Later) Taking(string taker, Expression fresh, bool mayThrow)
    {
        var box = HandBuiltModel.Class("Crate");
        var constructor = new Constructor("Crate", box, [new Parameter("t", f.Token), new Parameter("n", f.Int32)], default) { DeclaringType = box };
        var number = mayThrow ? f.Call(f.Risky) : (Expression)HandBuiltModel.Literal(f.Int32, 2);
        var token = mayThrow ? f.Call(f.Make) : (Expression)Ref(f.Local("spare"));
        return taker switch
        {
            "call" => (Run(f.Call(f.Pair, fresh, number)), number),
            "construction" => (Run(new NewExpression(HandBuiltModel.Node(), box, [fresh, number], constructor, [], [f.Token, f.Int32])), number),
            "array" => (Declare(f.Local("all", Array()), Literal(fresh, token)), token),
            _ => (new TupleDeconstructionStatement([f.Local("kept"), f.Local("n", f.Int32)], f.Tuple(fresh, number)), number),
        };
    }

    private ConstructedType Array()
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
    }

    private ArrayLiteralExpression Literal(params Expression[] elements)
    {
        return new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, elements, Array());
    }
}