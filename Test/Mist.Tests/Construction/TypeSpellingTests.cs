using System.Reflection;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeSpellingTests
{
    private readonly HandBuiltSlots slots = new();

    [Fact]
    public void TheSelectedTargetDecidesTheSpelling()
    {
        var selected = typeof(TypeSpellingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All([typeof(TypeSpelling), typeof(ITypeReading), typeof(SpellingMode)], type => Assert.Equal(selected, type.Assembly.GetName().Name));
        Assert.Equal(typeof(TypeSpelling).Assembly == typeof(TypeDisplay).Assembly, selected == typeof(TypeDisplay).Assembly.GetName().Name);
    }

    [Fact]
    public void EveryKeywordSpellsItsStandardTypeAndNoOther()
    {
        Assert.All([.. WellKnownTypes.PrimitiveTypes, WellKnownTypes.Void], known =>
        {
            Assert.Equal(known.Keyword, TypeDisplay.Mist(slots.Refinements.Built.Type(known.Name)));
            Assert.Equal(known.Keyword, TypeDisplay.QualifiedMist(slots.Refinements.Built.Type(known.Name), null));
            Assert.Equal(known.Name, TypeDisplay.Mist(HandBuiltModel.Class(known.Name)));
        });
    }

    [Fact]
    public void ANestedClosingKeepsItsOwnersArguments()
    {
        var owner = new ConstructedType(HandBuiltModel.Class("Outer<>"), [slots.Int]);
        var nested = new ConstructedType(HandBuiltModel.Class("Inner<>"), [HandBuiltModel.Class("Leaf")], owner);

        Assert.Equal("Outer<int>.Inner<Leaf>", TypeDisplay.Mist(nested));
        Assert.Equal("Outer<int>.Inner<Leaf>", TypeDisplay.Structural(nested));
        Assert.Equal("Probe.Outer<int>.Inner<Probe.Leaf>", TypeDisplay.QualifiedMist(nested, null));
        Assert.Equal("Probe.Outer<int>.Inner<T>", TypeDisplay.QualifiedMist(nested, "<T>"));
    }

    [Fact]
    public void FormsWithoutADeclarationSpellTheirPartsInOrder()
    {
        var text = slots.Refinements.String;
        var pair = new TupleType([slots.Int, text]);

        Assert.Equal("(int, string)", TypeDisplay.Mist(new NamedTupleType(pair, ["x", null])));
        Assert.Equal("pure func<int, (int, string), string>", TypeDisplay.Mist(new FunctionType([slots.Int, pair], text, isPure: true)));
        Assert.Equal("readonly ref int | string", TypeDisplay.Mist(new UnionType([new QualifiedType(slots.Int, OwnershipKind.ReadonlyRef), text])));
        Assert.Equal("{ Size: Standard.Int32 }", TypeDisplay.Mist(new AnonymousType(["Size"], [slots.Int])));
        Assert.Equal("method group", TypeDisplay.Mist(MethodGroupType.Instance));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, "Cell<owned Leaf>", "Probe.Cell<owned Leaf>")]
    [InlineData(OwnershipKind.Unrestricted, "Cell<Leaf>", "Probe.Cell<Leaf>")]
    public void AnOwnershipProjectionIsSpelledAsItsSource(OwnershipKind mode, string expected, string qualified)
    {
        var source = HandBuiltModel.Class("Cell<>");
        var variant = new ClassType("CellVariant<>", "Probe", null, null, null) { ProjectionSource = source, ProjectionMode = mode };
        variant.TypeParametersList.Add(new TypeParameter("T", 0, variant.Scope, variant) { ProjectedOwnership = mode });
        var closed = new ConstructedType(variant, [HandBuiltModel.Class("Leaf")]);

        Assert.Equal(expected, TypeDisplay.Mist(closed));
        Assert.Equal(qualified, TypeDisplay.QualifiedMist(closed, null));
        Assert.Equal("Cell", TypeDisplay.Mist(variant));
    }

    [Fact]
    public void ACallersSpellingIsAskedForInTheOrderTheTextIsWritten()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring"), "Capacity", slots.Int);
        var first = new ConstructedType(ring, [slots.Literal(1)]);
        var array = new ConstructedType(slots.Array, [first, slots.Literal(2)]);
        var last = new ConstructedType(ring, [slots.Literal(3)], new ConstructedType(ring, [slots.Literal(4)]));
        var asked = new List<string>();

        var spelled = TypeDisplay.Mist(new TupleType([array, last]), (closing, ordinal) =>
        {
            asked.Add(closing.TypeArguments[ordinal].Name);
            return ordinal == 1 ? "two" : null;
        });

        Assert.Equal("(Ring<1>[two], Ring<4>.Ring<3>)", spelled);
        Assert.Equal(["1", "2", "4", "3"], asked);
    }

    [Theory]
    [InlineData(null, "Span<int>", 1)]
    [InlineData("n", "Span<int, n>", 2)]
    public void AnErasedSpanLengthIsShownOnlyWhenTheCallerSpellsIt(string? length, string expected, int times)
    {
        var asked = 0;

        var spelled = TypeDisplay.Mist(ErasedSpan(), (_, _) =>
        {
            asked++;
            return length;
        });

        Assert.Equal(expected, spelled);
        Assert.Equal(times, asked);
    }

    [Fact]
    public void CandidatesThatReadAlikeKeepSeparateStructuralGroups()
    {
        var span = ErasedSpan();
        var sized = new ConstructedType(span.Definition, [slots.Int, slots.Literal(3)]);
        Constructor[] candidates = [Taking(span), Taking(sized), Taking(ErasedSpan(span.Definition))];

        var group = Assert.Single(OverloadFailure.PrintAlike(candidates, forResolution: true));

        Assert.Equal([candidates[0], candidates[2]], group);
        Assert.Equal("Span<int, int>", TypeDisplay.Structural(span));
        Assert.Equal("(Span<int>), (Span<int, 3>), (Span<int>)", OverloadFailure.DescribeSignatures(candidates));
    }

    [Fact]
    public void ARefinementShowsItsArgumentsOnlyWhenAllAreClosed()
    {
        var alias = new TypeAlias("Between<,>", "Probe", null, null, new Generated.TypeAliasDeclarationNode());
        var low = new TypeParameter("Low", 0, alias.Scope, alias) { IsDependent = true };
        var high = new TypeParameter("High", 1, alias.Scope, alias) { IsDependent = true };
        alias.TypeParametersList.AddRange([low, high]);
        var declared = new RefinedType(slots.Int, HandBuiltModel.Node(), "Between<,>");

        var closed = new RefinedType(declared, slots.Int, new Dictionary<TypeParameter, IMistType> { [high] = slots.Literal(9), [low] = slots.Literal(1) });
        var open = new RefinedType(declared, slots.Int, new Dictionary<TypeParameter, IMistType> { [high] = slots.Literal(9) });

        Assert.Equal("Between<1, 9>", TypeDisplay.Mist(closed));
        Assert.Equal("Between", TypeDisplay.Mist(open));
    }

    [Fact]
    public void OnlyAValueOutsideASlotIsASlotRead()
    {
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring"), "Capacity", slots.Int);
        var unknown = new UnknownValueType(slots.Int);
        var captured = slots.Capture(new LocalVariable("n", slots.ZeroOrPositive)).Value;
        var held = new ParameterValue(new Parameter("n", slots.Int), slots.Int, HandBuiltModel.Node());

        Assert.All<IMistType>(
            [slots.Literal(4), unknown, captured, new TupleType([slots.Int, captured]), new FunctionType([], unknown), HandBuiltModel.Refined(unknown),
                new ConstructedType(ring, [slots.Literal(1)], new ConstructedType(HandBuiltModel.Class("Outer<>"), [captured]))],
            type => Assert.True(TypeDisplay.HoldsSlotRead(type)));
        Assert.All(
            [slots.Int, held, slots.Closed(ring, captured), new TupleType([slots.Literal(4)]), HandBuiltModel.Refined(unknown, "Named"),
                new QualifiedType(captured, OwnershipKind.Owned), new LiftedType(slots.Int, new TypePackValue([captured]))],
            type => Assert.False(TypeDisplay.HoldsSlotRead(type)));
    }

    private ConstructedType ErasedSpan(IMistType? definition = null)
    {
        if(definition is null)
        {
            var span = new StructType("Span<,>", "Standard", null, null, null);
            span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
            span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true });
            definition = span;
        }

        return new ConstructedType(definition, [slots.Int, new UnknownValueType(slots.Int)]);
    }

    private static Constructor Taking(IMistType type)
    {
        return new Constructor("Q", HandBuiltModel.Class("Q"), [new Parameter("x", type)], default);
    }
}