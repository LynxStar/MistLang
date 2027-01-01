using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StackallocLengthWideningTests
{
    [Theory]
    [InlineData("domain")]
    [InlineData("length")]
    [InlineData("pair")]
    [InlineData("element")]
    public void WideningPreservesDomainAndElement(string difference)
    {
        var integer = new StructType("Int32", "Standard", null, null, null);
        var span = new StructType("Span<,>", "Standard", null, null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = HandBuiltModel.Refined(integer, "ZeroOrPositiveInt") });
        var pair = HandBuiltModel.Struct("Pair<>");
        pair.TypeParametersList.Add(new TypeParameter("T", 0, pair.Scope, pair));
        IMistType from = difference == "pair" ? new ConstructedType(pair, [integer]) : integer;
        IMistType to = difference switch
        {
            "pair" => new ConstructedType(pair, [new StructType("Int64", "Standard", null, null, null)]),
            "element" => UnknownType.Instance,
            _ => integer,
        };
        var length = difference == "domain" ? new LiftedType(new StructType("Boolean", "Standard", null, null, null), true)
            : new LiftedType(integer, 2L);
        var source = new ConstructedType(span, [from, length]);
        var target = new ConstructedType(span, [to, difference == "length" ? new LiftedType(integer, 3L) : UnknownType.Instance]);

        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(source, target));
    }

    [Fact]
    public void ExistingUnknownValueDomainsKeepTheirRefinementRestrictions()
    {
        var integer = new StructType("Int32", "Standard", null, null, null);
        var predicate = ParsedSyntax.Parse(">= 0", MistParser.WithPositions.ParseAndPattern);
        var refined = new RefinedType(integer, predicate, "NonNegative");
        var definition = new StructType("Values<>", "Probe", null, null, null);
        var source = new ConstructedType(definition, [new LiftedType(integer, 2L)]);
        var unknownInteger = new ConstructedType(definition, [new UnknownValueType(integer)]);
        var unknownRefined = new ConstructedType(definition, [new UnknownValueType(refined)]);

        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(source, unknownInteger));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(source, unknownRefined));
    }
}