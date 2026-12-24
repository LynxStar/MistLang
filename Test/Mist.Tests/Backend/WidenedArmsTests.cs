using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class WidenedArmsTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly RefinedType small;
    private readonly IMistType wide;
    private readonly IMistType slot;

    public WidenedArmsTests()
    {
        small = h.Refine(h.Int, ComparisonKind.LessThan, 10L, "Small");
        wide = h.Built.Type("Int64");
        slot = Union(small, wide);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArmIsWidenedWhereAnotherArmsTypeWouldEnterTheUnionAsAnotherConstituent()
    {
        Assert.Equal([true, false], Widened(slot, Local(small), Local(wide)));
        Assert.Equal([true, false], Widened(Union(h.Int, wide), Local(h.Int), Local(wide)));
        Assert.Equal([true, false], Widened(Tuple(slot, h.String), Pair(small), Pair(wide)));
        Assert.Equal([true, false], Widened(Tuple(slot, h.String), Local(Tuple(small, h.String)), Pair(wide)));
        Assert.Equal([true, false], Widened(Tuple(Tuple(slot, h.String), h.Int), Literal(Pair(small), Local(h.Int)), Literal(Pair(wide), Local(h.Int))));
        Assert.Equal([true, false], Widened(Union(Tuple(slot, h.String), h.Built.Type("Void")), Pair(small), Pair(wide)));
        Assert.Equal([true, false], Widened(Union(Tuple(h.Int, h.String), Tuple(wide, h.String)), Local(Tuple(h.Int, h.String)), Pair(wide)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArmOfANestedSwitchIsWidenedByTheOuterArms()
    {
        var nested = Switch(Tuple(slot, h.String), Pair(small), Pair(small));

        Assert.Equal([true, false], Widened(Tuple(slot, h.String), nested, Pair(wide)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArmThatEntersTheSameConstituentEitherWayIsLeftToCSharp()
    {
        var animal = HandBuiltModel.Class("Animal");
        var cat = HandBuiltModel.Class("Cat", animal);

        Assert.Equal([false, false], Widened(slot, Local(small), Local(small)));
        Assert.Equal([false, false], Widened(wide, Local(h.Int), Local(wide)));
        Assert.Equal([false, false], Widened(Tuple(wide, h.String), Pair(small), Pair(wide)));
        Assert.Equal([false, false], Widened(Union(h.Int, h.String), Local(h.Int), Local(h.String)));
        Assert.Equal([false, false], Widened(Union(cat, animal), Local(cat), Local(animal)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnArmNoSingleConstituentTakesIsLeftToTheCommonType()
    {
        Assert.Equal([false, false], Widened(Union(h.Double, h.Built.Type("Decimal")), Local(h.Int), Local(h.Built.Type("Decimal"))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NoArmIsWidenedBesideOneThatOnlyTheCommonTypeLetsIn()
    {
        var narrow = h.Built.Type("Int16");
        var single = h.Built.Type("Single");
        var real = Union(narrow, single, h.Built.Type("Decimal"));

        Assert.Equal([true, false], Widened(real, Local(narrow), Local(single)));
        Assert.Equal([false, false, false], Widened(real, Local(narrow), Local(h.Int), Local(single)));
        Assert.Equal([false, false, false], Widened(Tuple(real, h.String), Pair(narrow), Pair(h.Int), Pair(single)));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWidenedArmIsWrittenAtTheTypeTheSwitchYields()
    {
        var diagnostics = new DiagnosticBag();
        var emitted = BodyEmitter.Render(Switch(Tuple(slot, h.String), Pair(small), Pair(wide)), diagnostics);

        Assert.Equal("n switch { var _ => (((Union_Int32_Int64, string))((value, \"a\"))), var _ => (value, \"a\") }", emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private static IEnumerable<bool> Widened(IMistType type, params Expression[] results)
    {
        var choice = Switch(type, results);
        var widened = WidenedArms.Of(choice);
        return choice.Arms.Select(widened.Contains);
    }

    private static SwitchExpression Switch(IMistType type, params Expression[] results)
    {
        var number = HandBuiltModel.Class("Number");
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(number, "n"),
            [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), number, null), null, result))], type);
    }

    private static Expression Local(IMistType type)
    {
        return HandBuiltRefinements.Local(type);
    }

    private Expression Pair(IMistType first)
    {
        return Literal(Local(first), h.Literal("a"));
    }

    private TupleLiteralExpression Literal(Expression first, Expression second)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, second], [null, null], Tuple(first.Type, second.Type));
    }

    private IMistType Tuple(params IMistType[] elements)
    {
        return h.Built.Interner.GetOrCreateTupleType(elements);
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return h.Built.Interner.GetOrCreateUnionType(constituents);
    }
}