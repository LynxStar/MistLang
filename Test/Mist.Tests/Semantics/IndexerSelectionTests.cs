using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class IndexerSelectionTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyTheSelectedAssemblyProvidesIndexerSelection()
    {
        var target = typeof(IndexerSelectionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(Indexability).Assembly;

        foreach(var type in new[] { typeof(IndexerWalk), typeof(ReachedIndexer), typeof(IIndexerSite), typeof(IndexerSelection), typeof(IIndexerOverloads) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, false, false)]
    public void AConditionalReadNeedsAnOwnedOrCopiedSlotItCanLeaveInPlace(bool owned, bool copied, bool stays, bool available)
    {
        Assert.Equal(available, IndexerWalk.Available(new Read(owned, copied, stays)));
        Assert.True(IndexerWalk.Available(null));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, false, false, "written projected")]
    [InlineData(true, false, true, false, "written")]
    [InlineData(true, false, false, true, "written")]
    [InlineData(false, true, false, false, "written position")]
    [InlineData(false, true, true, false, "written")]
    [InlineData(false, false, false, false, "written")]
    public void TheOverloadServiceRunsAgainOnlyForAnUntakenRangeOrIndex(
        bool range, bool index, bool taken, bool ambiguous, string calls)
    {
        var declared = Declare(HandBuiltModel.Class("Cuts"), built.Type("Int32"));
        var slice = Declare(HandBuiltModel.Class("Cuts"), built.Type("Range"));
        var overloads = new Overloads(slice) { Answer = _ => new Choice(taken ? declared : null, ambiguous, taken) };

        var decision = new IndexerSelection([declared, slice], range, index, overloads).Decide([]);

        Assert.Equal(calls, string.Join(' ', overloads.Calls.Select(call => call.Kind)));
        Assert.Equal(range ? [declared] : [declared, slice], overloads.Calls[0].Candidates);
        Assert.Null(decision.Declaration);
        Assert.Null(decision.Path);
        if(calls.EndsWith("projected", StringComparison.Ordinal))
        {
            Assert.Same(slice, Assert.Single(overloads.Calls[1].Candidates));
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public void AWinningClosingNamesItsDeclarationAndItsOwnPath(int? winner)
    {
        var (shape, single) = (HandBuiltModel.Class("Shape"), Declare(HandBuiltModel.Class("Single"), built.Type("Int32")));
        var repeated = Declare(shape, built.Type("Int32"));
        ReachedIndexer[] closings = [.. new[] { "A", "B" }.Select(name =>
            new ReachedIndexer(repeated, new[] { new ConstructedType(shape, [HandBuiltModel.Class(name)]) }))];
        var overloads = new Overloads(null)
        {
            Answer = candidates => new Choice(winner is { } at ? candidates[at] : null, winner is null, winner is not null),
        };

        var decision = new IndexerSelection([repeated, single], false, false, overloads).Decide([.. closings]);

        Assert.Equal([single, .. overloads.Copies], Assert.Single(overloads.Calls).Candidates);
        Assert.Same(winner is null ? null : winner == 0 ? single : repeated, decision.Declaration);
        Assert.Same(winner is null ? null : winner == 0 ? overloads.SinglePath : closings[winner.Value - 1].Path, decision.Path);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OnlyRepeatedIndexersTheCallerAskedForAreGroupedInFirstReachedOrder()
    {
        var owner = HandBuiltModel.Class("Owner");
        var (first, second, once, unasked) = (Declare(owner, owner), Declare(owner, owner), Declare(owner, owner), Declare(owner, owner));
        List<ReachedIndexer> reached = [.. new[] { unasked, first, second, once, second, first, unasked }.Select(each => new ReachedIndexer(each, []))];

        Assert.Equal([first, first, second, second], IndexerWalk.Several([second, once, first], reached).Select(each => each.Indexer));
        Assert.Equal([unasked, first, second, once], IndexerWalk.Distinct(reached));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheSoleParameterStopsAtTheSecondTypeAndSkipsSeveralParameters()
    {
        var owner = HandBuiltModel.Class("Owner");
        var (left, right) = (Declare(owner, owner), Declare(owner, built.Type("Index")));
        var grid = new Indexer(owner, [new Parameter("x", owner), new Parameter("y", owner)], new MemberModifiers());
        var asked = new List<IIndexer>();

        IMistType written(ReachedIndexer each)
        {
            asked.Add(each.Indexer);
            return ((Indexer)each.Indexer).ParametersList[0].Type;
        }

        Assert.Same(owner, IndexerSelection.SoleParameter([.. Each(grid, left, left)], written));
        asked.Clear();
        Assert.Null(IndexerSelection.SoleParameter([.. Each(left, grid, right, left)], written));
        Assert.Equal([left, right], asked);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ConstraintsThenTheBaseThenAbstractsAreReachedBreadthFirstAndOnce()
    {
        var ancestor = HandBuiltModel.Class("Ancestor");
        var parent = HandBuiltModel.Class("Parent", ancestor);
        var shape = Shape("IShape");
        var root = HandBuiltModel.Class("Root", parent);
        root.BaseAbstractTypes.AddRange([shape, shape]);
        shape.BaseAbstractTypes.Add(shape);
        var other = Shape("IOther");
        var parameter = Constrained("T", root, other, root);
        parameter.ConstraintsList.Add(new TypeConstraint(parameter));
        Indexer[] expected = [.. new MemberType[] { root, other, parent, shape, ancestor }.Select(type => Declare(type, built.Type("Int32")))];

        Assert.Equal(expected, Indexability.Indexers(parameter));
        Assert.Null(Indexability.Paths(parameter, includeProjectedRange: false));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AProjectedRangeIsReachedOnRequestThroughConstraintsButNotFromABase(bool requested, bool constrained)
    {
        var parent = HandBuiltModel.Class("Parent");
        var receiver = HandBuiltModel.Class("Receiver", parent);
        var (own, inherited) = (Declare(receiver, built.Type("Int32")), Declare(parent, built.Type("Int32")));
        parent.ProjectedRangeIndexer = Ranged(parent);
        receiver.ProjectedRangeIndexer = Ranged(receiver);

        var reached = Indexability.Indexers(constrained ? Constrained("T", receiver) : receiver, requested);

        Assert.Equal(requested ? [own, receiver.ProjectedRangeIndexer, inherited] : [own, inherited], reached);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void EachDistinctClosingIsReachedAlongItsOwnPathAndCyclesEnd(bool generic, int count)
    {
        var (shape, key) = GenericShape();
        var indexer = Declare(shape, generic ? key : built.Type("Int32"));
        shape.BaseAbstractTypes.Add(new ConstructedType(shape, [new ConstructedType(shape, [key])]));
        var closings = new[] { "Int32", "Byte", "Int32" }.Select(name => built.Interner.GetOrCreateConstructedType(shape, [built.Type(name)])).ToList();
        var both = Shape("IBoth");
        both.BaseAbstractTypes.AddRange(closings);

        var reached = IndexerWalk.Reach(both, projected: false, new IndexerSite(null));

        Assert.Equal(count, reached.Count);
        Assert.All(reached, each => Assert.Same(indexer, each.Indexer));
        Assert.Equal(closings.Take(count), reached.Select(each => Assert.Single(each.Path)));
        Assert.Same(closings[0], Assert.Single(Indexability.Paths(both, includeProjectedRange: false)![indexer]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32", 0)]
    [InlineData("String", 1)]
    public void AParamsIndexerAtOneOfSeveralClosingsKeepsTheWrittenSlotAndClosedTarget(string argument, int winner)
    {
        var f = new BindingFragments();
        var (shape, key) = GenericShape();
        var array = f.Built.Type("Array<,>");
        var items = new Parameter("items", f.Built.Interner.GetOrCreateConstructedType(array, [key, f.Built.Interner.GetOrCreateUnknownValue(f.Built.Type("Int32"))]))
        {
            IsFlattened = true,
        };
        var indexer = new Indexer(key, [items], DeclarationFragments.Public) { DeclaringType = shape, Getter = new PropertyAccessor() };
        shape.IndexersList.Add(indexer);
        var closings = new[] { "Int32", "String" }.Select(name => f.Built.Interner.GetOrCreateConstructedType(shape, [f.Built.Type(name)])).ToList();
        var both = Shape("IBoth");
        both.BaseAbstractTypes.AddRange(closings);

        var choice = Indexability.Select(
            Indexability.Indexers(both), both, HandBuiltModel.Literal(f.Built.Type(argument)), f.Builder);

        Assert.Same(indexer, choice.Selected);
        Assert.Same(closings[winner], Assert.Single(choice.Path!));
        var match = Assert.Single(choice.Form.Arguments);
        Assert.Same(items, match.Declared);
        Assert.Same(f.Built.Type(argument), match.Target);
    }

    private static IEnumerable<ReachedIndexer> Each(params Indexer[] indexers)
    {
        return indexers.Select(indexer => new ReachedIndexer(indexer, []));
    }

    private static AbstractType Shape(string name)
    {
        return new DeclarationFragments().Abstract(name);
    }

    private static (AbstractType Shape, TypeParameter Key) GenericShape()
    {
        var shape = Shape("IShape<>");
        var key = new TypeParameter("K", 0, shape.Scope, shape);
        shape.TypeParametersList.Add(key);
        return (shape, key);
    }

    private static TypeParameter Constrained(string name, params IMistType[] bounds)
    {
        var parameter = new TypeParameter(name, 0, HandBuiltModel.Class("Host").Scope, null);
        parameter.ConstraintsList.AddRange(bounds.Select(bound => new TypeConstraint(bound)));
        return parameter;
    }

    private static Indexer Declare(MemberType owner, IMistType position)
    {
        var indexer = new Indexer(position, [new Parameter("at", position)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor(),
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private Indexer Ranged(MemberType owner)
    {
        return new Indexer(owner, [new Parameter("range", built.Type("Range"))], DeclarationFragments.Public) { DeclaringType = owner };
    }

    private sealed class Read(bool owned, bool copied, bool stays) : IConditionalRead
    {
        public bool IsOwned => owned;
        public bool IsCopiedSlot => copied;
        public bool CopiesOrAliases => stays;
    }

    private sealed class Choice(IIndexer? selected, bool ambiguous, bool taken) : IIndexerChoice
    {
        public IIndexer? Selected => selected;
        public bool IsAmbiguous => ambiguous;
        public bool TakesArgument => taken;
    }

    private sealed class Overloads(Indexer? projected) : IIndexerOverloads
    {
        public required Func<IReadOnlyList<IIndexer>, IIndexerChoice> Answer { get; init; }
        public List<(string Kind, IReadOnlyList<IIndexer> Candidates)> Calls { get; } = [];
        public List<IIndexer> Copies { get; } = [];
        public IReadOnlyList<IConstructedType> SinglePath { get; } = new List<IConstructedType>();

        public bool IsProjected(IIndexer indexer)
        {
            return ReferenceEquals(indexer, projected);
        }

        public IIndexer Close(ReachedIndexer reached)
        {
            var copy = new Indexer(reached.Indexer.Type, [], reached.Indexer.Modifiers);
            Copies.Add(copy);
            return copy;
        }

        public IReadOnlyList<IConstructedType> PathOf(IIndexer selected)
        {
            return SinglePath;
        }

        public IIndexerChoice Written(IReadOnlyList<IIndexer> candidates)
        {
            return Record("written", candidates);
        }

        public IIndexerChoice Projected(IReadOnlyList<IIndexer> candidates)
        {
            return Record("projected", candidates);
        }

        public IIndexerChoice Position(IReadOnlyList<IIndexer> candidates)
        {
            return Record("position", candidates);
        }

        private IIndexerChoice Record(string kind, IReadOnlyList<IIndexer> candidates)
        {
            Calls.Add((kind, candidates));
            return Answer(candidates);
        }
    }
}