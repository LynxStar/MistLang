using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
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
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

/// <summary>
/// Ownership-v3 Requirement 21.7 at the emitter: a named place of an Owned_Value is read when the call or the
/// store that takes it runs, calls still run in the order written, and a Copyable_Value is read where it is
/// reached. A <c>??=</c> value and the arguments of a <c>?.</c> call are ordered on the path that runs them, and
/// an operand that may be one of several places is each of them.
/// </summary>
[Trait("Tier", "2")]
public sealed class PlaceOperandOrderTests
{
    private readonly ClassType owner = Class("Program");
    private readonly ClassType gauge = OwnedClass("Gauge");
    private readonly ClassType holder = OwnedClass("Holder");
    private readonly StructType number = new("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    private readonly StructType spot = Struct("Spot");
    private readonly HandBuiltModel model = new();
    private readonly Field level;
    private readonly Field inner;
    private readonly Field count;
    private readonly Field at;
    private readonly LocalVariable h;
    private readonly LocalVariable g;

    public PlaceOperandOrderTests()
    {
        level = Add(gauge, "V", number);
        at = Add(gauge, "At", spot);
        inner = Add(holder, "Inner", gauge);
        count = Add(holder, "Count", number);
        h = new LocalVariable("h", holder);
        g = new LocalVariable("g", gauge);
    }

    [Fact]
    public void AnArgumentThatCanReplaceAnEarlierFieldPlaceIsComputedFirst()
    {
        var show = Call("Show", number, Member(Ref(h), inner), Call("Tune", number, Ref(h)));

        Assert.Equal("""
            int __e1 = Tune(h);
            Show(h.Inner, __e1);
            """.ReplaceLineEndings("\n"), Emit(show));
    }

    [Fact]
    public void ALocalPlaceIsReadAfterTheArgumentThatBorrowsItsSlot()
    {
        var show = Call("Show", number, Ref(g), Renew());

        Assert.Equal("""
            int __e1 = Renew(ref g);
            Show(g, __e1);
            """.ReplaceLineEndings("\n"), Emit(show));
    }

    [Fact]
    public void AReceiverPlaceIsReadAfterItsArgument()
    {
        var set = new Method("Set", number, [new Parameter("value", number)], default) { DeclaringType = gauge };
        var call = new InvocationExpression(Node(), new MemberAccessExpression(Node(), Member(Ref(h), inner), set.Name, number),
            [Call("Tune", number, Ref(h))], number, set, [number]);

        Assert.Equal("""
            int __e1 = Tune(h);
            h.Inner.Set(__e1);
            """.ReplaceLineEndings("\n"), Emit(call));
    }

    [Fact]
    public void AStoreLooksItsTargetUpAfterItsValueHasRun()
    {
        var target = Member(Member(Ref(h), inner), level);
        var store = new AssignmentExpression(Node(), target, Call("Tune", number, Ref(h)), number);

        Assert.Equal("""
            int __e1 = Tune(h);
            h.Inner.V = __e1;
            """.ReplaceLineEndings("\n"), Emit(store));
    }

    [Fact]
    public void ACompoundStoreReadsItsCopyableTargetWhereReachedAndLooksItUpAgain()
    {
        var target = Member(Member(Ref(h), inner), level);
        var update = new CompoundAssignmentExpression(Node(), target, BinaryOperatorKind.Add, Call("Tune", number, Ref(h)), number, null, IncrementForm.None);

        Assert.Equal("""
            var __e1 = h.Inner.V;
            int __e2 = Tune(h);
            h.Inner.V = (__e1 += __e2);
            """.ReplaceLineEndings("\n"), Emit(update));
    }

    [Fact]
    public void CallsStillRunInTheOrderWrittenAndACopyIsReadWhereItIsReached()
    {
        var n = new LocalReferenceExpression(Node(), new LocalVariable("n", number));
        var mix = Call("Mix", number, n, Call("First", number), Ref(g), Renew(), Call("Last", number));

        Assert.Equal("""
            int __e1 = n;
            int __e2 = First();
            int __e3 = Renew(ref g);
            Mix(__e1, __e2, g, __e3, Last());
            """.ReplaceLineEndings("\n"), Emit(mix));
    }

    [Fact]
    public void APlaceReachedThroughThisWaitsForAnyLaterCall()
    {
        var self = new ThisExpression(Node(), holder);
        var store = new AssignmentExpression(Node(), Member(Member(self, inner), level), Call("Other", number), number);

        Assert.Equal("""
            int __e1 = Other();
            this.Inner.V = __e1;
            """.ReplaceLineEndings("\n"), Emit(store));
    }

    [Fact]
    public void APlaceInstalledInContextWaitsForACallThatDoesNotNameIt()
    {
        var show = Call("Show", number, Member(Ref(h), inner), Call("Other", number));
        var body = Block(new WithBlockStatement(Ref(h), Block(new ExpressionStatement(show))));

        using var entered = UnitHoisting.Enter(body);
        using var plan = UnitHoisting.Plan(show);

        Assert.Same(show.Arguments[1], Assert.Single(plan.Steps).Expression);
    }

    [Fact]
    public void ACallThatDoesNotNameTheLocalLeavesItsPlaceWhereWritten()
    {
        using var plan = UnitHoisting.Plan(Call("Show", number, Member(Ref(h), inner), Call("Other", number)));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void ACopyableValueReadFromAnOwnedValueStaysWhereWritten()
    {
        using var plan = UnitHoisting.Plan(Call("Take", number, Member(Ref(h), count), Call("Tune", number, Ref(h))));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void ALaterOperandThatRunsNoMemberLeavesThePlaceWhereWritten()
    {
        using var plan = UnitHoisting.Plan(Call("Show", number, Member(Ref(h), inner), Member(Ref(h), count)));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void AMemberThatCannotChangeAStructHeldInAFieldLeavesItWhereWritten()
    {
        var read = new Method("Read", number, [new Parameter("ignored", number)], new MemberModifiers { IsReadonly = true }) { DeclaringType = spot };

        using var plan = UnitHoisting.Plan(On(Member(Member(Ref(h), inner), at), read, number, Call("Tune", number, Ref(h))));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void AMemberThatCanChangeAStructHeldInAFieldRunsOnThePlaceItsCallFinds()
    {
        var move = new Method("Move", number, [new Parameter("by", number)], default) { DeclaringType = spot };

        Assert.Equal("""
            int __e1 = Tune(h);
            h.Inner.At.Move(__e1);
            """.ReplaceLineEndings("\n"), Emit(On(Member(Member(Ref(h), inner), at), move, number, Call("Tune", number, Ref(h)))));
    }

    [Fact]
    public void AStructReadByItsMemberIsReachedBeforeALaterPlaceWaits()
    {
        var taken = new List<Parameter> { new("gauge", gauge), new("ignored", number) };
        var weigh = new Method("Weigh", number, taken, new MemberModifiers { IsReadonly = true }) { DeclaringType = spot };

        Assert.Equal("""
            Gauge __e1 = h.Inner;
            int __e2 = Renew(ref g);
            __e1.At.Weigh(g, __e2);
            """.ReplaceLineEndings("\n"), Emit(On(Member(Member(Ref(h), inner), at), weigh, number, Ref(g), Renew())));
    }

    [Fact]
    public void ACoalescingStoreLooksItsTargetUpAfterItsValueHasRun()
    {
        var text = model.Type("String");
        var name = Add(gauge, "Name", Optional(text));
        var store = new AssignmentExpression(Node(), Member(Member(Ref(h), inner), name), Call("Label", text, Ref(h)), name.Type, isCoalescing: true);

        Assert.Equal("""
            if (h.Inner.Name is null)
            {
                string? __e1 = Label(h);
                h.Inner.Name = __e1;
            }
            """.ReplaceLineEndings("\n"), Emit(store));
    }

    [Fact]
    public void ACoalescingStoreWhoseValueCannotReachItsTargetStaysOneStatement()
    {
        var text = model.Type("String");
        var name = Add(gauge, "Name", Optional(text));
        var store = new AssignmentExpression(Node(), Member(Member(Ref(h), inner), name), Call("Other", text), name.Type, isCoalescing: true);

        Assert.Equal("h.Inner.Name ??= Other();", Emit(store));
    }

    [Fact]
    public void TheArgumentsOfAConditionalCallAreOrderedInsideItsBranch()
    {
        var desk = new LocalVariable("desk", Optional(owner));

        Assert.Equal("""
            Program? __e1 = desk;
            if (__e1 is not null)
            {
                int __e2 = Renew(ref g);
                __e1?.Show(g, __e2);
            }
            """.ReplaceLineEndings("\n"), Emit(On(Ref(desk), Show(), Optional(number), Ref(g), Renew())));
    }

    [Fact]
    public void AConditionalCallWhoseArgumentsNeedNoOrderingStaysOneExpression()
    {
        var desk = new LocalVariable("desk", Optional(owner));

        using var plan = UnitHoisting.Plan(On(Ref(desk), Show(), Optional(number), Ref(g), Call("Other", number)));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void AConditionalReceiverIsNoPlaceToItsOwnArguments()
    {
        var maybe = Add(holder, "Maybe", Optional(gauge));
        var set = new Method("Set", number, [new Parameter("value", number)], default) { DeclaringType = gauge };

        using var plan = UnitHoisting.Plan(On(Member(Ref(h), maybe), set, Optional(number), Call("Tune", number, Ref(h))));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void ACoalesceOfPlacesStaysInItsCallAndIsReadWhenTheCallRuns()
    {
        var spare = new LocalVariable("spare", Optional(gauge));
        var either = new CoalesceExpression(Node(), Ref(spare), Ref(g), gauge);

        Assert.Equal("""
            int __e1 = Renew(ref g);
            Show(spare ?? g, __e1);
            """.ReplaceLineEndings("\n"), Emit(Call("Show", number, either, Renew())));
    }

    [Fact]
    public void ASwitchOfPlacesStaysInItsCallAndItsScrutineeIsReadWhereWritten()
    {
        var other = new LocalVariable("other", gauge);

        Assert.Equal("""
            int __e1 = k;
            int __e2 = Renew(ref g);
            Show(__e1 switch { 0 => other, var _ => g }, __e2);
            """.ReplaceLineEndings("\n"), Emit(Call("Show", number, Choice(Ref(other)), Renew())));
    }

    [Fact]
    public void ASwitchWithAnArmThatRunsACallStaysWhereWritten()
    {
        using var plan = UnitHoisting.Plan(Call("Show", number, Choice(Call("Make", gauge)), Renew()));

        Assert.True(plan.IsEmpty);
    }

    private SwitchExpression Choice(Expression first)
    {
        var k = new LocalReferenceExpression(Node(), new LocalVariable("k", number));
        return new SwitchExpression(Node(), k,
            [
                new SwitchArm(Node(), new ComparisonPattern(Node(), number, ComparisonKind.Equal, Literal(number, 0)), null, first),
                new SwitchArm(Node(), new CatchAllPattern(Node(), number, null), null, Ref(g)),
            ], gauge);
    }

    private IMistType Optional(IMistType member)
    {
        return model.Interner.GetOrCreateUnionType([member, model.Type("Void")]);
    }

    private Method Show()
    {
        return new Method("Show", number, [new Parameter("gauge", gauge), new Parameter("ignored", number)], default) { DeclaringType = owner };
    }

    private static InvocationExpression On(Expression receiver, Method method, IMistType result, params Expression[] arguments)
    {
        var access = new MemberAccessExpression(Node(), receiver, method.Name, result, isConditional: result is IUnionType);
        return new InvocationExpression(Node(), access, arguments, result, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private InvocationExpression Renew()
    {
        var slot = new Parameter("slot", gauge, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var renew = new Method("Renew", number, [slot], new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), renew), [Ref(g)], number, renew, [gauge]);
    }

    private InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var types = arguments.Select(argument => argument.Type).ToArray();
        var parameters = types.Select((type, index) => new Parameter($"arg{index}", type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method, types);
    }

    private static string Emit(Expression statement)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(statement), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        return writer.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private static Field Add(ClassType type, string name, IMistType held)
    {
        var field = new Field(name, held, default, new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = type };
        type.FieldsList.Add(field);
        return field;
    }

    private static MemberAccessExpression Member(Expression receiver, Field field)
    {
        return new MemberAccessExpression(Node(), receiver, field.Name, field.Type, member: new FieldResult(field, field.DeclaringType!, []));
    }
}