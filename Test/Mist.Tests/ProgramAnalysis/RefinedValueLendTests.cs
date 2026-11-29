using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A refined value type is its base type with a predicate, so lending a local of one by <c>borrowed ref</c> is judged as
/// lending a local of its base type.
/// </summary>
[Trait("Tier", "2")]
public sealed class RefinedValueLendTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("a refined int local", new string[0])]
    [InlineData("an int local", new string[0])]
    [InlineData("a shared reference to an owned class", new[] { "MIST0230" })]
    public void ALocalLentByBorrowedRefIsJudgedByTheTypeItsRefinementRefines(string lent, string[] expected)
    {
        IMistType type = lent switch
        {
            "a refined int local" => new RefinedType(f.Int32, HandBuiltModel.Node(), "Pos"),
            "an int local" => f.Int32,
            _ => f.Engine,
        };
        var local = lent == "a shared reference to an owned class" ? Bound(new Parameter("x", type)) : Local("x", type);
        var inc = Static("Inc", f.Void, Parameter("n", type, OwnershipKind.Borrowed, isRef: true));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), inc), [Ref(local, 37)], f.Void, inc, [type]);
        var body = HandBuiltModel.Block(lent == "a shared reference to an owned class" ? [Run(call)] : [Declare(local, HandBuiltModel.Literal(f.Int32, 1L)), Run(call)]);

        var found = f.Model.Analyze(new TierAnalyzer(), body);

        Assert.Equal(expected, found.Select(diagnostic => diagnostic.Number.Value));
    }
}