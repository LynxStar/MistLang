using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefinementLiteralAdmissionTests
{
    [Theory]
    [InlineData(17L, false)]
    [InlineData(18L, true)]
    [InlineData(65L, true)]
    public void TheInclusiveLowerLimitAdmitsItsEndpointAndGreaterValues(long value, bool admitted)
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var node = HandBuiltModel.Node();
        var requirement = new RefinedType(integer, node, "Adult")
        {
            Predicate = new ComparisonPattern(node, integer, ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 18L)),
        };

        Assert.Equal(admitted, RefinementDecision.Satisfies(HandBuiltModel.Literal(integer, value), requirement));
    }

    [Theory]
    [InlineData("percentage", 0L)]
    [InlineData("percentage", 100L)]
    [InlineData("disjunction", 4L)]
    [InlineData("nonzero", -3L)]
    [InlineData("character", 'Q')]
    [InlineData("flag", true)]
    [InlineData("byte", 10L)]
    [InlineData("union", 5L)]
    [InlineData("union", 50L)]
    public void AScalarCanSatisfyACompoundOrConvertedRequirement(string predicate, object value)
    {
        var integer = new ClassType("Int32", "Standard", null, null, null);
        var octet = new ClassType("Byte", "Standard", null, null, null);
        var character = new ClassType("Char", "Standard", null, null, null);
        var boolean = new ClassType("Boolean", "Standard", null, null, null);
        var node = HandBuiltModel.Node();
        ComparisonPattern compare(IMistType type, ComparisonKind kind, object bound)
        {
            return new(node, type, kind, HandBuiltModel.Literal(bound is long ? integer : type, bound));
        }

        RefinedType between(IMistType type, object low, object high)
        {
            return new(type, node, "Between")
            {
                Predicate = new ConjunctionPattern(node, type,
                    [compare(type, ComparisonKind.GreaterThanOrEqual, low), compare(type, ComparisonKind.LessThanOrEqual, high)]),
            };
        }

        IMistType target = predicate switch
        {
            "percentage" => between(integer, 0L, 100L),
            "disjunction" => new RefinedType(integer, node, "Even")
            {
                Predicate = new DisjunctionPattern(node, integer, [compare(integer, ComparisonKind.Equal, 2L),
                    compare(integer, ComparisonKind.Equal, 4L), compare(integer, ComparisonKind.Equal, 6L)]),
            },
            "nonzero" => new RefinedType(integer, node, "Nonzero")
            {
                Predicate = new NegatedPattern(node, integer, compare(integer, ComparisonKind.Equal, 0L)),
            },
            "character" => between(character, 'A', 'Z'),
            "flag" => new RefinedType(boolean, node, "Flag") { Predicate = compare(boolean, ComparisonKind.Equal, true) },
            "byte" => new RefinedType(octet, node, "Small") { Predicate = compare(octet, ComparisonKind.LessThanOrEqual, 10L) },
            "union" => new UnionType([between(integer, 3L, 8L), between(octet, 0L, 63L)]),
            _ => throw new InvalidOperationException(predicate),
        };
        var baseType = value switch { char => character, bool => boolean, _ => integer };

        Assert.True(RefinementDecision.Satisfies(HandBuiltModel.Literal(baseType, value), target));
    }
}