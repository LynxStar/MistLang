using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class LifetimePlanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void APlanReleasesNothingItDoesNotCover()
    {
        var t = f.Local("t");

        Assert.False(LifetimePlan.Empty.Covers(Declare(t, f.New(1))));
        Assert.Equal(LifetimeRelease.None, LifetimePlan.Empty.ReleaseOf(Declare(t, f.New(1))));
    }

    [Fact]
    public void MarksAreReadOnlyForAGuardedLocal()
    {
        var t = f.Local("t");
        var u = f.Local("u");
        var at = Ref(t);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>
        {
            [t] = Declare(t, f.New(1)),
            [u] = Declare(u, f.New(2)),
        });

        plan.Owe(t);
        plan.Mark(at, t, owned: false);
        plan.Mark(at, u, owned: false);

        Assert.Equal([new LifetimeMark(t, Owned: false)], plan.MarksAfter(at));
    }

    [Fact]
    public void AnUninitializedLocalIsAcquiredWhereItIsFirstAssigned()
    {
        var r = f.Local("r");
        var declaration = Declare(r, null);
        var assignment = Assign(r, f.New(1));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement> { [r] = declaration });

        Assert.Null(plan.AcquiredAt(declaration));

        plan.Mark(assignment, r, owned: true);
        Assert.Same(assignment.Node, plan.AcquiredAt(declaration));
    }
}