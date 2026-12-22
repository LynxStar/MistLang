using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SlotBorrowDeclaredLocationAdmissionTests
{
    private readonly OwnedSlotFragments fragments = new();

    [Fact]
    public void ANarrowedReadDoesNotMakeADifferentlyDeclaredSlotAdmissible()
    {
        var slotType = fragments.Engine;
        var optional = fragments.Model.Interner.GetOrCreateUnionType([slotType, fragments.Void]);
        var local = Local("slot", optional, OwnershipKind.Owned);
        var argument = new LocalReferenceExpression(HandBuiltModel.Node(20), local, slotType);

        // A sole candidate can reach analysis without a written ref, which would have restored the declared type in the binder.
        var call = Call(argument, slotType, writtenRef: false);
        var findings = fragments.Model.Analyze(new AssignabilityAnalyzer(), new ExpressionStatement(call));

        Assert.Equal([("MIST0577", 21), ("MIST0578", 21)], findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void ASlotDeclaredWithTheParameterTypeIsAdmissible()
    {
        var slotType = fragments.Engine;
        var local = Local("slot", slotType, OwnershipKind.Owned);
        var argument = new LocalReferenceExpression(HandBuiltModel.Node(20), local);
        var call = Call(argument, slotType, writtenRef: true);

        Assert.Empty(fragments.Model.Analyze(new AssignabilityAnalyzer(), new ExpressionStatement(call)));
    }

    private InvocationExpression Call(Expression argument, IMistType parameterType, bool writtenRef)
    {
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var rotate = Static("Rotate", fragments.Void, new Parameter("slot", parameterType, modifier));
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), rotate),
            [argument], rotate.ReturnType, rotate, [parameterType])
        {
            WrittenRef = [writtenRef],
        };
    }
}