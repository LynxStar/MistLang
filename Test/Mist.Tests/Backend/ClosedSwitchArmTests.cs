using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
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