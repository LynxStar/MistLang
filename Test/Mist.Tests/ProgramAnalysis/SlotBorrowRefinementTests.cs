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
    public void ASlotBorrowArgumentOwesNoRefinementOfItsParameterButAValueArgumentDoes()
    {
        var h = new HandBuiltRefinements();
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var location = HandBuiltRefinements.Local(h.Int);
        var initialize = HandBuiltRefinements.Give(location, h.Literal(-1L));
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var lend = new Method("Lend", h.Int, [new Parameter("slot", positive, modifier)], new MemberModifiers { IsStatic = true });
        var slotCall = new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [location], h.Int, lend, [positive]) { WrittenRef = [true] };
        var valueCall = h.Call(location, positive);
        var analyzer = new RefinementAnalyzer();

        Assert.Empty(h.Built.Analyze(analyzer, HandBuiltModel.Block(initialize, HandBuiltRefinements.Evaluate(slotCall))));
        var finding = Assert.Single(h.Built.Analyze(analyzer, HandBuiltModel.Block(initialize, HandBuiltRefinements.Evaluate(valueCall))));
        Assert.Equal("MIST0271", finding.Number.Value);
    }
}