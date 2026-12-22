using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class RuntimeIdentityTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void TupleElementNamesInsideATypeArgument_AreNotPartOfItsIdentity()
    {
        var list = built.Type("List<>");
        var named = Named(Tuple("String", "Int32"), "Name", "Score");

        Assert.True(ConversionRelation.IsIdentity(Constructed(list, Tuple("String", "Int32")), Constructed(list, named)));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(Constructed(list, named), Constructed(list, Tuple("String", "Int32"))));
    }

    [Fact]
    public void TupleElementNamesInsideATuple_AreNotPartOfItsIdentity()
    {
        var inner = Named(Tuple("Int32", "Int32"), "X", "Y");

        Assert.True(ConversionRelation.IsIdentity(
            built.Interner.GetOrCreateTupleType([inner, built.Type("String")]),
            built.Interner.GetOrCreateTupleType([Tuple("Int32", "Int32"), built.Type("String")])));
    }

    [Fact]
    public void DifferentElementTypes_StayDifferentWhateverTheirNames()
    {
        var list = built.Type("List<>");

        Assert.False(ConversionRelation.IsIdentity(
            Constructed(list, Named(Tuple("String", "Int32"), "Name", "Score")), Constructed(list, Tuple("String", "Int64"))));
        Assert.False(ConversionRelation.IsIdentity(Constructed(list, built.Type("Int32")), Constructed(built.Type("Set<>"), built.Type("Int32"))));
    }

    [Fact]
    public void SameNamedDeclarationsOfTwoNamespaces_StayDifferentInsideAStructuralType()
    {
        var list = built.Type("List<>");
        var number = built.Type("Int32");
        var left = Runtime("C", "A", null);
        var right = Runtime("C", "B", null);

        AssertDistinct(TupleOf(left, number), TupleOf(right, number));
        AssertDistinct(Named(TupleOf(left, number), "Cell", "Count"), Named(TupleOf(right, number), "Cell", "Count"));
        AssertDistinct(TupleOf(TupleOf(left, number), number), TupleOf(TupleOf(right, number), number));
        AssertDistinct(Constructed(list, left), Constructed(list, right));
        AssertDistinct(TupleOf(Constructed(left, number), number), TupleOf(Constructed(right, number), number));
        AssertDistinct(new FunctionType([left], number), new FunctionType([right], number));
        Assert.True(ConversionRelation.IsIdentity(TupleOf(left, number), Named(TupleOf(left, number), "Cell", "Count")));
    }

    [Fact]
    public void SameNamedDeclarationsBesideAStructuralConstituent_StayDifferentInsideAUnion()
    {
        var number = built.Type("Int32");
        var left = Runtime("C", "A", null);
        var right = Runtime("C", "B", null);

        foreach(var beside in new IMistType[] { Constructed(built.Type("List<>"), number), Tuple("Int32", "Int32"), new FunctionType([number], number) })
        {
            AssertDistinct(TupleOf(built.Interner.GetOrCreateUnionType([left, beside]), number), TupleOf(built.Interner.GetOrCreateUnionType([right, beside]), number));
            Assert.True(ConversionRelation.IsIdentity(TupleOf(new UnionType([left, beside]), number), TupleOf(new UnionType([left, beside]), number)));
        }
    }

    [Fact]
    public void ConstituentsThatShareAQualifiedName_AreOneUnionInEitherOrder()
    {
        var list = built.Type("List<>");
        var number = built.Type("Int32");
        var left = Runtime("C", "A", null);
        var right = Runtime("C", "B", null);

        foreach(var over in new Func<IMistType, IMistType>[] { type => TupleOf(type, number), type => Constructed(list, type), type => new FunctionType([type], number) })
        {
            var (first, second) = (over(left), over(right));
            var written = Constructed(list, new UnionType([first, second]));

            Assert.True(ConversionRelation.IsIdentity(written, Constructed(list, new UnionType([second, first]))));
            AssertDistinct(written, Constructed(list, new UnionType([first, over(left)])));
            AssertDistinct(Constructed(list, new UnionType([first, over(left)])), written);
        }
    }

    [Fact]
    public void TwoDeclarationsOfOneRuntimeType_AreOneType()
    {
        var intrinsic = Runtime("List<>", "Standard", "System.Collections.Generic.List`1");
        var projected = Runtime("List<>", "System.Collections.Generic", "System.Collections.Generic.List`1");

        Assert.True(ConversionRelation.IsIdentity(intrinsic, projected));
        Assert.True(ConversionRelation.IsIdentity(TupleOf(intrinsic, built.Type("Int32")), TupleOf(projected, built.Type("Int32"))));
        Assert.True(ConversionRelation.IsIdentity(
            Constructed(intrinsic, Tuple("String", "Int32")), Constructed(projected, Named(Tuple("String", "Int32"), "Name", "Score"))));
    }

    [Theory]
    [InlineData("System.Type")]
    [InlineData(null)]
    public void ARuntimeNameUnknownOrDifferent_KeepsTheDeclarationsApart(string? other)
    {
        var intrinsic = Runtime("Type", "Standard", "System.Type");
        var projected = Runtime("Type", "Probe", other is null ? null : "System.Reflection.TypeInfo");

        Assert.False(ConversionRelation.IsIdentity(intrinsic, projected));
    }

    private static void AssertDistinct(IMistType left, IMistType right)
    {
        Assert.False(ConversionRelation.IsIdentity(left, right));
        Assert.False(ConversionRelation.IsWithinAsItself(left, right));
    }

    private TupleType TupleOf(params IMistType[] elements)
    {
        return built.Interner.GetOrCreateTupleType([.. elements]);
    }

    private static ClassType Runtime(string name, string namespaceName, string? runtimeName)
    {
        return new ClassType(name, namespaceName, new Scope(null), null, null) { ClrMetadataName = runtimeName };
    }

    private TupleType Tuple(params string[] elements)
    {
        return built.Interner.GetOrCreateTupleType([.. elements.Select(built.Type)]);
    }

    private static NamedTupleType Named(TupleType underlying, params string[] names)
    {
        return new NamedTupleType(underlying, names);
    }

    private ConstructedType Constructed(IMistType definition, IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }
}