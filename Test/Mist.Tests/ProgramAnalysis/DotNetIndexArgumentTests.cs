using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11.1 over hand-built bodies: the index of a .NET indexer is an argument to a .NET parameter,
/// in a get and in a set, so an owned value used as one is moved there and a lease is cloned or refused, while a Mist
/// indexer's index is not a call argument.
/// </summary>
[Trait("Tier", "2")]
public sealed class DotNetIndexArgumentTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASetThroughADotNetIndexerEvaluatesTheIndexerAfterItsValue(bool projected)
    {
        var (index, value) = (Index(projected, f.Engine), Ref(Local("n", f.Int32)));
        var assignment = Assign(index, value);

        var evaluated = FlowGraphBuilder.Build(HandBuiltModel.Block(Run(assignment))).Blocks
            .SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node).ToList();

        var at = evaluated.FindIndex(node => ReferenceEquals(node, index));
        Assert.Equal(projected, at >= 0);
        if(projected)
        {
            Assert.True(at > evaluated.FindIndex(node => ReferenceEquals(node, value)) && at < evaluated.FindIndex(node => ReferenceEquals(node, assignment)));
        }
    }

    [Theory]
    [InlineData("get", true)]
    [InlineData("set", true)]
    [InlineData("copyable index", false)]
    public void AnOwnedValueUsedAsADotNetIndexIsMoved(string use, bool moved)
    {
        var index = Index(projected: true, use == "copyable index" ? f.Int32 : f.Engine);
        var e = (LocalReferenceExpression)index.Index;
        var read = Local("v", f.Int32);
        var body = HandBuiltModel.Block(
            Declare(e.Local, use == "copyable index" ? Ref(Local("k", f.Int32)) : New(f.Engine)),
            use == "get" ? Declare(read, index) : Run(Assign(index, Ref(Local("n", f.Int32)))),
            Run(use == "copyable index" ? Ref(e.Local) : CallOn(Ref(e.Local), f.Rev)));

        Assert.Equal(moved, f.Model.Analyze(new OwnershipAnalyzer(), body).Any(found => found.Number.Value == "MIST0227"));
    }

    [Theory]
    [InlineData("a frozen lease of a type with no clone", true)]
    [InlineData("'this' of a type with no clone", true)]
    [InlineData("an owned binding of a type with no clone", false)]
    public void AValueTheIndexCannotMoveOrCloneIsRefused(string use, bool refused)
    {
        var table = HandBuiltModel.Class("Hashtable");
        var indexer = new Indexer(f.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = table,
            Getter = new PropertyAccessor(),
        };
        Expression key = use switch
        {
            "'this' of a type with no clone" => This(f.Pass),
            "a frozen lease of a type with no clone" => Ref(Bound(Parameter("p", f.Pass, OwnershipKind.Frozen))),
            _ => Ref(Local("p", f.Pass, OwnershipKind.Owned)),
        };
        var read = new IndexExpression(HandBuiltModel.Node(), Ref(Local("h", table)), key, f.Int32) { Indexer = indexer };
        var look = new Method("Look", f.Void, [], DeclarationFragments.Public) { DeclaringType = f.Pass, DeclaredThisTier = ThisTier.Frozen };
        var body = HandBuiltModel.Block(Run(read));

        Assert.Equal(refused, f.Model.Analyze(new OwnershipAnalyzer(), body, f.Types, f.Pass, look).Any(found => found.Number.Value == "MIST0264"));
    }

    [Fact]
    public void ACoalescingSetThroughADotNetIndexerMovesItsIndex()
    {
        var index = Index(projected: true, f.Engine);
        var e = ((LocalReferenceExpression)index.Index).Local;
        var body = HandBuiltModel.Block(
            Declare(e, New(f.Engine)),
            Run(new AssignmentExpression(HandBuiltModel.Node(), index, Ref(Local("n", f.Int32)), f.Int32, isCoalescing: true)),
            Run(CallOn(Ref(e), f.Rev)));

        Assert.Contains(f.Model.Analyze(new OwnershipAnalyzer(), body), found => found.Number.Value == "MIST0227");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedIndexMovedIntoADotNetIndexerIsNotReleasedByMist(bool projected)
    {
        var lifetimes = new LifetimeFragments();
        var table = HandBuiltModel.Class("Hashtable");
        var indexer = new Indexer(lifetimes.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = table,
            Getter = new PropertyAccessor(),
        };
        var e = lifetimes.Local("e", lifetimes.Token, OwnershipKind.Owned);
        var read = new IndexExpression(HandBuiltModel.Node(), Ref(Local("h", table)), LifetimeFragments.Ref(e), lifetimes.Int32) { Indexer = indexer };
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(LifetimeFragments.Declare(e, lifetimes.New(1)), Run(read)));

        Assert.Equal(projected ? LifetimeRelease.None : LifetimeRelease.AtExit, plan.ReleaseOf(e));
    }

    private IndexExpression Index(bool projected, IMistType key)
    {
        var table = HandBuiltModel.Class("Hashtable");
        var indexer = new Indexer(f.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = table,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var owner = key == f.Int32 ? OwnershipKind.Unrestricted : OwnershipKind.Owned;
        return new IndexExpression(HandBuiltModel.Node(), Ref(Local("h", table)), Ref(Local("e", key, owner)), f.Int32) { Indexer = indexer };
    }
}