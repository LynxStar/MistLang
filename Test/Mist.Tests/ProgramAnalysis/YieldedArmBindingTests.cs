using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class YieldedArmBindingTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("passed")]
    [InlineData("passed before an argument that may throw")]
    [InlineData("returned")]
    [InlineData("declared")]
    public void AnOnlyArmsBindingLeavesTheSwitchWithWhatTakesIt(string taken)
    {
        var (choice, bound) = Yielding();
        Statement statement = taken switch
        {
            "passed" => Run(f.Call(f.Take, choice)),
            "passed before an argument that may throw" => Run(f.Call(f.Pair, choice, f.Call(f.Risky))),
            "returned" => Return(choice),
            _ => Declare(f.Local("kept", f.Token, OwnershipKind.Owned), choice),
        };

        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statement)).ReleaseOf(bound));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARootThatHandsItsValueOnReleasesNoneOfWhatItYields(bool handsOn)
    {
        var (choice, bound) = Yielding();

        Assert.Equal(handsOn ? LifetimeRelease.None : LifetimeRelease.Guarded, LocalLifetimes.Plan(new FlowGraphs(), choice, handsOn: handsOn).ReleaseOf(bound));
    }

    private (SwitchExpression Choice, LocalVariable Bound) Yielding()
    {
        var bound = f.Local("e");
        var arm = new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Token, bound), null, Ref(bound));
        return (new SwitchExpression(HandBuiltModel.Node(), f.New(1), [arm], f.Token), bound);
    }
}