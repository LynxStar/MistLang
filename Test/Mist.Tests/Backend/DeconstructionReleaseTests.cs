using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A deconstruction target the lifetime plan does not cover is released at its scope's end exactly as a declared local
/// of its type is, so a relevant value a split tuple literal puts in a target is dropped once.
/// </summary>
[Trait("Tier", "1")]
public sealed class DeconstructionReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("relevant, kept", true)]
    [InlineData("relevant, moved later", false)]
    [InlineData("ordinary", false)]
    public void ATargetThePlanDoesNotCoverIsReleasedAsADeclaredLocalIs(string target, bool released)
    {
        var held = f.Local("r", target == "ordinary" ? f.Plain : f.Shared);
        var take = new Method("Keep", f.Void, [new Parameter("r", held.Type)], new MemberModifiers { IsStatic = true });

        var release = DropInsertion.ReleaseOf(held, target == "relevant, moved later" ? [Run(f.Call(take, Ref(held)))] : [], LifetimePlan.Empty);

        Assert.Equal(released ? LifetimeRelease.AtExit : LifetimeRelease.None, release);
    }

    [Fact]
    public void ACoveredTargetFollowsItsPlan()
    {
        var t = f.Local("t");
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(t);

        Assert.Equal(LifetimeRelease.None, DropInsertion.ReleaseOf(t, [], plan));
        plan.Owe(t);
        Assert.Equal(LifetimeRelease.AtExit, DropInsertion.ReleaseOf(t, [], plan));
    }
}