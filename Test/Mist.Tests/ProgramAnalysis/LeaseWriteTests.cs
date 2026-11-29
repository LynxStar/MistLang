using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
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
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A <c>frozen</c> or <c>readonly ref</c> lease only reads what it lends: every write of a field reached through one, at any
/// depth and of an owned or a copyable field, is refused once (MIST0570), whether the lease is a parameter, a declared local, a
/// pattern variable or a <c>with</c> view of it, and the same write through a <c>borrowed</c> lease is admitted. A write another
/// rule already answers draws nothing here.
/// </summary>
[Trait("Tier", "2")]
public sealed class LeaseWriteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car;
    private readonly Field main;
    private readonly Field gear;
    private readonly Method inc;
    private readonly Method parse;
    private readonly Method bump;

    public LeaseWriteTests()
    {
        car = Class("Car", new MemberModifiers { IsOwned = true });
        main = Hold(car, "Main", f.Engine);
        gear = Hold(car, "Gear", f.Int32);
        inc = Static("Inc", f.Void, Writable("n", ByRefDirection.Ref));
        parse = Static("Parse", f.Void, Writable("n", ByRefDirection.Out));
        bump = Static("Bump", f.Int32, Writable("n", ByRefDirection.Ref));
    }

    [Theory]
    [InlineData("store into a copyable field")]
    [InlineData("store into an owned field")]
    [InlineData("store two fields down")]
    [InlineData("compound assignment")]
    [InlineData("increment")]
    [InlineData("swap of a copyable field")]
    [InlineData("replace of a copyable field")]
    [InlineData("take from a copyable field")]
    [InlineData("take into a copyable field")]
    [InlineData("take between two copyable fields of the lease")]
    [InlineData("swap of two copyable fields of the lease")]
    [InlineData("bare ref argument")]
    [InlineData("out argument")]
    [InlineData("ref argument of a construction")]
    [InlineData("writable ref local")]
    [InlineData("ref return")]
    public void AWriteThroughAFrozenParameterIsRefusedOnceAndThroughABorrowedOneAdmitted(string form)
    {
        Assert.Equal("MIST0570", Assert.Single(Writes(Through(OwnershipKind.Frozen, form))).Number.Value);
        Assert.Empty(Writes(Through(OwnershipKind.Borrowed, form)));
    }

    [Fact]
    public void TheRefusalNamesTheWriteThePathAndTheLease()
    {
        var refused = Assert.Single(Writes(Through(OwnershipKind.Frozen, "increment")));

        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Contains("Cannot increment 'c.Gear'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("frozen parameter 'c'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("declared local")]
    [InlineData("type-test pattern")]
    [InlineData("type-test pattern lending by ref")]
    [InlineData("var pattern")]
    [InlineData("property pattern")]
    [InlineData("field subpattern")]
    [InlineData("conjunction pattern")]
    [InlineData("switch arm")]
    [InlineData("with view of the lease")]
    [InlineData("with view of a field")]
    public void AWriteThroughABindingThatNamesALeaseIsJudgedByTheLeasesTier(string binding)
    {
        Assert.Equal("MIST0570", Assert.Single(Inferred(Named(OwnershipKind.Frozen, binding))).Number.Value);
        Assert.Empty(Inferred(Named(OwnershipKind.Borrowed, binding)));
    }

    [Fact]
    public void AValueTypeBindingIsACopyAndNoView()
    {
        var c = Lease("c", OwnershipKind.Frozen);
        var v = Local("v", f.Vec2);
        var held = Hold(car, "At", f.Vec2);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Access(Ref(c), held), new TypeTestPattern(HandBuiltModel.Node(), f.Vec2, v), f.Model.Type("Boolean"));

        Assert.Empty(Writes(HandBuiltModel.Block(Run(test), Run(Assign(Access(Ref(v), f.Vec2.FieldsList[0], 37), Number(3))))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadonlyRefLocalOrParameterOnlyReadsAndAWritableOneWrites(bool isReadonly)
    {
        var o = Local("o", car, OwnershipKind.Owned);
        var x = new LocalVariable("x", car) { IsRef = true, IsReadonly = isReadonly };
        var p = Bound(new Parameter("p", car, new ParameterModifier(IsReadonly: isReadonly, IsRef: true, isReadonly ? OwnershipKind.Unrestricted : OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        Assert.Equal(isReadonly ? 1 : 0, Writes(HandBuiltModel.Block(Declare(o, New(car)), Declare(x, Ref(o)), Run(Assign(Access(Ref(x), gear, 37), Number(4))))).Count(Refused));
        Assert.Equal(isReadonly ? 1 : 0, Writes(HandBuiltModel.Block(Run(Call(inc, Access(Ref(p), gear, 37))))).Count(Refused));
    }

    [Fact]
    public void AStoreThroughAReadonlyRefParameterIsLeftToTheReadonlyParameterRule()
    {
        var p = Bound(new Parameter("p", car, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        Assert.Empty(Writes(HandBuiltModel.Block(Run(Assign(Access(Ref(p), gear, 37), Number(4))))));
    }

    [Fact]
    public void AReadonlyRefOfAnOrdinaryTypeIsNoLease()
    {
        var p = Bound(new Parameter("p", f.Counter, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });

        Assert.Empty(Writes(HandBuiltModel.Block(Run(Call(inc, Access(Ref(p), f.Count, 37))))));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, 1)]
    [InlineData(OwnershipKind.Borrowed, 0)]
    public void AWritableRefLocalOverTheLeaseItselfIsThatLease(OwnershipKind tier, int refused)
    {
        var c = Lease("c", tier);
        var r = new LocalVariable("r", car) { IsRef = true };

        Assert.Equal(refused, Writes(HandBuiltModel.Block(Declare(r, Ref(c)), Run(Assign(Access(Ref(r), gear, 37), Number(4))))).Count);
    }

    [Fact]
    public void AWritableRefLocalBoundToAReadonlyReferenceWritesThroughIt()
    {
        var parameter = new Parameter("p", car, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) };
        var p = new LocalVariable("p", car) { IsRef = true, Parameter = parameter };
        var r = new LocalVariable("r", car) { IsRef = true };

        Assert.Equal("MIST0570", Assert.Single(Writes(HandBuiltModel.Block(Declare(r, Ref(p)), Run(Assign(Access(Ref(r), gear, 37), Number(4)))))).Number.Value);
    }

    [Theory]
    [InlineData("a slot borrow", 1)]
    [InlineData("a swap of an owned value", 1)]
    [InlineData("a write of this in a frozen member", 0)]
    [InlineData("a store into the lease itself", 0)]
    [InlineData("a setter", 0)]
    [InlineData("a write of the receiver in a frozen extension member", 0)]
    public void WritesOtherRulesAlsoAnswerAreJudgedAsWrites(string write, int reported)
    {
        var c = Lease("c", OwnershipKind.Frozen);
        var spare = Local("spare", f.Engine, OwnershipKind.Owned);
        var rotate = Static("Rotate", f.Void, new Parameter("s", f.Engine, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref)));
        var peek = f.Body(car, "Peek", ThisTier.Frozen, Run(Assign(Access(This(car), gear, 37), Number(7))));
        var shift = new Property("Shift", f.Int32, DeclarationFragments.Public) { Setter = new PropertyAccessor { IsAuto = true }, DeclaringType = car };
        car.PropertiesList.Add(shift);
        var set = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(c), shift.Name, f.Int32, member: new PropertyResult(shift, car, []));
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = car, Receiver = new LocalVariable("self", car) { IsReceiver = true } };
        var extended = new Method("Re", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(Run(Assign(Access(Ref(block.Receiver!), gear, 37), Number(7)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(extended);

        var found = write switch
        {
            "a slot borrow" => Writes(HandBuiltModel.Block(Run(Call(rotate, Access(Ref(c), main, 37))))),
            "a swap of an owned value" => Writes(HandBuiltModel.Block(Declare(spare, New(f.Engine)), Run(new SwapExpression(HandBuiltModel.Node(37), Access(Ref(c), main), Ref(spare), f.Void)))),
            "a write of this in a frozen member" => f.Model.Analyze(new LeaseWriteAnalyzer(), peek.Body!, member: peek),
            "a store into the lease itself" => Writes(HandBuiltModel.Block(Run(Assign(Ref(c), New(car))))),
            "a setter" => Writes(HandBuiltModel.Block(Run(Assign(set, Number(2))))),
            _ => f.Model.Analyze(new LeaseWriteAnalyzer(), extended.Body!, member: extended),
        };

        Assert.Equal(reported, found.Count(diagnostic => diagnostic.Number.Value == "MIST0570"));
        Assert.Equal(reported, found.Count);
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Borrowed, true)]
    public void AnInferredCopyOfAReadingLeaseThatIsWrittenIsRefusedOnceByInference(OwnershipKind tier, bool throughPattern)
    {
        var c = Lease("c", tier);
        var s = Local("s", car, infers: true);
        var k = Local("k", car);
        var test = new IsPatternExpression(HandBuiltModel.Node(), Ref(s), new TypeTestPattern(HandBuiltModel.Node(), car, k), f.Model.Type("Boolean"));
        Statement[] written = throughPattern ? [Run(test), Run(Assign(Access(Ref(k), gear, 37), Number(4)))] : [Run(Assign(Access(Ref(s), gear, 37), Number(4)))];
        var body = HandBuiltModel.Block([Declare(s, new CloneExpression(HandBuiltModel.Node(), Ref(c)) { PendingInto = s }), .. written]);

        var found = Writes(body).Concat(f.Model.Analyze(new TierInferenceAnalyzer(), body)).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(tier == OwnershipKind.Frozen ? ["MIST0569"] : [], found);
    }

    private Block Through(OwnershipKind tier, string form)
    {
        var c = Lease("c", tier);
        var d = Lease("d", OwnershipKind.Borrowed);
        var n = Local("n", f.Int32);
        var r = new LocalVariable("r", f.Int32) { IsRef = true };
        var holder = Class("Holder", default);
        var build = new Constructor("Holder", holder, [Writable("n", ByRefDirection.Ref)], DeclarationFragments.Public) { DeclaringType = holder };
        Statement written = form switch
        {
            "store into a copyable field" => Run(Assign(Access(Ref(c), gear, 37), Number(4))),
            "store into an owned field" => Run(Assign(Access(Ref(c), main, 37), New(f.Engine))),
            "store two fields down" => Run(Assign(Access(Access(Ref(c), main), f.Rpm, 37), Number(5))),
            "compound assignment" => Run(Compound(Access(Ref(c), gear, 37), IncrementForm.None)),
            "increment" => Run(Compound(Access(Ref(c), gear, 37), IncrementForm.Postfix)),
            "swap of a copyable field" => Run(new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Access(Ref(d), gear), f.Void)),
            "replace of a copyable field" => Declare(n, new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Number(5), f.Int32)),
            "take from a copyable field" => Declare(n, new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Number(0), f.Int32, isTake: true)),
            "take into a copyable field" => Run(Assign(Access(Ref(c), gear, 37), new ReplaceExpression(HandBuiltModel.Node(), Ref(n), Number(0), f.Int32, isTake: true))),
            "take between two copyable fields of the lease" => Run(Assign(Access(Ref(c), gear, 37), new ReplaceExpression(HandBuiltModel.Node(), Access(Ref(c), gear), Number(0), f.Int32, isTake: true))),
            "swap of two copyable fields of the lease" => Run(new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), gear, 37), Access(Ref(c), gear), f.Void)),
            "bare ref argument" => Run(Call(inc, Access(Ref(c), gear, 37))),
            "out argument" => Run(Call(parse, Access(Ref(c), gear, 37))),
            "ref argument of a construction" => Run(new NewExpression(HandBuiltModel.Node(), holder, [Access(Ref(c), gear, 37)], build, [], [f.Int32])),
            "ref return" => new ReturnStatement(Access(Ref(c), gear, 37), f.Int32, isRef: true),
            _ => Declare(r, Access(Ref(c), gear, 37)),
        };

        return HandBuiltModel.Block(written);
    }

    private Block Named(OwnershipKind tier, string binding)
    {
        var c = Lease("c", tier);
        var k = Local("k", car, infers: true);
        var m = Local("m", f.Engine, infers: true);
        var store = Run(Assign(Access(Ref(k), gear, 37), Number(3)));
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(), main.Name, new CatchAllPattern(HandBuiltModel.Node(), f.Engine, m), f.Engine, new FieldResult(main, car, []));

        switch(binding)
        {
            case "declared local":
                var o = Local("o", car, OwnershipKind.Owned);
                var x = Local("x", car, tier);
                return HandBuiltModel.Block(Declare(o, New(car)), Declare(x, Ref(o)), Run(Assign(Access(Access(Ref(x), main), f.Rpm, 37), Number(4))));
            case "type-test pattern":
                return HandBuiltModel.Block(Run(Test(Ref(c), new TypeTestPattern(HandBuiltModel.Node(), car, k))), store);
            case "type-test pattern lending by ref":
                return HandBuiltModel.Block(Run(Test(Ref(c), new TypeTestPattern(HandBuiltModel.Node(), car, k))), Run(Call(inc, Access(Ref(k), gear, 37))));
            case "var pattern":
                return HandBuiltModel.Block(Run(Test(Ref(c), new CatchAllPattern(HandBuiltModel.Node(), car, k))), store);
            case "property pattern":
                return HandBuiltModel.Block(Run(Test(Ref(c), new PropertyPattern(HandBuiltModel.Node(), car, [], k))), store);
            case "field subpattern":
                return HandBuiltModel.Block(Run(Test(Ref(c), new PropertyPattern(HandBuiltModel.Node(), car, [subpattern]))), Run(Assign(Access(Ref(m), f.Rpm, 37), Number(4))));
            case "conjunction pattern":
                var both = new ConjunctionPattern(HandBuiltModel.Node(), car, [new TypeTestPattern(HandBuiltModel.Node(), car, null), new CatchAllPattern(HandBuiltModel.Node(), car, k)]);
                return HandBuiltModel.Block(Run(Test(Ref(c), both)), store);
            case "switch arm":
                var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), car, k), null, Call(bump, Access(Ref(k), gear, 37)));
                return HandBuiltModel.Block(Run(new SwitchExpression(HandBuiltModel.Node(), Ref(c), [arm], f.Int32)));
            case "with view of the lease":
                var v = Local("v", car, infers: true);
                return HandBuiltModel.Block(new WithBlockStatement(Ref(c), HandBuiltModel.Block(Run(Assign(Access(Ref(v), gear, 37), Number(4)))), v));
            default:
                return HandBuiltModel.Block(new WithBlockStatement(Access(Ref(c), main), HandBuiltModel.Block(Run(Assign(Access(Ref(m), f.Rpm, 37), Number(4)))), m));
        }
    }

    private IsPatternExpression Test(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Model.Type("Boolean"));
    }

    private IReadOnlyList<Diagnostic> Writes(Block body)
    {
        return f.Model.Analyze(new LeaseWriteAnalyzer(), body);
    }

    private IReadOnlyList<Diagnostic> Inferred(Block body)
    {
        return [.. Writes(body), .. f.Model.Analyze(new TierInferenceAnalyzer(), body)];
    }

    private static bool Refused(Diagnostic diagnostic)
    {
        return diagnostic.Number.Value == "MIST0570";
    }

    private LocalVariable Lease(string name, OwnershipKind tier)
    {
        return Bound(new Parameter(name, car, new ParameterModifier(IsReadonly: false, IsRef: false, tier)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(41) });
    }

    private Parameter Writable(string name, ByRefDirection direction)
    {
        return new Parameter(name, f.Int32, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, direction));
    }

    private CompoundAssignmentExpression Compound(Expression target, IncrementForm form)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, Number(1), f.Int32, null, form);
    }

    private LiteralExpression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }
}