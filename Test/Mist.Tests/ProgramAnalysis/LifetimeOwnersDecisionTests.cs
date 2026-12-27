using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LifetimeOwnersDecisionTests
{
    private readonly LifetimeFragments f = new();

    /// <summary>
    /// An expression-bodied accessor is planned from its expression, with no statement around the
    /// test, so the root itself is the scope that hands the fresh value to the binding.
    /// </summary>
    [Fact]
    public void AnExpressionBodyIsTheScopeOfAMovingPatternAtItsRoot()
    {
        var binding = f.Local("t", f.Token, OwnershipKind.Owned);
        var test = new IsPatternExpression(HandBuiltModel.Node(), f.Call(Maybe()), Moving(binding), f.Boolean);

        var owners = LifetimeOwners.Of(new FlowGraphs(), test, null, null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), test);

        var handoff = Assert.IsType<PatternHandoff>(Assert.Single(owners.Patterns));
        Assert.Same(binding, handoff.Site.Binding);
        Assert.True(handoff.Temporary);
        Assert.True(owners.IsHome(binding, test));
        Assert.Same(binding, Assert.Single(plan.Bound(test)).Site.Binding);
        Assert.NotEqual(LifetimeRelease.None, plan.ReleaseOf(binding));
    }

    /// <summary>
    /// A write through a ref local refills the storage it names now, not the storage it was declared over.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteThroughARefReboundElsewhereDoesNotRefillItsFirstStorage(bool rebound)
    {
        var first = f.Local("first");
        var other = f.Local("other");
        var alias = new LocalVariable("alias", f.Token) { IsRef = true };
        var write = Assign(alias, f.New(3));
        var statements = new List<Statement> { Declare(first, f.New(1)), Declare(other, f.New(2)), Declare(alias, Ref(first)) };
        if(rebound)
        {
            statements.Add(new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Ref(other)));
        }

        statements.AddRange([Run(f.Call(f.Take, Ref(first))), Run(write)]);
        var body = HandBuiltModel.Block([.. statements]);

        var owners = LifetimeOwners.Of(new FlowGraphs(), body, null, null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);

        Assert.Equal(!rebound, ReferenceEquals(first, owners.TargetOf(write.Target)));
        LifetimeMark[] refilled = rebound ? [] : [new LifetimeMark(first, Owned: true)];
        Assert.Equal(refilled, plan.MarksAfter(write).Where(mark => ReferenceEquals(mark.Owner, first)));
    }

    /// <summary>
    /// A binding whose declaration already carries a diagnostic takes no custody, so the failure adds no
    /// release obligation of its own and the source it would have moved keeps its release.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedMovingBindingTakesNoCustodyOfItsSource(bool failed)
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = new LocalVariable("t", f.Token) { Ownership = OwnershipKind.Owned, IsFailed = failed };
        var branch = new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), Ref(source), Moving(binding), f.Boolean), HandBuiltModel.Block(), null);
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), branch);

        var owners = LifetimeOwners.Of(new FlowGraphs(), body, null, null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);

        Assert.Equal(!failed, owners.Owns(binding));
        Assert.Equal(failed ? 0 : 1, owners.Patterns.Count);
        object[] holders = failed ? [] : [source];
        Assert.Equal(holders, plan.Bound(branch).Cast<PatternHandoff>().Select(handoff => handoff.Holder));
        Assert.Equal(!failed, plan.Covers(binding));
        Assert.Equal(failed ? LifetimeRelease.AtExit : LifetimeRelease.Guarded, plan.ReleaseOf(source));
    }

    private Method Maybe()
    {
        return new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
    }

    private static TypeTestPattern Moving(LocalVariable binding)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding) { MovesScrutinee = true };
    }
}