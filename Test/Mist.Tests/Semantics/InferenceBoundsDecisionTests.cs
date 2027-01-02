using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class InferenceBoundsDecisionTests
{
    [Fact]
    public void DecisionsAndResultsComeFromTheSelectedAssembly()
    {
        var selected = typeof(InferenceBoundsDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(InferenceBounds), typeof(InferenceFreeze), typeof(TypeArgumentConflict), typeof(IInferenceConversions)],
            type => Assert.Equal(selected, type.Assembly.GetName().Name));
    }

    [Theory]
    [InlineData("empty", false)]
    [InlineData("single", true)]
    [InlineData("duplicate", true)]
    [InlineData("different", false)]
    [InlineData("first-only", true)]
    public void AnExactClosingNeedsOneDistinctBoundPerSlot(string evidence, bool closes)
    {
        var first = HandBuiltModel.Class("First");
        var alias = HandBuiltModel.Class("Alias");
        var other = HandBuiltModel.Class("Other");
        var relations = new Relations();
        _ = relations.Identities.Add((first, alias));
        var bounds = new InferenceBounds(1, relations);
        bounds.Record(-1, other, firstOnly: false);
        if(evidence != "empty")
        {
            bounds.Record(0, first, firstOnly: false);
        }

        if(evidence == "duplicate")
        {
            bounds.Record(0, first, firstOnly: false);
            bounds.Record(0, alias, firstOnly: false);
        }

        if(evidence is "different" or "first-only")
        {
            bounds.Record(0, other, firstOnly: evidence == "first-only");
        }

        var closing = new IMistType[1];
        Assert.Equal(closes, bounds.CloseInto(closing));
        if(closes)
        {
            Assert.Same(first, closing[0]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalFixKeepsPartialResultsAndReportsTheFirstConflictUnlessThereIsAHole(bool hasHole)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var other = HandBuiltModel.Class("Other");
        var bounds = new InferenceBounds(3, new Relations());
        bounds.Record(0, right, firstOnly: false);
        bounds.Record(0, right, firstOnly: false);
        bounds.Record(0, left, firstOnly: false);
        if(!hasHole)
        {
            bounds.Record(1, left, firstOnly: false);
            bounds.Record(1, right, firstOnly: false);
        }

        bounds.Record(2, other, firstOnly: false);
        var parameters = Parameters();
        var closing = new IMistType?[3];

        var conflict = bounds.FixInto(parameters, closing, blocked: null);

        Assert.Equal([null, null, other], closing);
        if(hasHole)
        {
            Assert.Null(conflict);
        }
        else
        {
            var first = Assert.IsType<TypeArgumentConflict>(conflict);
            Assert.Same(parameters[0], first.Parameter);
            Assert.Collection(first.Bounds, bound => Assert.Same(right, bound), bound => Assert.Same(left, bound));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DirectReachabilityPrecedesRefinementFallbackWhichKeepsTheFirstOriginalCandidate(bool reachesSecond, bool reverse)
    {
        var parent = HandBuiltModel.Class("Base");
        var first = HandBuiltModel.Refined(parent, "First");
        var second = HandBuiltModel.Refined(parent, "Second");
        var relations = new Relations();
        relations.Bases.Add(first, parent);
        relations.Bases.Add(second, parent);
        _ = relations.Implicit.Add((first, parent));
        _ = relations.Implicit.Add((second, parent));
        if(reachesSecond)
        {
            _ = relations.Implicit.Add((first, second));
        }

        var bounds = new InferenceBounds(1, relations);
        bounds.Record(0, reverse ? second : first, firstOnly: false);
        bounds.Record(0, reverse ? first : second, firstOnly: false);
        var closing = new IMistType?[1];

        Assert.Null(bounds.FixInto([Parameters()[0]], closing, blocked: null));
        Assert.Same(reachesSecond || reverse ? second : first, closing[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequiredHoleDefersTheCallableAndARequiredConflictPreservesEarlierFreezes(bool hasHole)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var bounds = new InferenceBounds(3, new Relations());
        bounds.Record(0, left, firstOnly: false);
        bounds.Record(1, right, firstOnly: false);
        bounds.Record(1, left, firstOnly: false);
        var parameters = Parameters();
        var frozen = new IMistType?[3];

        var result = bounds.Freeze(hasHole ? [0, 1, 2] : [0, 1], parameters, frozen);

        Assert.False(result.Ready);
        Assert.Same(hasHole ? null : left, frozen[0]);
        Assert.Null(frozen[1]);
        if(hasHole)
        {
            Assert.Null(result.Conflict);
        }
        else
        {
            var conflict = Assert.IsType<TypeArgumentConflict>(result.Conflict);
            Assert.Same(parameters[1], conflict.Parameter);
            Assert.Collection(conflict.Bounds, bound => Assert.Same(right, bound), bound => Assert.Same(left, bound));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABlockedConflictPrecedesTheFinalSelectionWhichStillKeepsPartialResults(bool hasHole)
    {
        var left = HandBuiltModel.Class("Left");
        var right = HandBuiltModel.Class("Right");
        var bounds = new InferenceBounds(3, new Relations());
        bounds.Record(0, left, firstOnly: false);
        bounds.Record(1, right, firstOnly: false);
        bounds.Record(1, left, firstOnly: false);
        if(!hasHole)
        {
            bounds.Record(2, right, firstOnly: false);
        }

        var parameters = Parameters();
        var blocked = new TypeArgumentConflict(parameters[2], [left, right]);
        var closing = new IMistType?[3];

        Assert.Same(blocked, bounds.FixInto(parameters, closing, blocked));
        Assert.Equal([left, null, hasHole ? null : right], closing);
    }

    private static ITypeParameter[] Parameters()
    {
        var scope = new Scope(null);
        return [new TypeParameter("T", 2, scope, null), new TypeParameter("U", 4, scope, null), new TypeParameter("V", 8, scope, null)];
    }

    private sealed class Relations : IInferenceConversions
    {
        public HashSet<(IMistType, IMistType)> Identities { get; } = [];
        public HashSet<(IMistType, IMistType)> Implicit { get; } = [];
        public Dictionary<IMistType, IMistType> Bases { get; } = [];

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return Identities.Contains((left, right));
        }

        public bool IsImplicit(IMistType source, IMistType target)
        {
            return ReferenceEquals(source, target) || Implicit.Contains((source, target));
        }

        public IMistType Unrefined(IMistType candidate)
        {
            return Bases.GetValueOrDefault(candidate, candidate);
        }
    }
}