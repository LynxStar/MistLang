using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// C# refuses a switch arm an earlier one answers, and closing <c>T</c> with <c>string</c> makes two arms of
/// <c>T | string</c> the same test, so the later one is left out of that specialization only.
/// </summary>
[Trait("Tier", "1")]
public sealed class ClosedSwitchArmTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter open = new("T", 0, new Scope(null), null);
    private readonly Field held = new("Held", UnknownType.Instance, default, new MemberModifiers());
    private readonly Field kind = new("Kind", UnknownType.Instance, default, new MemberModifiers());
    private readonly ClassType owner = HandBuiltModel.Class("Owner");
    private readonly IMistType sequence = new HandBuiltSlots().Refinements.Sequence();
    private readonly Field raw;
    private readonly Field maybe;

    public ClosedSwitchArmTests()
    {
        raw = new Field("Raw", open, default, new MemberModifiers());
        maybe = new Field("Maybe", Optional(open), default, new MemberModifiers());
    }

    [Theory]
    [InlineData("String", 1)]
    [InlineData("Int32", 2)]
    public void AnArmTheClosingMakesARepeat_IsLeftOut(string closing, int reached)
    {
        var arms = new[] { Arm(built.Type("String")), Arm(open) };

        Assert.Equal(2, PackTuplePatterns.Reached(arms, UnknownType.Instance).Count());

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Fact]
    public void AnArmTestingADescendantOfTheClosedType_IsLeftOut()
    {
        var animal = HandBuiltModel.Class("Animal");
        var arms = new[] { Arm(open, throughUnion: false), Arm(HandBuiltModel.Class("Cat", animal), throughUnion: false) };

        using var closed = Closing(animal);

        Assert.Equal(arms.Take(1), PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Fact]
    public void AGuardedArm_AnswersNothingAfterIt()
    {
        var guard = HandBuiltModel.Literal(built.Type("Boolean"), true);
        var arms = new[] { Arm(built.Type("String"), guard), Arm(open) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Fact]
    public void ARepeatThatNamesNoParameter_IsKept()
    {
        var arms = new[] { Arm(built.Type("String")), Arm(built.Type("String")) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    public void AParameterClosedWithAnOptional_RepeatsATestOfItsPresentType(string present)
    {
        var tested = built.Type(present);
        var before = new[] { Arm(tested, throughUnion: false), Arm(open, throughUnion: false) };
        var after = new[] { Arm(open, throughUnion: false), Arm(tested, throughUnion: false) };

        using var closed = Closing(Optional(tested));

        Assert.Equal(before.Take(1), PackTuplePatterns.Reached(before, UnknownType.Instance));
        Assert.Equal(after.Take(1), PackTuplePatterns.Reached(after, UnknownType.Instance));
    }

    [Theory]
    [InlineData("property", "String", 1)]
    [InlineData("property", "Int32", 2)]
    [InlineData("tuple", "String", 1)]
    [InlineData("tuple", "Int32", 2)]
    [InlineData("list", "String", 1)]
    [InlineData("list", "Int32", 2)]
    public void ANestedTestTheClosingMakesARepeat_LeavesItsArmOut(string shape, string closing, int reached)
    {
        var arms = new[] { Nested(shape, built.Type("String")), Nested(shape, open) };

        Assert.Equal(2, PackTuplePatterns.Reached(arms, UnknownType.Instance).Count());

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("tuple")]
    public void ANestedRepeatBesideAnotherConstant_IsKept(string shape)
    {
        var arms = new[] { Nested(shape, built.Type("String"), beside: 2), Nested(shape, open, beside: 1), Nested(shape, open, beside: 2) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms[..2], PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Fact]
    public void ARepeatThatReadsAnotherMember_IsKept()
    {
        var arms = new[] { Nested("property", built.Type("String")), Nested("property", open, member: new Field("Other", open, default, new MemberModifiers())) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Fact]
    public void AConstituentClosedWithAnOptional_RepeatsTheConstituentItsPresentTypeNames()
    {
        var arms = new[] { Arm(built.Type("String")), Arm(open) };

        using var closed = Closing(Optional(built.Type("String")));

        Assert.Equal(arms.Take(1), PackTuplePatterns.Reached(arms, UnknownType.Instance));
    }

    [Theory]
    [InlineData("test", "Int32", 1)]
    [InlineData("test", "String", 2)]
    [InlineData("empty-property", "Int32", 1)]
    public void ACatchAllAfterATestOfEveryClosedValue_IsLeftOut(string first, string closing, int reached)
    {
        var node = HandBuiltModel.Node();
        Pattern whole = first == "test" ? new TypeTestPattern(node, open, null) : new PropertyPattern(node, open, []);
        var arms = new[] { Arm(whole), Arm(new CatchAllPattern(node, open, null)) };

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, open));

        using var closed = Closing(closing == "Int32" ? Number() : built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, open));
    }

    [Fact]
    public void ACatchAllAfterAGuardedTestOrAnOptional_IsKept()
    {
        var node = HandBuiltModel.Node();
        var guard = HandBuiltModel.Literal(built.Type("Boolean"), true);
        var rest = Arm(new CatchAllPattern(node, open, null));
        var guarded = new[] { Arm(open, guard, throughUnion: false), rest };
        var tested = new[] { Arm(open, throughUnion: false), rest };

        using(Closing(Number()))
        {
            Assert.Equal(guarded, PackTuplePatterns.Reached(guarded, open));
        }

        using var closed = Closing(Optional(built.Type("Int32")));

        Assert.Equal(tested, PackTuplePatterns.Reached(tested, open));
    }

    [Fact]
    public void AnArmAskingAPresentValueAfterATestOfEveryOne_IsLeftOut()
    {
        var animal = HandBuiltModel.Class("Animal");
        var arms = new[] { Arm(animal, throughUnion: false), Arm(HandBuiltModel.Class("Other"), throughUnion: false), Arm(new CatchAllPattern(HandBuiltModel.Node(), open, null)) };

        using var closed = Closing(HandBuiltModel.Class("Dog", animal));

        Assert.Equal([arms[0], arms[2]], PackTuplePatterns.Reached(arms, open));
    }

    [Theory]
    [InlineData("String", 1)]
    [InlineData("Int32", 2)]
    public void AFixedWidthListAfterAnOpenOneTheClosingWidens_IsLeftOut(string closing, int reached)
    {
        var node = HandBuiltModel.Node();
        ListPatternElement element(IMistType tested)
        {
            return new ListPatternElement(new TypeTestPattern(node, tested, null), IsSlice: false, open);
        }

        var arms = new[]
        {
            Arm(new ListPattern(node, [element(built.Type("String")), new ListPatternElement(null, IsSlice: true, null)], sequence)),
            Arm(new ListPattern(node, [element(open), element(open)], sequence)),
        };

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, sequence));
    }

    [Theory]
    [InlineData("property", "Int64")]
    [InlineData("property", "Int32")]
    [InlineData("tuple", "Int64")]
    [InlineData("list", "Int64")]
    [InlineData("either", "Int64")]
    [InlineData("optional", "Int64")]
    [InlineData("negated", "Int64")]
    [InlineData("narrowed", "Int64")]
    public void AConstantAfterOneOfItsValueAndAnotherType_IsKeptOverAnOpenType(string shape, string closing)
    {
        var (first, second) = closing == "Int64" ? ("Int32", "Int64") : ("Char", "Int32");
        var arms = shape == "narrowed"
            ? new[] { Constants("property", Constant(first)), Constants("property", new ConjunctionPattern(HandBuiltModel.Node(), open, [new TypeTestPattern(HandBuiltModel.Node(), built.Type(second), null), Constant(first)])) }
            : shape == "negated"
                ? [Constants("property", Not(Constant(second))), Constants("property", Not(Constant(first)))]
                : [Constants(shape, Constant(first, shape == "optional")), Constants(shape, Constant(second, shape == "optional"))];

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, Input(shape)));
    }

    [Theory]
    [InlineData("property", "Int64", "Int32")]
    [InlineData("tuple", "Int64", "Int32")]
    [InlineData("list", "Int64", "Int32")]
    [InlineData("property", "Int32", "Int32")]
    public void AConstantTheClosedTypeNeverHoldsOrRepeats_IsLeftOutAfterItsValue(string shape, string first, string second)
    {
        var arms = new[] { Constants(shape, Constant(first)), Constants(shape, Constant(second)) };

        using var closed = Closing(built.Type(first));

        Assert.Equal(arms.Take(1), PackTuplePatterns.Reached(arms, Input(shape)));
    }

    [Theory]
    [InlineData("constant", "Boolean", 2)]
    [InlineData("constant", "Int32", 3)]
    [InlineData("negated", "Boolean", 2)]
    [InlineData("either", "Boolean", 2)]
    public void AConstantAskedInAGuardAfterEveryClosedValue_IsLeftOut(string shape, string closing, int reached)
    {
        ComparisonPattern flag(bool value)
        {
            return new ComparisonPattern(HandBuiltModel.Node(), open, ComparisonKind.Equal, HandBuiltModel.Literal(built.Type("Boolean"), value));
        }

        Pattern last = shape switch
        {
            "negated" => Not(Constant("Int32")),
            "either" => new DisjunctionPattern(HandBuiltModel.Node(), open, [Constant("Int32"), Constant("Int64")]),
            _ => Constant("Int32"),
        };
        var arms = new[] { Arm(flag(true)), Arm(flag(false)), Arm(last) };

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, open));
    }

    [Fact]
    public void AnArmNoClosingTouches_IsLeftToStage5()
    {
        var node = HandBuiltModel.Node();
        var integer = built.Type("Int32");
        var arms = new[] { Arm(integer, throughUnion: false), Arm(new CatchAllPattern(node, integer, null)) };

        using var closed = Closing(integer);

        Assert.Equal(arms, PackTuplePatterns.Reached(arms, integer));
    }

    private static StructType Number()
    {
        return new StructType("Int32", "Standard", new Scope(null), null, null);
    }

    private SwitchArm Arm(Pattern pattern)
    {
        return new SwitchArm(pattern.Node, pattern, null, HandBuiltModel.Literal(built.Type("Int32"), 1));
    }

    [Theory]
    [InlineData("String", 2)]
    [InlineData("Int32", 3)]
    public void ACatchAllAfterBothHalvesOfAnOptionalTheClosingMade_IsLeftOut(string closing, int reached)
    {
        var node = HandBuiltModel.Node();
        var absence = built.Type("Void");
        var union = new UnionType([open, built.Type("String"), absence]);
        var result = HandBuiltModel.Literal(built.Type("Int32"), 1);
        var arms = new[]
        {
            new SwitchArm(node, new TypeTestPattern(node, absence, null, absence) { UnionInput = union }, null, result),
            Arm(built.Type("String")),
            new SwitchArm(node, new CatchAllPattern(node, union, null), null, result),
        };

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, union));
    }

    [Theory]
    [InlineData("String", 2)]
    [InlineData("Int32", 3)]
    public void ACatchAllAfterTuplesOfBothHalvesOfAnOptionalTheClosingMade_IsLeftOut(string closing, int reached)
    {
        var node = HandBuiltModel.Node();
        var absence = built.Type("Void");
        var union = new UnionType([open, built.Type("String"), absence]);
        var pair = new TupleType([union, built.Type("Int32")]);
        var arms = new[]
        {
            Arm(new TuplePattern(node, [tested(absence), tested(built.Type("Int32"), throughUnion: false)], pair, testedType: null, binding: null)),
            Arm(new TuplePattern(node, [tested(built.Type("String")), tested(built.Type("Int32"), throughUnion: false)], pair, testedType: null, binding: null)),
            Arm(new CatchAllPattern(node, pair, null)),
        };

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms, pair));

        TypeTestPattern tested(IMistType type, bool throughUnion = true)
        {
            return new TypeTestPattern(node, type, null, throughUnion ? type : null) { UnionInput = throughUnion ? union : null };
        }
    }

    private SwitchArm Nested(string shape, IMistType tested, int beside = 1, Field? member = null)
    {
        var node = HandBuiltModel.Node();
        var integer = built.Type("Int32");
        var test = new TypeTestPattern(node, tested, null, tested);
        var constant = new ComparisonPattern(node, integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, beside));
        Pattern pattern = shape switch
        {
            "property" => new PropertyPattern(node, owner, [Read(member ?? held, test), Read(kind, constant)]),
            "tuple" => new TuplePattern(node, [test, constant], new TupleType([open, integer]), testedType: null, binding: null),
            _ => new ListPattern(node, [new ListPatternElement(test, IsSlice: false, open), new ListPatternElement(null, IsSlice: true, null)], owner),
        };

        return new SwitchArm(node, pattern, null, HandBuiltModel.Literal(integer, 1));
    }

    private ComparisonPattern Constant(string type, bool optional = false)
    {
        return new ComparisonPattern(HandBuiltModel.Node(), optional ? Optional(open) : open, ComparisonKind.Equal, HandBuiltModel.Literal(built.Type(type), type switch
        {
            "Int32" => 97,
            "Int64" => 97L,
            _ => 'a',
        }));
    }

    private NegatedPattern Not(Pattern operand)
    {
        return new NegatedPattern(HandBuiltModel.Node(), open, operand);
    }

    private IMistType Input(string shape)
    {
        return shape switch
        {
            "tuple" => new TupleType([open, built.Type("Int32")]),
            "list" => sequence,
            _ => owner,
        };
    }

    private SwitchArm Constants(string shape, Pattern constant)
    {
        var node = HandBuiltModel.Node();
        return Arm(shape switch
        {
            "tuple" => new TuplePattern(node, [constant, new CatchAllPattern(node, built.Type("Int32"), null)], Input(shape), testedType: null, binding: null),
            "list" => new ListPattern(node, [new ListPatternElement(constant, IsSlice: false, open), new ListPatternElement(null, IsSlice: true, null)], sequence),
            "either" => new PropertyPattern(node, owner, [Read(raw, new DisjunctionPattern(node, open, [constant, constant]))]),
            "optional" => new PropertyPattern(node, owner, [Read(maybe, constant)]),
            _ => new PropertyPattern(node, owner, [Read(raw, constant)]),
        });
    }

    private static PropertySubpattern Read(Field field, Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), field.Name, pattern, field.Type, new FieldResult(field, field.Type, []));
    }

    private UnionType Optional(IMistType present)
    {
        return new UnionType([present, built.Type("Void")]);
    }

    private IDisposable Closing(IMistType argument)
    {
        return TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [argument]));
    }

    private SwitchArm Arm(IMistType tested, Expression? guard = null, bool throughUnion = true)
    {
        var node = HandBuiltModel.Node();
        return new SwitchArm(node, new TypeTestPattern(node, tested, null, throughUnion ? tested : null), guard, HandBuiltModel.Literal(built.Type("Int32"), 1));
    }
}