using System.Reflection;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Construction;

public sealed class DefaultDependenciesTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly CountingSources sources = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AnAnswerCutShortByACycleIsReadAgainAndACompleteOneIsNot()
    {
        var leaf = shapes.Type("Leaf");
        var first = shapes.Type("First");
        var second = shapes.Type("Second");
        var value = Parameter(first);
        var next = Parameter(second);
        sources.Set(leaf, Parameter(leaf));
        sources.Set(first, value, Construct(second, value));
        sources.Set(second, Construct(first, next));
        var owner = shapes.Type("Owner");
        var parameter = Parameter(owner);
        _ = Parameter(owner, "Unused");
        sources.Set(owner, Construct(first, shapes.Integer), Construct(second, parameter),
            Construct(leaf, shapes.Integer), Construct(leaf, shapes.String));
        var dependencies = new DefaultDependencies(sources);

        Assert.Equal([parameter], dependencies.ZeroNeeded(owner), ReferenceEqualityComparer.Instance);
        Assert.Equal([1, 2, 2, 1], new[] { owner, first, second, leaf }.Select(sources.ReadsOf));
        Assert.Equal(second.TypeParametersList, dependencies.ZeroNeeded(second), ReferenceEqualityComparer.Instance);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ParametersComeInScopeOrderAndElementsInIndexOrderWhateverStorageDeclaresFirst()
    {
        var outer = shapes.Type("Outer");
        var enclosing = Parameter(outer, "A");
        var inner = new StructType("Inner", "Probe", new Scope(null), outer, null);
        var before = Parameter(inner, "B");
        var pack = Pack(inner);
        var after = Parameter(inner, "C");
        foreach(var held in (IMistType[])[after, pack.ElementAt(2), pack.ElementAt(0), before, pack.ElementAt(1), enclosing])
        {
            _ = Slot(inner, held.Name, held);
        }

        IMistType[] expected = [enclosing, before, pack.ElementAt(0), pack.ElementAt(1), pack.ElementAt(2), after];
        Assert.Equal(expected, new DefaultDependencies(DefaultSources.Instance).ZeroNeeded(inner), ReferenceEqualityComparer.Instance);

        _ = Slot(inner, "All", new TupleType([new SpreadType(pack)]));
        Assert.Equal([enclosing, before, pack, after], new DefaultDependencies(DefaultSources.Instance).ZeroNeeded(inner), ReferenceEqualityComparer.Instance);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("itself", true)]
    [InlineData("another", true)]
    [InlineData("base", true)]
    [InlineData("tuple", true)]
    [InlineData("refinement", true)]
    [InlineData("newtype", true)]
    [InlineData("pack", true)]
    [InlineData("zeroed argument", true)]
    [InlineData("unzeroed argument", false)]
    [InlineData("initializer", false)]
    [InlineData("failed", false)]
    public void ADefaultReturnsToItselfOnlyThroughStorageItZeroes(string path, bool expected)
    {
        var node = shapes.Type("Node");
        var tag = shapes.Type("Tag");
        _ = Parameter(tag);
        var another = shapes.Type("Another");
        _ = Slot(another, "Back", node);
        var wrap = new TupleNewtype("Wrap", "Probe", new Scope(null), null);
        wrap.Shape = new TupleType([shapes.Integer, Parameter(wrap)]);
        var spread = new TupleNewtype("Spread", "Probe", new Scope(null), null);
        spread.Shape = new TupleType([new SpreadType(Pack(spread))]);

        if(path == "base")
        {
            node.BaseType = another;
        }
        else
        {
            var next = path switch
            {
                "another" => another,
                "tuple" => new TupleType([shapes.Integer, node]),
                "refinement" => new RefinedType(node, HandBuiltModel.Node()),
                "newtype" => Construct(wrap, node),
                "pack" => Construct(spread, new LiftedType(shapes.Integer, new TypePackValue([shapes.Integer, node]))),
                "zeroed argument" => Construct(shapes.Box(), Construct(shapes.Box(name: "Inner"), node)),
                "unzeroed argument" => Construct(tag, node),
                _ => (IMistType)node,
            };
            node.FieldsList.Add(new Field("Next", next, default, default)
            {
                TypeIsFailed = path == "failed",
                Initializer = path == "initializer" ? HandBuiltModel.Literal(node) : null,
            });
        }

        Assert.Equal(expected, new DefaultDependencies(DefaultSources.Instance).ReachesItself(node));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ATailIntoACycleDoesNotReturnAndLeavesTheCycleUndecided()
    {
        var first = shapes.Type("First");
        var second = shapes.Type("Second");
        sources.Set(first, second);
        sources.Set(second, first);
        var tail = shapes.Type("Tail");
        sources.Set(tail, first);
        var dependencies = new DefaultDependencies(sources);

        Assert.False(dependencies.ReachesItself(tail));
        Assert.True(dependencies.ReachesItself(second));
        Assert.True(dependencies.ReachesItself(first));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheWalkStopsAtTheFirstPathBack()
    {
        var node = shapes.Type("Node");
        var later = shapes.Type("Later");
        sources.Set(node, new TupleType([node, later]), later);
        sources.Set(later);

        Assert.True(new DefaultDependencies(sources).ReachesItself(node));
        Assert.Equal(0, sources.ReadsOf(later));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ADeclarationSharedByManyPathsIsWalkedOnce()
    {
        var bottom = shapes.Type("Bottom", isStruct: true);
        sources.Set(bottom, Parameter(bottom));
        var top = bottom;
        for(var depth = 1; depth <= 30; depth++)
        {
            var parent = shapes.Type($"P{depth}", isStruct: true);
            var child = Construct(top, Parameter(parent));
            sources.Set(parent, child, child);
            top = parent;
        }

        var dependencies = new DefaultDependencies(sources);

        Assert.False(dependencies.ReachesItself(top));
        var reads = sources.ReadsOf(bottom);
        Assert.False(dependencies.ReachesItself(bottom));
        Assert.Equal(2, reads);
        Assert.Equal(reads, sources.ReadsOf(bottom));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheSelectedAssemblyDecidesAndTheCompilerHoldsNoTwinBesideIt()
    {
        var target = typeof(DefaultDependenciesTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Type[] decisions = [typeof(DefaultDependencies), typeof(IDefaultSources), typeof(IDefaultClosing)];
        Assert.All(decisions, type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.All(decisions, type => Assert.Equal(target == "Mist.Core", typeof(Defaultability).Assembly.GetType(type.FullName!) is not null));
    }

    private static TypeParameter Pack(ConcreteType owner)
    {
        var pack = Parameter(owner, "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        return pack;
    }

    private sealed class CountingSources : IDefaultSources
    {
        private readonly Dictionary<IConcreteType, IMistType[]> sources = new(ReferenceEqualityComparer.Instance);
        private readonly List<IConcreteType> reads = [];

        public void Set(IConcreteType declaration, params IMistType[] types)
        {
            sources.Add(declaration, types);
        }

        public int ReadsOf(IConcreteType declaration)
        {
            return reads.Count(read => ReferenceEquals(read, declaration));
        }

        public IEnumerable<IMistType> ZeroSources(IConcreteType declaration)
        {
            reads.Add(declaration);
            return sources[declaration];
        }

        public ITupleType? NewtypeShape(IMistType type)
        {
            return null;
        }

        public IReadOnlyList<IMistType>? PackElements(IMistType type)
        {
            return null;
        }

        public IMistType? SpreadOperand(IMistType type)
        {
            return null;
        }

        public ITypeParameter? PackOf(ITypeParameter parameter)
        {
            return null;
        }

        public IDefaultClosing Closing(IConstructedType construction)
        {
            return new StubClosing(construction.TypeArguments);
        }
    }

    private sealed class StubClosing(IReadOnlyList<IMistType> arguments) : IDefaultClosing
    {
        public IMistType ArgumentFor(ITypeParameter parameter)
        {
            return arguments[parameter.Ordinal];
        }
    }
}