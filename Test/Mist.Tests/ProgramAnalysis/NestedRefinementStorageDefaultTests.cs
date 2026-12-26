using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class NestedRefinementStorageDefaultTests
{
    [Fact]
    public void SharedStructDefaultsBoundLeafReadsByDepth()
    {
        const int depth = 8;
        var shapes = new GenericDefaultShapes();
        var leaf = new CountingTuple([shapes.Integer, shapes.Integer]);
        var current = HandBuiltModel.Struct("P0");
        _ = Slot(current, "Value", leaf);
        for(var i = 1; i <= depth; i++)
        {
            var parent = HandBuiltModel.Struct($"P{i}");
            _ = Slot(parent, "A", current);
            _ = Slot(parent, "B", current);
            current = parent;
        }

        Assert.True(StorageDefaults.HasDefault(current));
        Assert.InRange(leaf.Reads, 1, depth + 3);
    }

    [Fact]
    public void SharedGenericStructDefaultsBoundLeafReadsByDepth()
    {
        const int depth = 8;
        var shapes = new GenericDefaultShapes();
        var leaf = new CountingTuple([shapes.Integer, shapes.Integer]);
        var current = shapes.Box(isStruct: true, name: "P0");
        _ = Slot(current, "Counted", leaf);
        for(var i = 1; i <= depth; i++)
        {
            var parent = HandBuiltModel.Struct($"P{i}");
            var parameter = Parameter(parent);
            _ = Slot(parent, "A", Construct(current, parameter));
            _ = Slot(parent, "B", Construct(current, parameter));
            current = parent;
        }

        Assert.True(StorageDefaults.HasDefault(Construct(current, shapes.Integer)));
        Assert.InRange(leaf.Reads, 1, depth + 3);
    }

    [Fact]
    public void ASecondClosingMustAdmitItsOwnZero()
    {
        var shapes = new GenericDefaultShapes();
        var box = shapes.Box(isStruct: true);
        var positive = new HandBuiltRefinements().Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L);
        var pair = HandBuiltModel.Struct("Pair");
        _ = Slot(pair, "First", Construct(box, shapes.Integer));
        _ = Slot(pair, "Second", Construct(box, positive));

        Assert.False(StorageDefaults.HasDefault(pair));
    }

    private sealed class CountingTuple(IReadOnlyList<IMistType> elements) : MistType("Leaf", new Scope(null), null), ITupleType
    {
        public int Reads { get; private set; }

        public IReadOnlyList<IMistType> ElementTypes
        {
            get
            {
                Reads++;
                return elements;
            }
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public void AZeroedRefinementIsCheckedThroughEveryGenericStorageLayer(int depth, bool admitsZero)
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        IMistType value = refine.Refine(shapes.Integer, admitsZero ? ComparisonKind.GreaterThanOrEqual : ComparisonKind.GreaterThan, 0L);
        for(var i = 0; i < depth; i++)
        {
            value = Construct(shapes.Box(isStruct: true, name: $"Layer{i}"), value);
        }

        var owner = shapes.Type("Owner", isStruct: true);
        _ = Slot(owner, "Held", value);
        var slot = Assert.Single(InstanceStorage.Of(owner));

        Assert.Equal(!admitsZero, StorageDefaults.ZeroRefused(owner, slot));
        Assert.Equal(admitsZero, StorageDefaults.HasConstructorDefault(slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AZeroedRefinementIsCheckedWhereAClassRepeatsTheHolder(bool admitsZero)
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        var value = refine.Refine(shapes.Integer, admitsZero ? ComparisonKind.GreaterThanOrEqual : ComparisonKind.GreaterThan, 0L);
        var box = shapes.Box();
        var middle = shapes.Type("Middle");
        _ = Slot(middle, "Held", Construct(box, Parameter(middle)));

        Assert.Equal(admitsZero, StorageDefaults.Fills(Construct(box, Construct(middle, value))));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ADerivedClosingIsJudgedByTheZeroItsBaseStartsFrom(bool admitsZero, bool twoLevels)
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        MistType parent = Construct(shapes.Box(), refine.Refine(shapes.Integer, admitsZero ? ComparisonKind.GreaterThanOrEqual : ComparisonKind.GreaterThan, 0L));
        if(twoLevels)
        {
            var middle = shapes.Type("Middle");
            middle.BaseType = parent;
            parent = middle;
        }

        var derived = shapes.Type("Derived");
        derived.BaseType = parent;

        Assert.Same(admitsZero ? null : parent, StorageDefaults.BaseWithRefusedZero(derived));
        Assert.Equal(admitsZero, StorageDefaults.HasDefault(derived));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void AnObjectInitializerMustAssignEverySlotWhoseZeroIsRefused(bool own, bool inherited, bool constructs)
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        var positive = refine.Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L);
        var parent = shapes.Box();
        var pair = shapes.Type("Pair");
        var parameter = Parameter(pair);
        var first = Slot(pair, "First", parameter);
        _ = Slot(pair, "Count", shapes.Integer);
        pair.BaseType = Construct(parent, parameter);
        object[] assigned = [.. own ? [first] : Array.Empty<object>(), .. inherited ? [parent.FieldsList[0]] : Array.Empty<object>()];

        Assert.Equal(constructs, StorageDefaults.Constructs(Construct(pair, positive), assigned));
        Assert.True(StorageDefaults.Constructs(Construct(pair, shapes.Integer), []));
    }

    [Fact]
    public void AnInitializerReplacesTheRefinementsZero()
    {
        var refine = new HandBuiltRefinements();
        var shapes = new GenericDefaultShapes();
        var positive = refine.Refine(shapes.Integer, ComparisonKind.GreaterThan, 0L);
        var inner = shapes.Type("Inner", isStruct: true);
        _ = Slot(inner, "Positive", positive, HandBuiltModel.Literal(shapes.Integer, 1L));
        var outer = shapes.Type("Outer", isStruct: true);
        _ = Slot(outer, "Held", inner);

        Assert.False(StorageDefaults.ZeroRefused(outer, Assert.Single(InstanceStorage.Of(outer))));
    }
}