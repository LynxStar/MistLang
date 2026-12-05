using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SlotBorrowRefinementTests
{
    [Fact]
    public void ASlotBorrowOfALocationOfItsParameterTypeOwesNothingButAValueArgumentOwesTheRefinement()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var location = HandBuiltRefinements.Local(positive);
        var value = HandBuiltRefinements.Local(h.Int, "count");
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var lend = new Method("Lend", h.Int, [new Parameter("slot", positive, modifier)], new MemberModifiers { IsStatic = true });
        var slotCall = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [location], h.Int, lend, [positive]) { WrittenRef = [true] };
        var valueCall = h.Call(value, positive);
        var analyzer = new RefinementAnalyzer();

        Assert.Empty(h.Built.Analyze(analyzer, HandBuiltModel.Block(
            HandBuiltRefinements.Give(location, h.Literal(1L)), HandBuiltRefinements.Evaluate(slotCall))));
        var finding = Assert.Single(h.Built.Analyze(analyzer, HandBuiltModel.Block(
            HandBuiltRefinements.Give(value, h.Literal(-1L)), HandBuiltRefinements.Evaluate(valueCall))));
        Assert.Equal("MIST0271", finding.Number.Value);
    }
}