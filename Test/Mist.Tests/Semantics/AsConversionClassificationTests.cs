using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AsConversionClassificationTests
{
    [Theory]
    [InlineData("identity", "Identity", null)]
    [InlineData("derived-to-base", "Widening", null)]
    [InlineData("constituent-to-union", "Widening", null)]
    [InlineData("union-to-constituent", "UnionExtraction", "Int32")]
    [InlineData("base-to-derived", "Narrowing", null)]
    [InlineData("unknown-to-concrete", "Narrowing", null)]
    [InlineData("int-to-long", "Widening", null)]
    [InlineData("optional-to-its-value", "Narrowing", null)]
    [InlineData("union-to-the-constituent-that-holds-it", "UnionExtraction", "IWhole")]
    public void EachRelatedPairIsClassifiedByTheAsOperatorSpec(string caseName, string expected, string? constituent)
    {
        var (source, target) = Case(caseName);

        var (kind, reached) = OperatorBinder.Classify(source, target);

        Assert.True(kind?.ToString() == expected, $"{caseName}: {kind?.ToString() ?? "unrelated"}");
        Assert.Equal(constituent, reached?.Name);
    }

    [Fact]
    public void SiblingsUnderOneBaseHaveNoRelationship()
    {
        var animal = HandBuiltModel.Class("Animal");

        var (kind, _) = OperatorBinder.Classify(HandBuiltModel.Class("Cat", animal), HandBuiltModel.Class("Dog", animal));

        Assert.Null(kind);
    }

    [Theory]
    [InlineData("long")]
    [InlineData("double")]
    [InlineData("optional-long")]
    [InlineData("long-or-string")]
    [InlineData("long-pair")]
    public void AValueOnlyANumericWideningRelatesToIntHasNoRelationship(string source)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var wide = model.Type("Int64");
        IMistType from = source switch
        {
            "long" => wide,
            "double" => model.Type("Double"),
            "optional-long" => model.Interner.GetOrCreateUnionType([wide, model.Type("Void")]),
            "long-or-string" => model.Interner.GetOrCreateUnionType([wide, model.Type("String")]),
            _ => model.Interner.GetOrCreateTupleType([wide, wide]),
        };
        var target = source == "long-pair" ? model.Interner.GetOrCreateTupleType([integer, integer]) : (IMistType)integer;

        Assert.Equal("MIST0403", OperatorBinder.AsFinding(from, target)?.Number.Value);
    }

    private static (IMistType Source, IMistType Target) Case(string name)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var union = model.Interner.GetOrCreateUnionType([integer, model.Type("String")]);
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var whole = new AbstractType("IWhole", "Probe", new Scope(null), null, null);
        if(name == "union-to-the-constituent-that-holds-it")
        {
            ((MemberType)integer).BaseAbstractTypes.Add(whole);
        }

        return name switch
        {
            "identity" => (dog, dog),
            "derived-to-base" => (dog, animal),
            "constituent-to-union" => (integer, union),
            "union-to-constituent" => (union, integer),
            "base-to-derived" => (animal, dog),
            "unknown-to-concrete" => (UnknownType.Instance, integer),
            "int-to-long" => (integer, model.Type("Int64")),
            "optional-to-its-value" => (model.Interner.GetOrCreateUnionType([integer, model.Type("Void")]), integer),
            "union-to-the-constituent-that-holds-it" => (model.Interner.GetOrCreateUnionType([model.Type("Int64"), whole]), integer),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
    }
}