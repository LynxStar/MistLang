using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ContextFactsTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AViewDoesNotAcquireTheInstalledValuesDrop()
    {
        var scope = new WithBlockStatement(LifetimeFragments.Ref(f.Local("token")), Block());
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()) { Tiers = new LocalTiers(_ => null, site => site == scope ? false : null) };

        Assert.Equal(LifetimeRelease.None, BodyLifetimes.Installation(new FlowGraphs(), scope, f.Token, plan, null).Release);
    }

    [Fact]
    public void AnUnnamedInstallationOwnsEvenAnUnrestrictedDrop()
    {
        var scope = new WithBlockStatement(f.New(1, f.Plain), Block());

        var (owner, release) = BodyLifetimes.Installation(new FlowGraphs(), scope, f.Plain, LifetimePlan.Empty, null);

        Assert.Same(scope, owner);
        Assert.Equal(LifetimeRelease.AtExit, release);
    }

    [Fact]
    public void ASlotTestRequiresTheProofOfTheParticularCapture()
    {
        var owner = Class("Bucket");
        var slot = new TypeParameter("N", 0, owner.Scope, owner) { IsDependent = true, Domain = f.Int32 };
        owner.TypeParametersList.Add(slot);
        var other = new SlotCapture("n", f.Int32, f.Int32, Literal(f.Int32, 3), 1);
        var capture = new SlotCapture("n", f.Int32, f.Int32, Literal(f.Int32, 3), 2);
        var subject = new ConstructedType(owner, [other.Value]);
        var target = new ConstructedType(owner, [capture.Value]);
        var proofs = new SlotRefinements();
        proofs.Keep(other, new IntegralSet([new(3, 3)]));

        Assert.Null(RuntimeValues.Tests(subject, target, proofs));

        proofs.Keep(capture, new IntegralSet([new(1, 4), new(7, 7)]));
        var test = Assert.Single(RuntimeValues.Tests(subject, target, proofs)!);
        Assert.Same(slot, test.Slot);
        Assert.Equal([new SlotInterval(1, 4), new SlotInterval(7, 7)], test.Intervals);
    }
}