using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A store hands its value to the slot it stores into: a coalescing store only on the path where the slot was empty, a store
/// through a <c>borrowed ref</c> parameter or into instance storage always. The value of an assignment is that slot, never
/// a second owner.
/// </summary>
[Trait("Tier", "2")]
public sealed class StoredValueLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true, "Guarded")]
    [InlineData(false, "None")]
    public void ACoalescingStoreMovesItsValueOnlyWhereTheTargetWasEmpty(bool coalescing, string expected)
    {
        var t = f.Local("t", f.Optional(f.Token));
        var k = f.Local("k");
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(
            Declare(t, null), Declare(k, f.New(3)), Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(t), Ref(k), f.Token, coalescing))));

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), plan.ReleaseOf(k));
    }

    [Theory]
    [InlineData(true, "Guarded")]
    [InlineData(false, "None")]
    public void ACoalescingStoreIntoAFieldMovesItsValueOnlyWhereTheFieldWasEmpty(bool coalescing, string expected)
    {
        var slot = new Field("Slot", f.Optional(f.Token), OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(slot);
        var k = Tiered("k", f.Token);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), f.Holder), "Slot", slot.Type, member: new FieldResult(slot, f.Holder, []));
        var fill = new Method("Fill", f.Void, [k], default)
        {
            DeclaringType = f.Holder,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), target, Ref(k), f.Token, coalescing))),
            DeclarationNode = HandBuiltModel.Node(),
        };

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(fill.Body!, fill).ReleaseOf(k));
    }

    [Theory]
    [InlineData("stores", "None")]
    [InlineData("fills", "Guarded")]
    [InlineData("lends", "AtExit")]
    public void AValueStoredThroughABorrowedRefParameterBelongsToTheCallersSlot(string shape, string expected)
    {
        var slot = new Parameter("s", f.Optional(f.Token), new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var k = Tiered("k", f.Token);
        var used = shape == "lends" ? (Expression)f.Call(f.Peek, Ref(k)) : new AssignmentExpression(HandBuiltModel.Node(), Ref(slot), Ref(k), f.Token, shape == "fills");
        var fill = f.Function("Fill", HandBuiltModel.Block(Run(used)), slot, k);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(fill.Body!, fill).ReleaseOf(k));
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "AtExit")]
    public void AConstructorParameterStoredIntoAnAutomaticPropertyIsHeldByIt(bool automatic, string expected)
    {
        var holder = f.Relevant("Keeper");
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        var value = new Property("V", item, default)
        {
            DeclaringType = holder,
            Getter = automatic ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = HandBuiltModel.Block() },
            Setter = automatic ? new PropertyAccessor { IsAuto = true } : new PropertyAccessor { Body = HandBuiltModel.Block() },
        };
        holder.PropertiesList.Add(value);
        var given = Tiered("v", item);
        var store = new AssignmentExpression(HandBuiltModel.Node(), new PropertyReferenceExpression(HandBuiltModel.Node(), value), Ref(given), item);
        var constructor = new Constructor("Keeper", holder, [given], default) { DeclaringType = holder, Body = HandBuiltModel.Block(Run(store)) };

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(constructor.Body!, constructor).ReleaseOf(given));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void TheValueOfAStoreIsItsSlotSoPassingItOnMovesTheSlot(bool owned, int handed)
    {
        var x = f.Local("x");
        var k = f.Local("k");
        var stored = new AssignmentExpression(HandBuiltModel.Node(), Ref(x), Ref(k), f.Token);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(x, f.New(1)), Declare(k, f.New(2)), Run(f.Call(owned ? f.Take : f.Peek, stored))));

        Assert.Equal(handed, plan.MarksAfter(stored).Count(mark => ReferenceEquals(mark.Owner, x) && !mark.Owned));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(k));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void PassingOnTheValueOfAFieldStoreIsAMoveOutOfTheField(bool owned, int reports)
    {
        var h = f.Local("h", f.Holder);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Ref(h), "First", f.Token, member: new FieldResult(f.First, f.Holder, []));
        var stored = new AssignmentExpression(HandBuiltModel.Node(), field, f.New(2), f.Token);
        var body = HandBuiltModel.Block(Declare(h, new NewExpression(HandBuiltModel.Node(), f.Holder, [], null, [], [])), Run(f.Call(owned ? f.Take : f.Peek, stored)));

        var found = f.Model.Analyze(new SlotMoveAnalyzer(), body);

        Assert.Equal(reports, found.Count(diagnostic => diagnostic.Number.Value == "MIST0584"));
    }
}