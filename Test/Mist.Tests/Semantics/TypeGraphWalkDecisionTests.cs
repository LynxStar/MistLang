using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypeGraphWalkDecisionTests
{
    [Fact]
    public void TheWalkAndQueriesComeFromTheSelectedAssemblyWithNoCoreFallback()
    {
        var selected = typeof(TypeGraphWalkDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(selected, typeof(TypeGraphWalk).Assembly.GetName().Name);
        Assert.Equal(selected, typeof(ParameterOccurrenceQuery).Assembly.GetName().Name);
        if(selected != "Mist.Core")
        {
            Assert.Null(typeof(TypeParts).Assembly.GetType(typeof(TypeGraphWalk).FullName!));
            Assert.Null(typeof(TypeParts).Assembly.GetType(typeof(ParameterOccurrenceQuery).FullName!));
        }
    }

    [Fact]
    public void FacadeMasksKeepTheContractBits()
    {
        foreach(var role in Enum.GetValues<TypePart>())
        {
            Assert.Equal((int)role, (int)Enum.Parse<TypeWalkRole>(role.ToString()));
        }
    }

    [Theory]
    [InlineData(TypeWalkRole.TypeArgument)]
    [InlineData(TypeWalkRole.DependentArgument)]
    [InlineData(TypeWalkRole.Enclosing)]
    [InlineData(TypeWalkRole.Constituent)]
    [InlineData(TypeWalkRole.TupleElement)]
    [InlineData(TypeWalkRole.FunctionInput)]
    [InlineData(TypeWalkRole.Result)]
    [InlineData(TypeWalkRole.Qualification)]
    [InlineData(TypeWalkRole.RefinedBase)]
    [InlineData(TypeWalkRole.AliasTarget)]
    [InlineData(TypeWalkRole.SpreadOperand)]
    [InlineData(TypeWalkRole.LiftedDomain)]
    [InlineData(TypeWalkRole.PackElement)]
    public void ASequenceOrSingleChildRequiresItsSelectedRole(TypeWalkRole role)
    {
        var root = HandBuiltModel.Class("Root");
        var leaf = HandBuiltModel.Class("Leaf");
        var adapter = new Projection();
        adapter.Shapes[root] = new TypeWalkShape(role, [leaf], role, leaf);
        var visited = new List<IMistType>();

        TypeGraphWalk.Visit(root, 0, adapter, visited.Add);
        Assert.Equal([root], visited);
        visited.Clear();
        TypeGraphWalk.Visit(root, role, adapter, visited.Add);
        Assert.Equal([root, leaf, leaf], visited);
    }

    [Theory]
    [InlineData(TypeWalkRole.TypeArgument, false)]
    [InlineData(TypeWalkRole.DependentArgument, true)]
    [InlineData(TypeWalkRole.Arguments, false)]
    public void ArgumentFilteringUsesTheOrdinalOnlyForPartialMasks(TypeWalkRole parts, bool dependentOnly)
    {
        var root = HandBuiltModel.Class("Root");
        var ordinary = HandBuiltModel.Class("Ordinary");
        var dependent = HandBuiltModel.Class("Dependent");
        var adapter = new Projection { DependentOrdinal = 1 };
        adapter.Shapes[root] = new TypeWalkShape(TypeWalkRole.Arguments, [ordinary, dependent]);
        var visited = new List<IMistType>();

        TypeGraphWalk.Visit(root, parts, adapter, visited.Add);

        Assert.Equal(parts == TypeWalkRole.Arguments ? [root, ordinary, dependent] : dependentOnly ? [root, dependent] : [root, ordinary], visited);
        Assert.Equal(parts == TypeWalkRole.Arguments ? 0 : 2, adapter.DependenceReads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CyclesArePathLocalAndTheChildOrderIsExplicit(bool childFirst)
    {
        var root = HandBuiltModel.Class("Root");
        var child = HandBuiltModel.Class("Child");
        var leaf = HandBuiltModel.Class("Leaf");
        var adapter = new Projection();
        adapter.Shapes[root] = new TypeWalkShape(TypeWalkRole.TupleElement, [root, leaf, leaf], TypeWalkRole.Result, child, childFirst);
        var visited = new List<IMistType>();

        TypeGraphWalk.Visit(root, TypeWalkRole.Structure, adapter, visited.Add);

        Assert.Equal(childFirst ? [root, child, leaf, leaf] : [root, leaf, leaf, child], visited);
    }

    [Fact]
    public void AMatchStopsBeforeProjectingItsShapeOrVisitingLaterSiblings()
    {
        var root = HandBuiltModel.Class("Root");
        var first = HandBuiltModel.Class("First");
        var later = HandBuiltModel.Class("Later");
        var adapter = new Projection();
        adapter.Shapes[root] = new TypeWalkShape(TypeWalkRole.TupleElement, [first, later], TypeWalkRole.Result, later);
        var visited = new List<IMistType>();

        Assert.True(TypeGraphWalk.Any(root, TypeWalkRole.Structure, adapter, part =>
        {
            visited.Add(part);
            return ReferenceEquals(part, first);
        }));

        Assert.Equal([root, first], visited);
        Assert.Equal([root], adapter.Described);
    }

    [Fact]
    public void AReplacementStopsDescentAndCopyOnChangeKeepsTheOriginalList()
    {
        var root = HandBuiltModel.Class("Root");
        var first = HandBuiltModel.Class("First");
        var replacement = HandBuiltModel.Class("Replacement");
        var adapter = new Projection();
        IMistType[] original = [first, first];
        adapter.Shapes[root] = new TypeWalkShape(TypeWalkRole.TupleElement, original);

        Assert.Same(root, TypeGraphWalk.Rewrite(root, TypeWalkRole.Structure, adapter, part => part));
        Assert.Empty(adapter.Rebuilt);
        adapter.Described.Clear();
        Assert.Same(root, TypeGraphWalk.Rewrite(root, TypeWalkRole.Structure, adapter,
            part => ReferenceEquals(part, first) ? replacement : part));

        var copied = Assert.Single(adapter.Rebuilt);
        Assert.NotSame(original, copied);
        Assert.Equal([replacement, replacement], copied);
        Assert.Equal([first, first], original);
        Assert.Equal([root], adapter.Described);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AliasTargetsAreSearchableButNeverRewritten(bool rewriting)
    {
        var alias = HandBuiltModel.Class("Alias");
        var leaf = HandBuiltModel.Class("Leaf");
        var adapter = new Projection();
        adapter.Shapes[alias] = new TypeWalkShape(0, [], TypeWalkRole.AliasTarget, leaf, isAlias: true);
        var visited = new List<IMistType>();
        if(rewriting)
        {
            Assert.Same(alias, TypeGraphWalk.Rewrite(alias, TypeWalkRole.AliasTarget, adapter, part => { visited.Add(part); return part; }));
        }
        else
        {
            TypeGraphWalk.Visit(alias, TypeWalkRole.AliasTarget, adapter, visited.Add);
        }

        Assert.Equal(rewriting ? [alias] : [alias, leaf], visited);
        Assert.Empty(adapter.Rebuilt);
    }

    [Fact]
    public void MentionsNormalizesPackElementsAndStopsBeforeLaterShapes()
    {
        var root = HandBuiltModel.Class("Root");
        var element = HandBuiltModel.Class("Element");
        var pack = HandBuiltModel.Class("Pack");
        var later = HandBuiltModel.Class("Later");
        var adapter = new Projection { ParameterType = element, Pack = pack };
        adapter.Shapes[root] = new TypeWalkShape(TypeWalkRole.TupleElement, [element, later]);

        Assert.True(ParameterOccurrenceQuery.Mentions(root, pack, adapter));
        Assert.Equal([root], adapter.Described);
        Assert.False(ParameterOccurrenceQuery.Mentions(root, element, adapter));
        Assert.Same(pack, Assert.Single(ParameterOccurrenceQuery.In(root, adapter)));
    }

    [Theory]
    [InlineData(TypeWalkRole.TypeArgument, true, true, true)]
    [InlineData(TypeWalkRole.DependentArgument, true, false, true)]
    [InlineData(TypeWalkRole.Enclosing, true, true, true)]
    [InlineData(TypeWalkRole.Constituent, true, true, true)]
    [InlineData(TypeWalkRole.TupleElement, true, true, true)]
    [InlineData(TypeWalkRole.FunctionInput, true, true, true)]
    [InlineData(TypeWalkRole.Result, true, true, true)]
    [InlineData(TypeWalkRole.Qualification, false, false, false)]
    [InlineData(TypeWalkRole.RefinedBase, true, true, true)]
    [InlineData(TypeWalkRole.AliasTarget, true, true, true)]
    [InlineData(TypeWalkRole.SpreadOperand, true, false, false)]
    [InlineData(TypeWalkRole.LiftedDomain, true, false, false)]
    [InlineData(TypeWalkRole.PackElement, true, false, true)]
    public void EachQueryFollowsOnlyItsOwnRoles(TypeWalkRole role, bool occurrence, bool unknown, bool capture)
    {
        var root = HandBuiltModel.Class("Root");
        var leaf = HandBuiltModel.Class("Leaf");
        var adapter = new Projection { ParameterType = leaf, Unknown = leaf, Captured = leaf };
        adapter.Shapes[root] = new TypeWalkShape(role, [leaf]);

        Assert.Equal(occurrence ? [leaf] : [], ParameterOccurrenceQuery.In(root, adapter));
        Assert.Equal(occurrence, ParameterOccurrenceQuery.Mentions(root, leaf, adapter));
        Assert.Equal(unknown, ParameterOccurrenceQuery.BearsUnknown(root, adapter));
        Assert.Equal(capture, ParameterOccurrenceQuery.BearsCapture(root, adapter, found => ReferenceEquals(found, leaf)));
        Assert.False(ParameterOccurrenceQuery.BearsCapture(root, adapter, _ => false));
    }

    private sealed class Projection : ITypeWalkAdapter
    {
        public Dictionary<IMistType, TypeWalkShape> Shapes { get; } = new(ReferenceEqualityComparer.Instance);
        public List<IMistType> Described { get; } = [];
        public List<IReadOnlyList<IMistType>> Rebuilt { get; } = [];
        public int DependentOrdinal { get; init; } = -1;
        public int DependenceReads { get; private set; }
        public IMistType? ParameterType { get; init; }
        public IMistType? Pack { get; init; }
        public IMistType? Unknown { get; init; }
        public IMistType? Captured { get; init; }

        public IEqualityComparer<IMistType> IdentityComparer => ReferenceEqualityComparer.Instance;

        public TypeWalkShape? Describe(IMistType type)
        {
            Described.Add(type);
            return Shapes.GetValueOrDefault(type);
        }

        public bool IsDependentArgument(IMistType owner, int ordinal)
        {
            DependenceReads++;
            return ordinal == DependentOrdinal;
        }

        public IMistType Rebuild(IMistType original, TypeWalkShape shape, IReadOnlyList<IMistType> items, IMistType child)
        {
            Rebuilt.Add(items);
            return original;
        }

        public bool IsUnknown(IMistType type)
        {
            return ReferenceEquals(type, Unknown);
        }

        public IMistType? Parameter(IMistType type)
        {
            return ReferenceEquals(type, ParameterType) ? type : null;
        }

        public IMistType? PackRoot(IMistType type)
        {
            return Pack;
        }

        public bool IsDeclaration(IMistType type)
        {
            return false;
        }

        public IReadOnlyList<IMistType> Parameters(IMistType declaration)
        {
            return [];
        }

        public object? Capture(IMistType type)
        {
            return ReferenceEquals(type, Captured) ? type : null;
        }
    }
}