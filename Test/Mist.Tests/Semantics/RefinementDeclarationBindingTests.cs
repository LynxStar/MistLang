using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RefinementDeclarationBindingTests
{
    private readonly BindingFragments fragments = new();

    [Fact]
    public void TupleRefinementWithoutANameableTuple_IsRefusedAtThePredicate()
    {
        var refined = BindAlias(UnknownType.Instance);

        Assert.Null(refined.Predicate);
        var diagnostic = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Equal(ProgramModelDiagnostics.InvalidUnknownRefinementPredicate.Number, diagnostic.Number);
        Assert.Equal(43, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void TupleRefinementOverAKnownTuple_BindsBothElements()
    {
        var integer = fragments.Built.Type("Int32");
        var refined = BindAlias(new TupleType([integer, integer]));

        var bound = Assert.IsType<TuplePattern>(refined.Predicate);
        Assert.Equal(2, bound.Elements.Count);
        Assert.All(bound.Elements, element => Assert.IsType<ComparisonPattern>(element));
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void TupleRefinementOverANonTuple_KeepsTheSpecificDiagnostic()
    {
        _ = BindAlias(fragments.Built.Type("Int32"));

        var diagnostic = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Equal(ProgramModelDiagnostics.TuplePatternScrutineeNotATuple.Number, diagnostic.Number);
    }

    private RefinedType BindAlias(IMistType baseType)
    {
        var tuple = new TuplePositionalPatternPrimaryPatternNode { First = Zero(), Rest = Zero() };
        var predicate = BindingFragments.At<SimpleRefinementPredicateRefinementPredicateNode>(43);
        predicate.Predicate = And(tuple);
        var refined = new RefinedType(baseType, predicate, "Origin");
        fragments.Register(new TypeAlias("Origin", "Probe", fragments.Types, null, new TypeAliasDeclarationNode()) { AliasedType = refined });

        PredicateBinder.BindAll(fragments.Built.Model, fragments.Builder);

        return refined;
    }

    private static PatternNode Zero()
    {
        return new PatternNode
        {
            OrPattern = new OrPatternNode
            {
                Left = And(new ConstantPatternPrimaryPatternNode
                {
                    Literal = new IntegerConstantConstantLiteralNode { Value = BindingFragments.Token("0") },
                }),
            },
        };
    }

    private static AndPatternNode And(PrimaryPatternNode primary)
    {
        return new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } };
    }
}