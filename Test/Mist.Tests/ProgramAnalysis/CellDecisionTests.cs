using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What an async member holds through a cell (<see cref="Cells"/>): a <c>ref</c> parameter of an Owned_Value it may write,
/// bare or <c>borrowed</c>, a parameter it borrows by location, and the struct receiver of an Owned_Value it changes; it takes a
/// <c>readonly ref</c> Owned_Value by value, refuses any other location it would take by reference, and a sync member keeps
/// every parameter as declared.
/// </summary>
[Trait("Tier", "1")]
public sealed class CellDecisionTests
{
    private static readonly IMistType Int = HandBuiltModel.Struct("Int32");
    private static readonly CloneDerivation Clones = new([]);
    private const string FillsASlot = "an async member that fills a slot cannot change its struct receiver, which the backend holds in a cell of a static member";

    [Theory]
    [InlineData("bare ref int", true, "refused")]
    [InlineData("bare ref linear struct", true, "cell")]
    [InlineData("borrowed ref linear class", true, "cell")]
    [InlineData("borrowed linear struct", true, "cell")]
    [InlineData("borrowed owned struct", true, "declared")]
    [InlineData("frozen linear struct", true, "declared")]
    [InlineData("readonly ref int", true, "refused")]
    [InlineData("readonly ref linear class", true, "value")]
    [InlineData("bare ref int", false, "declared")]
    [InlineData("borrowed linear struct", false, "declared")]
    [InlineData("readonly ref int", false, "declared")]
    public void AnAsyncMemberHoldsInACellOnlyTheOwnedValuesItMayWriteByReference(string shape, bool asynchronous, string expected)
    {
        var parameter = shape switch
        {
            "bare ref int" => new Parameter("n", Int, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
            "bare ref linear struct" => new Parameter("n", LendingConventionTests.Type("linear struct"), new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref)),
            "readonly ref int" => new Parameter("n", Int, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In)),
            "borrowed ref linear class" => LendingConventionTests.Declared(LendingConventionTests.Type("linear class"), "borrowed ref"),
            "readonly ref linear class" => LendingConventionTests.Declared(LendingConventionTests.Type("linear class"), "readonly ref"),
            "borrowed linear struct" => LendingConventionTests.Declared(LendingConventionTests.Type("linear struct"), "borrowed"),
            "borrowed owned struct" => LendingConventionTests.Declared(LendingConventionTests.Type("owned struct"), "borrowed"),
            _ => LendingConventionTests.Declared(LendingConventionTests.Type("linear struct"), "frozen"),
        };
        var member = new Method("Fill", Int, [parameter], DeclarationFragments.Public with { IsStatic = true, IsAsync = asynchronous });

        var held = Cells.Of(member, Clones).Contains(parameter) ? "cell"
            : Cells.ByValue(member, Clones).Contains(parameter) ? "value"
            : LentLocationDecision.Asynchronous(parameter, member, Clones) is not null ? "refused"
            : "declared";

        Assert.Equal(expected, held);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    public void AnAsyncMemberHoldsTheOwnedValueReceiverItChangesInACell(bool asynchronous, bool changes, bool linear, bool expected)
    {
        var tick = Tick(Gauge(linear), changes ? ThisTier.Borrowed : ThisTier.ReadonlyRef, asynchronous);

        Assert.Equal(expected, Cells.HoldsThis(tick, new ThisTiers(), Clones));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "an async member cannot change the receiver of a copyable struct, since its task would change a copy that nothing keeps lent")]
    public void AnAsyncMemberCannotChangeACopyableStructReceiver(bool linear, string? expected)
    {
        var tick = Tick(Gauge(linear), ThisTier.Borrowed, asynchronous: true);

        Assert.Equal(expected, Receiver(tick));
    }

    [Theory]
    [InlineData("no slot", null)]
    [InlineData("a slot of the same name", FillsASlot)]
    [InlineData("a slot of another name", null)]
    [InlineData("a slot of the same name and another arity", null)]
    [InlineData("an inherited slot", FillsASlot)]
    [InlineData("a slot it fills under another name", FillsASlot)]
    public void ACelledReceiverCannotFillASlot(string slot, string? expected)
    {
        var gauge = Gauge(linear: true);
        var tick = Tick(gauge, ThisTier.Borrowed, asynchronous: true);
        var declared = Abstract(slot is "a slot of another name" or "a slot it fills under another name" ? "Spin" : "Tick", slot == "a slot of the same name and another arity");
        switch(slot)
        {
            case "an inherited slot":
                var derived = Abstract("Spin", arity: false);
                derived.BaseAbstractTypes.Add(declared);
                gauge.BaseAbstractTypes.Add(derived);
                break;
            case "a slot it fills under another name":
                gauge.ConformancesList.Add(new ConformanceDeclaration(gauge, declared, "Probe", [new MethodMapping(tick, declared.MethodsList[0], declared)], [], HandBuiltModel.Node()));
                break;
            case not "no slot":
                gauge.BaseAbstractTypes.Add(declared);
                break;
        }

        Assert.Equal(expected, Receiver(tick, gauge));
    }

    private static string? Receiver(Method member, params MistType[] types)
    {
        return LentLocationDecision.Receiver(member, new ThisTiers(), Clones, types, new HandBuiltModel().Interner);
    }

    private static StructType Gauge(bool linear)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        gauge.Modifiers = gauge.Modifiers with { Discipline = linear ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.None };
        return gauge;
    }

    private static Method Tick(StructType gauge, ThisTier tier, bool asynchronous)
    {
        var tick = new Method("Tick", Int, [], DeclarationFragments.Public with { IsAsync = asynchronous })
        {
            DeclaringType = gauge,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(),
        };
        gauge.MethodsList.Add(tick);
        return tick;
    }

    private static AbstractType Abstract(string member, bool arity)
    {
        var slot = new AbstractType($"I{member}", "Probe", new Scope(null), null, null);
        slot.MethodsList.Add(new Method(member, Int, arity ? [new Parameter("by", Int)] : [], DeclarationFragments.Public with { IsAsync = true }) { DeclaringType = slot });
        return slot;
    }
}