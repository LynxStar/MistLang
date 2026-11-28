using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What an async member holds through a cell (<see cref="Cells"/>): a <c>ref</c> parameter it may write, bare or
/// <c>borrowed</c>, and a parameter it borrows by location; it takes a <c>readonly ref</c> parameter by value, and a sync
/// member keeps every parameter as declared.
/// </summary>
[Trait("Tier", "1")]
public sealed class CellDecisionTests
{
    private static readonly IMistType Int = HandBuiltModel.Struct("Int32");

    [Theory]
    [InlineData("bare ref int", true, "cell")]
    [InlineData("borrowed ref owned class", true, "cell")]
    [InlineData("borrowed linear struct", true, "cell")]
    [InlineData("borrowed owned struct", true, "declared")]
    [InlineData("frozen linear struct", true, "declared")]
    [InlineData("readonly ref int", true, "value")]
    [InlineData("readonly ref owned class", true, "value")]
    [InlineData("bare ref int", false, "declared")]
    [InlineData("borrowed linear struct", false, "declared")]
    [InlineData("readonly ref int", false, "declared")]
    public void AnAsyncMemberHoldsWhatItMayWriteByReferenceInACell(string shape, bool asynchronous, string expected)
    {
        var parameter = shape switch
        {
            "bare ref int" => new Parameter("n", Int, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
            "readonly ref int" => new Parameter("n", Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)),
            "borrowed ref owned class" => LendingConventionTests.Declared(LendingConventionTests.Type("owned class"), "borrowed ref"),
            "readonly ref owned class" => LendingConventionTests.Declared(LendingConventionTests.Type("owned class"), "readonly ref"),
            "borrowed linear struct" => LendingConventionTests.Declared(LendingConventionTests.Type("linear struct"), "borrowed"),
            "borrowed owned struct" => LendingConventionTests.Declared(LendingConventionTests.Type("owned struct"), "borrowed"),
            _ => LendingConventionTests.Declared(LendingConventionTests.Type("linear struct"), "frozen"),
        };
        var member = new Method("Fill", Int, [parameter], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous });

        var held = Cells.Of(member).Contains(parameter) ? "cell" : Cells.ByValue(member).Contains(parameter) ? "value" : "declared";

        Assert.Equal(expected, held);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnAsyncMemberHoldsTheStructReceiverItChangesInACell(bool asynchronous, bool changes, bool expected)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var tick = new Method("Tick", Int, [], DeclarationFragments.Public with { IsAsync = asynchronous })
        {
            DeclaringType = gauge,
            DeclaredThisTier = changes ? ThisTier.Borrowed : ThisTier.ReadonlyRef,
            Body = HandBuiltModel.Block(),
        };
        gauge.MethodsList.Add(tick);

        Assert.Equal(expected, Cells.HoldsThis(tick, new ThisTiers()));
    }

    [Theory]
    [InlineData("no slot", null)]
    [InlineData("a slot of the same name", "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member")]
    [InlineData("a slot of another name", null)]
    [InlineData("an inherited slot", "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member")]
    public void ACelledReceiverCannotFillASlot(string slot, string? expected)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var tick = new Method("Tick", Int, [], DeclarationFragments.Public with { IsAsync = true })
        {
            DeclaringType = gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(),
        };
        gauge.MethodsList.Add(tick);
        var declared = Abstract(slot == "a slot of another name" ? "Spin" : "Tick");
        if(slot == "an inherited slot")
        {
            var derived = Abstract("Spin");
            derived.BaseAbstractTypes.Add(declared);
            gauge.BaseAbstractTypes.Add(derived);
        }
        else if(slot != "no slot")
        {
            gauge.BaseAbstractTypes.Add(declared);
        }

        Assert.Equal(expected, LentLocationDecision.CelledReceiver(tick, new ThisTiers()));
    }

    private static AbstractType Abstract(string member)
    {
        var slot = new AbstractType($"I{member}", "Probe", new Scope(null), null, null);
        slot.MethodsList.Add(new Method(member, Int, [], DeclarationFragments.Public with { IsAsync = true }) { DeclaringType = slot });
        return slot;
    }
}