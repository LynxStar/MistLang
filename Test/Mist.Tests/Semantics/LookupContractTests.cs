using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class LookupContractTests
{
    private readonly ClassType owner = HandBuiltModel.Class("Owner");

    [Theory]
    [InlineData("Item1", 1)]
    [InlineData("Item20", 20)]
    [InlineData("Item2147483647", int.MaxValue)]
    [InlineData("Item2147483648", null)]
    [InlineData("Item21474836470", null)]
    [InlineData("Item0", null)]
    [InlineData("Item01", null)]
    [InlineData("Item1x", null)]
    [InlineData("Item", null)]
    [InlineData("item1", null)]
    public void AProjectionIndexIsAPositiveDecimalThatFitsAnInt(string name, int? expected)
    {
        Assert.Equal(expected, SpreadProjectionName.IndexOf("Item", name));
    }

    [Fact]
    public void ACopiedFieldResultChangesOnlyWhatItsMethodNames()
    {
        var built = new HandBuiltModel();
        var tuple = built.Interner.GetOrCreateTupleType([built.Type("Int32")]);
        var field = Field("first");
        var other = Field("second");
        var path = new[] { built.Interner.GetOrCreateConstructedType(HandBuiltModel.Class("Base<>"), [built.Type("Int32")]) };
        var plain = new FieldResult(field, owner, []);

        var copied = Assert.IsType<FieldResult>(plain.AtTuplePosition(tuple, 2).Along(path).Reading(other).Within(owner, isWithinEncloser: true));

        Assert.Same(other, copied.Field);
        Assert.Same(owner, copied.DeclaringType);
        Assert.Same(path, copied.BaseConstructions);
        Assert.Equal((tuple, 2), copied.TuplePosition);
        Assert.Same(owner, copied.Encloser);
        Assert.True(copied.IsWithinEncloser);
        Assert.Same(field, plain.Field);
        Assert.Empty(plain.BaseConstructions);
        Assert.Null(plain.TuplePosition);
        Assert.Null(plain.Encloser);
    }

    [Fact]
    public void ResultsAndNamingsAreEqualOnlyToThemselves()
    {
        var node = HandBuiltModel.Node();

        Assert.NotEqual(new TypeResult(owner), new TypeResult(owner));
        Assert.NotEqual(new TypeNaming(owner, node, null, null), new TypeNaming(owner, node, null, null));
    }

    [Fact]
    public void AnAmbiguityListsMethodsThenTypesFieldsPropertiesAndTheRestAtTheNearestDepth()
    {
        var methods = new MethodGroupResult([]);
        var type = new TypeResult(owner);
        var field = new FieldResult(Field("name"), owner, []);
        var property = new PropertyResult(new Property("name", ErrorType.Instance, DeclarationFragments.Public), owner, []);
        var rest = new NamespaceResult("name");
        var candidates = new NearestCandidates();
        foreach(var result in new LookupResult[] { rest, property, field, type })
        {
            candidates.Add(result, depth: 1);
        }

        candidates.Add(new TypeResult(owner), depth: 2);

        var ambiguous = Assert.IsType<AmbiguousResult>(candidates.Decide(methods, methodDepth: 1));
        Assert.Equal([methods, type, field, property, rest], ambiguous.Candidates);
        Assert.Equal(1, ambiguous.Depth);
        Assert.Same(methods, candidates.Decide(methods, methodDepth: 0));
        _ = Assert.IsType<NotFoundResult>(new NearestCandidates().Decide(methods: null, methodDepth: 0));
    }

    [Fact]
    public void TheDeclaringChainIsListedInnermostFirst()
    {
        var inner = new ClassType("Inner", "Probe", owner.Scope, owner, null);

        Assert.Equal<IMistType>([inner, owner], DeclaringChain.Outward(inner));
        Assert.Empty(DeclaringChain.Outward(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AClosedFrameHandsItsFailureAndNothingElseToTheEnclosingOne(bool fails)
    {
        var outer = new ResolutionFrame(null);
        var inner = new ResolutionFrame(outer);
        var before = inner.Answer(owner);
        if(fails)
        {
            inner.Fail();
        }

        Assert.False(outer.IsFailed);
        Assert.Same(outer, inner.Close());
        Assert.Equal(fails, outer.IsFailed);
        Assert.Equal(fails, inner.Answer(owner).IsFailed);
        Assert.False(before.IsFailed);
        Assert.Null(outer.Close());
    }

    private static Field Field(string name)
    {
        return new Field(name, ErrorType.Instance, default, default);
    }
}