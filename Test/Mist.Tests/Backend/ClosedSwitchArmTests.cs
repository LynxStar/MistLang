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

    [Theory]
    [InlineData("String", 1)]
    [InlineData("Int32", 2)]
    public void AnArmTheClosingMakesARepeat_IsLeftOut(string closing, int reached)
    {
        var arms = new[] { Arm(built.Type("String")), Arm(open) };

        Assert.Equal(2, PackTuplePatterns.Reached(arms).Count());

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms));
    }

    [Fact]
    public void AnArmTestingADescendantOfTheClosedType_IsLeftOut()
    {
        var animal = HandBuiltModel.Class("Animal");
        var arms = new[] { Arm(open, throughUnion: false), Arm(HandBuiltModel.Class("Cat", animal), throughUnion: false) };

        using var closed = Closing(animal);

        Assert.Equal(arms.Take(1), PackTuplePatterns.Reached(arms));
    }

    [Fact]
    public void AGuardedArm_AnswersNothingAfterIt()
    {
        var guard = HandBuiltModel.Literal(built.Type("Boolean"), true);
        var arms = new[] { Arm(built.Type("String"), guard), Arm(open) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms));
    }

    [Fact]
    public void ARepeatThatNamesNoParameter_IsKept()
    {
        var arms = new[] { Arm(built.Type("String")), Arm(built.Type("String")) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms));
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

        Assert.Equal(before.Take(1), PackTuplePatterns.Reached(before));
        Assert.Equal(after.Take(1), PackTuplePatterns.Reached(after));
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

        Assert.Equal(2, PackTuplePatterns.Reached(arms).Count());

        using var closed = Closing(built.Type(closing));

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms));
    }

    [Theory]
    [InlineData("property")]
    [InlineData("tuple")]
    public void ANestedRepeatBesideAnotherConstant_IsKept(string shape)
    {
        var arms = new[] { Nested(shape, built.Type("String"), beside: 2), Nested(shape, open, beside: 1), Nested(shape, open, beside: 2) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms[..2], PackTuplePatterns.Reached(arms));
    }

    [Fact]
    public void ARepeatThatReadsAnotherMember_IsKept()
    {
        var arms = new[] { Nested("property", built.Type("String")), Nested("property", open, member: new Field("Other", open, default, new MemberModifiers())) };

        using var closed = Closing(built.Type("String"));

        Assert.Equal(arms, PackTuplePatterns.Reached(arms));
    }

    [Fact]
    public void AConstituentClosedWithAnOptional_RepeatsTheConstituentItsPresentTypeNames()
    {
        var arms = new[] { Arm(built.Type("String")), Arm(open) };

        using var closed = Closing(Optional(built.Type("String")));

        Assert.Equal(arms.Take(1), PackTuplePatterns.Reached(arms));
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

        Assert.Equal(arms.Take(reached), PackTuplePatterns.Reached(arms));
    }

    private SwitchArm Nested(string shape, IMistType tested, int beside = 1, Field? member = null)
    {
        var node = HandBuiltModel.Node();
        var integer = built.Type("Int32");
        var test = new TypeTestPattern(node, tested, null, tested);
        var constant = new ComparisonPattern(node, integer, ComparisonKind.Equal, HandBuiltModel.Literal(integer, beside));
        var owner = HandBuiltModel.Class("Holder");
        Pattern pattern = shape switch
        {
            "property" => new PropertyPattern(node, owner, [Read(member ?? held, test), Read(kind, constant)]),
            "tuple" => new TuplePattern(node, [test, constant], new TupleType([open, integer]), testedType: null, binding: null),
            _ => new ListPattern(node, [new ListPatternElement(test, IsSlice: false, open), new ListPatternElement(null, IsSlice: true, null)], owner),
        };

        return new SwitchArm(node, pattern, null, HandBuiltModel.Literal(integer, 1));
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