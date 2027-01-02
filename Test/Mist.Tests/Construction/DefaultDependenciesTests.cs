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

[Trait("Tier", "1")]
public sealed class DefaultDependenciesTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly CountingSources sources = new();

    [Fact]
    public void AnAnswerCutShortByACycleIsReadAgainAndACompleteOneIsNot()
    {
        var leaf = shapes.Box(name: "Leaf");
        var first = shapes.Box(name: "First");
        var second = shapes.Type("Second");
        _ = Slot(first, "Next", Construct(second, first.TypeParametersList[0]));
        _ = Slot(second, "Next", Construct(first, Parameter(second)));
        var owner = shapes.Type("Owner");
        var parameter = Parameter(owner);
        _ = Slot(owner, "A", Construct(first, shapes.Integer));
        _ = Slot(owner, "B", Construct(second, parameter));
        _ = Slot(owner, "C", Construct(leaf, shapes.Integer));
        _ = Slot(owner, "D", Construct(leaf, shapes.String));
        var dependencies = new DefaultDependencies(sources);

        Assert.Equal([parameter], dependencies.ZeroNeeded(owner), ReferenceEqualityComparer.Instance);
        Assert.Equal([1, 2, 2, 1], new[] { owner, first, second, leaf }.Select(sources.ReadsOf));
        Assert.Equal(second.TypeParametersList, dependencies.ZeroNeeded(second), ReferenceEqualityComparer.Instance);
    }

    [Fact]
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
        Assert.Equal(expected, new DefaultDependencies(sources).ZeroNeeded(inner), ReferenceEqualityComparer.Instance);

        _ = Slot(inner, "All", new TupleType([new SpreadType(pack)]));
        Assert.Equal([enclosing, before, pack, after], new DefaultDependencies(sources).ZeroNeeded(inner), ReferenceEqualityComparer.Instance);
    }

    [Theory]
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

        Assert.Equal(expected, new DefaultDependencies(sources).ReachesItself(node));
    }

    [Fact]
    public void ATailIntoACycleDoesNotReturnAndLeavesTheCycleUndecided()
    {
        var first = shapes.Type("First");
        var second = shapes.Type("Second");
        _ = Slot(first, "Next", second);
        _ = Slot(second, "Next", first);
        var tail = shapes.Type("Tail");
        _ = Slot(tail, "Next", first);
        var dependencies = new DefaultDependencies(sources);

        Assert.False(dependencies.ReachesItself(tail));
        Assert.True(dependencies.ReachesItself(second));
        Assert.True(dependencies.ReachesItself(first));
    }

    [Fact]
    public void TheWalkStopsAtTheFirstPathBack()
    {
        var node = shapes.Type("Node");
        var later = shapes.Type("Later");
        _ = Slot(node, "Next", new TupleType([node, later]));
        _ = Slot(node, "Later", later);

        Assert.True(new DefaultDependencies(sources).ReachesItself(node));
        Assert.Equal(0, sources.ReadsOf(later));
    }

    [Fact]
    public void ADeclarationSharedByManyPathsIsWalkedOnce()
    {
        var bottom = shapes.Box(isStruct: true);
        var top = (ConcreteType)SharedChain(bottom, 30, shapes.Integer, tupleArgument: false).Definition;
        var dependencies = new DefaultDependencies(sources);

        Assert.False(dependencies.ReachesItself(top));
        var reads = sources.ReadsOf(bottom);
        Assert.False(dependencies.ReachesItself(bottom));
        Assert.Equal(2, reads);
        Assert.Equal(reads, sources.ReadsOf(bottom));
    }

    [Fact]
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
        private readonly List<IConcreteType> reads = [];

        public int ReadsOf(IConcreteType declaration)
        {
            return reads.Count(read => ReferenceEquals(read, declaration));
        }

        public IEnumerable<IMistType> ZeroSources(IConcreteType declaration)
        {
            reads.Add(declaration);
            return DefaultSources.Instance.ZeroSources(declaration);
        }

        public ITupleType? NewtypeShape(IMistType type)
        {
            return DefaultSources.Instance.NewtypeShape(type);
        }

        public IReadOnlyList<IMistType>? PackElements(IMistType type)
        {
            return DefaultSources.Instance.PackElements(type);
        }

        public IMistType? SpreadOperand(IMistType type)
        {
            return DefaultSources.Instance.SpreadOperand(type);
        }

        public ITypeParameter? PackOf(ITypeParameter parameter)
        {
            return DefaultSources.Instance.PackOf(parameter);
        }

        public IDefaultClosing Closing(IConstructedType construction)
        {
            return DefaultSources.Instance.Closing(construction);
        }
    }
}