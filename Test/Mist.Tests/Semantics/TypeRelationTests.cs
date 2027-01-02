using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class TypeRelationTests
{
    private readonly ClassType a = HandBuiltModel.Class("A");
    private readonly ClassType b = HandBuiltModel.Class("B");

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void OrderedComparisonStopsAtLengthOrFirstMismatch(bool shorter, int calls)
    {
        var count = 0;
        Assert.False(TypePairs.InOrder([a, b], shorter ? [a] : [b, a], (x, y) =>
        {
            count++;
            Assert.Same(a, x);
            Assert.Same(b, y);
            return false;
        }));
        Assert.Equal(calls, count);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "AC,BC,BD,AC,AD,BD")]
    [InlineData(false, "AC,BC,AC,AD,BD")]
    public void BothUnionPassesKeepTheOriginalPredicateDirection(bool coversD, string expected)
    {
        var c = HandBuiltModel.Class("C");
        var d = HandBuiltModel.Class("D");
        var calls = new List<string>();
        var result = TypePairs.SameConstituents(new UnionType([a, b]), new UnionType([c, d]), (x, y) =>
        {
            calls.Add(x.Name + y.Name);
            return (x == a && y == c) || (x == b && y == (coversD ? d : c));
        });
        Assert.Equal(coversD, result);
        Assert.Equal(expected, string.Join(",", calls));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void SignatureStopsAtTheRequestedFirstGroup(bool inputsFirst)
    {
        var first = new FunctionType([a], b);
        var second = new FunctionType([b], a);
        var calls = new List<(IMistType, IMistType)>();
        Assert.False(TypePairs.Signature(first, second, (x, y) =>
        {
            calls.Add((x, y));
            return false;
        }, inputsFirst));
        Assert.Equal(inputsFirst ? (a, b) : (b, a), Assert.Single(calls));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ConstructionStopsAtTheRequestedFirstGroup(bool ownerFirst)
    {
        var owner = new ConstructedType(a, [b]);
        var first = new ConstructedType(b, [a]);
        var second = new ConstructedType(b, [b], owner);
        var calls = new List<IMistType>();
        Assert.False(TypePairs.Construction(first, second, (x, _) =>
        {
            calls.Add(x);
            return false;
        }, missing =>
        {
            calls.Add(Assert.IsType<ConstructedType>(missing));
            return false;
        }, ownerFirst));
        Assert.Same(ownerFirst ? (IMistType)owner : a, Assert.Single(calls));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void SelectedHelpersCompareNamedTuplesInsideQualifiedSignatures()
    {
        var target = typeof(TypeRelationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(StructuralIdentity).Assembly.GetName().Name);
        Assert.Equal(target, typeof(TypePairing).Assembly.GetName().Name);
        var tuple = new TupleType([a, b]);
        var named = new NamedTupleType(tuple, ["x", "y"]);
        var left = new FunctionType([new QualifiedType(named, OwnershipKind.Owned)], a);
        var right = new FunctionType([new QualifiedType(tuple, OwnershipKind.Owned)], a);
        var borrowed = new FunctionType([new QualifiedType(tuple, OwnershipKind.Borrowed)], a);

        Assert.True(TypeIdentity.Same(left, right));
        Assert.True(TypeIdentity.DiffersAtMostInTupleNames(left, right));
        Assert.False(TypeIdentity.Same(left, borrowed));
        Assert.False(TypeIdentity.DiffersAtMostInTupleNames(left, borrowed));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("alias", true)]
    [InlineData("constructed alias", true)]
    [InlineData("rank", true)]
    [InlineData("delegate", true)]
    [InlineData("purity", false)]
    [InlineData("pack order", false)]
    [InlineData("pack aliases", true)]
    public void TupleNameErasureKeepsOtherDistinctions(string difference, bool same)
    {
        var alias = new TypeAlias("Alias", "Probe", null, null, new TypeAliasDeclarationNode()) { AliasedType = a };
        (IMistType Left, IMistType Right) pair = difference switch
        {
            "alias" => (alias, a),
            "constructed alias" => (a, new ConstructedType(alias, [])),
            "rank" => (new ConstructedType(a, [b]), new ConstructedType(a, [b], clrNonVectorArrayRank: 2)),
            "delegate" => (new FunctionType([a], b), new FunctionType([a], b, clrDelegateType: a)),
            "purity" => (new FunctionType([a], b), new FunctionType([a], b, isPure: true)),
            "pack order" => (pack(a, b), pack(b, a)),
            "pack aliases" => (pack(a, b), pack(alias, b)),
            _ => throw new ArgumentOutOfRangeException(nameof(difference))
        };

        Assert.Equal(same, TypeIdentity.Same(pair.Left, pair.Right));
        Assert.False(TypeIdentity.DiffersAtMostInTupleNames(pair.Left, pair.Right));

        LiftedType pack(IMistType first, IMistType second)
        {
            return new LiftedType(b, new TypePackValue([first, second]));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OnlyAnOwnerClosedOverItsOwnParametersDisappears()
    {
        var parameter = new TypeParameter("T", 0, a.Scope, a);
        a.TypeParametersList.Add(parameter);
        var nested = new ConstructedType(b, [], new ConstructedType(a, [parameter]));
        var other = new ConstructedType(b, [], new ConstructedType(a, [new TypeParameter("T", 0, a.Scope, a)]));
        Assert.Same(b, TypeIdentity.AsItsBodyNamesIt(nested));
        Assert.Same(other, TypeIdentity.AsItsBodyNamesIt(other));
        Assert.False(TypeIdentity.Same(other, b));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void QualificationSearchSkipsCyclesAndReachesLiftedPackElements()
    {
        var alias = new TypeAlias("Loop", "Probe", null, null, new TypeAliasDeclarationNode());
        alias.AliasedType = new TupleType([alias, a]);
        Assert.False(TypeIdentity.HasQualification(alias));
        var pack = new TypePackValue([alias, new SpreadType(new QualifiedType(b, OwnershipKind.Borrowed))]);
        Assert.True(TypeIdentity.HasQualification(new LiftedType(a, pack)));
    }
}