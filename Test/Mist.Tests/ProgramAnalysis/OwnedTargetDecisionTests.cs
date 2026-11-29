using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="OwnedTargets"/> names the Owning_Slot a store writes, and a ref local names what its declaration names however
/// many ref locals stand between; the binder's clone decision (<see cref="OwnedProvenance.Referred"/>, then
/// <see cref="OwnedProvenance.StoreTier"/>) agrees for every slot it can name and for every place that holds no ownership.
/// Every <see cref="OwnedTarget"/> has a row, so a kind added later fails until it is placed.
/// </summary>
[Trait("Tier", "1")]
public sealed class OwnedTargetDecisionTests
{
    private readonly LendFragments f = new();
    private readonly LocalVariable owner;
    private readonly LocalVariable slot;
    private readonly LocalVariable holder;
    private readonly List<(LocalVariable Alias, Expression Named)> aliases = [];

    public OwnedTargetDecisionTests()
    {
        owner = new LocalVariable("d", f.Box) { Ownership = OwnershipKind.Owned };
        slot = Parameter("slot", f.Box, Tier("borrowed ref"));
        holder = Parameter("p", f.Holder, Tier("borrowed"));
    }

    public static TheoryData<string, int> Rows()
    {
        var rows = new TheoryData<string, int>();
        foreach(var kind in Enum.GetValues<OwnedTarget>())
        {
            foreach(var hops in new[] { 0, 1, 2 })
            {
                if(Reachable(kind, hops))
                {
                    rows.Add(kind.ToString(), hops);
                }
            }
        }

        return rows;
    }

    [Fact]
    public void EveryKindOfOwningSlotIsNamedDirectlyOrThroughARefLocal()
    {
        Assert.All(Enum.GetValues<OwnedTarget>(), kind => Assert.Contains(new[] { 0, 1, 2 }, hops => Reachable(kind, hops)));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void AStoreNamesTheSameOwningSlotDirectlyOrThroughAnyNumberOfRefLocals(string kind, int hops)
    {
        var target = Through(Target(Enum.Parse<OwnedTarget>(kind)), hops);

        Assert.Equal(Enum.Parse<OwnedTarget>(kind), OwnedTargets.Of(target, Owns, Referent, f.Model.Model.Clones)?.Kind);
    }

    [Theory]
    [InlineData("borrowed local", 0)]
    [InlineData("borrowed local", 1)]
    [InlineData("borrowed local", 2)]
    [InlineData("frozen local", 1)]
    [InlineData("borrowed parameter", 1)]
    [InlineData("frozen parameter", 2)]
    [InlineData("shared local of an ordinary type", 0)]
    [InlineData("readonly ref parameter", 0)]
    [InlineData("field of an ordinary type", 1)]
    public void AStoreIntoAPlaceThatHoldsNoOwnershipNamesNoOwningSlotAndTheBinderMakesNoClone(string place, int hops)
    {
        f.Box.MethodsList.Add(new Method("Clone", f.Box, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Box });
        var plain = f.Model.Type("Plain");
        Expression named = place switch
        {
            "borrowed local" => Ref(new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Borrowed }),
            "frozen local" => Ref(new LocalVariable("o", f.Box) { Ownership = OwnershipKind.Frozen }),
            "borrowed parameter" => Ref(Parameter("v", f.Box, Tier("borrowed"))),
            "frozen parameter" => Ref(Parameter("v", f.Box, Tier("frozen"))),
            "shared local of an ordinary type" => Ref(new LocalVariable("n", plain)),
            "readonly ref parameter" => Ref(Parameter("v", f.Box, Tier("readonly ref"))),
            _ => Access(Ref(new LocalVariable("q", f.Hook)), Member(f.Hook, "Plain", plain)),
        };
        var target = Through(named, hops);
        var lease = Ref(Parameter("x", f.Box, Tier("frozen")));

        Assert.Null(OwnedTargets.Of(target, Owns, Referent, f.Model.Model.Clones));
        Assert.Same(lease, Stored(target, lease));
    }

    [Theory]
    [InlineData("Binding", 0)]
    [InlineData("Field", 0)]
    [InlineData("Slot", 0)]
    [InlineData("Binding", 1)]
    [InlineData("Field", 1)]
    [InlineData("Slot", 1)]
    [InlineData("Slot", 2)]
    public void TheBinderClonesALeaseOfAClonableTypeAtEveryOwningSlotItCanName(string kind, int hops)
    {
        f.Box.MethodsList.Add(new Method("Clone", f.Box, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Box });
        var target = Through(Target(Enum.Parse<OwnedTarget>(kind)), hops);
        var lease = Ref(Parameter("x", f.Box, Tier("frozen")));

        Assert.Same(lease, Assert.IsType<CloneExpression>(Stored(target, lease)).Source);
    }

    [Fact]
    public void TheBinderClonesALeaseACoalescingStoreGivesAnOptionalOwnedSlot()
    {
        f.Box.MethodsList.Add(new Method("Clone", f.Box, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Box });
        var optional = Ref(Parameter("slot", new UnionType([f.Box, f.Model.Type("Void")]), Tier("borrowed ref")));
        var lease = Ref(Parameter("x", f.Box, Tier("borrowed")));

        Assert.Same(lease, Assert.IsType<CloneExpression>(Stored(optional, lease)).Source);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public void ARefLocalOfAnOwnedLocalIsMovedFromWhereAReadonlyRefOneIsCloned(bool isReadonly, int hops)
    {
        f.Box.MethodsList.Add(new Method("Clone", f.Box, [], new MemberModifiers { IsOwned = true }) { DeclaringType = f.Box });
        var source = Through(Ref(owner), hops);
        if(isReadonly)
        {
            var named = ((LocalReferenceExpression)source).Local.Referent!;
            source = Ref(new LocalVariable("view", f.Box) { IsRef = true, IsReadonly = true, Referent = named });
        }

        var bound = OwnedProvenance.At(f.Model.Model.Clones, OwnershipKind.Owned, source);

        Assert.Equal(isReadonly, bound is CloneExpression { Source: var cloned } && ReferenceEquals(cloned, source));
    }

    private Expression Stored(Expression target, Expression lease)
    {
        var clones = f.Model.Model.Clones;
        var stored = OwnedProvenance.Referred(target);
        return OwnedProvenance.At(clones, OwnedProvenance.StoreTier(stored, lease, clones), lease, into: (stored as LocalReferenceExpression)?.Local);
    }

    private static bool Reachable(OwnedTarget kind, int hops)
    {
        return kind switch
        {
            OwnedTarget.This or OwnedTarget.Setter => hops == 0,
            OwnedTarget.Reference => hops > 0,
            _ => true,
        };
    }

    private Expression Target(OwnedTarget kind)
    {
        return kind switch
        {
            OwnedTarget.Binding => Ref(owner),
            OwnedTarget.Field => Access(Ref(holder), f.Kept),
            OwnedTarget.Slot => Ref(slot),
            OwnedTarget.This => new ThisExpression(HandBuiltModel.Node(), f.Box),
            OwnedTarget.Setter => Setter(),
            _ => Call(new Method("Pick", f.Box, [], new MemberModifiers { IsRef = true, IsStatic = true })),
        };
    }

    private MemberAccessExpression Setter()
    {
        var host = HandBuiltModel.Class("NativeHost");
        host.Modifiers = new MemberModifiers { IsClrProjected = true };
        var property = new Property("Item", f.Box, new MemberModifiers { IsClrProjected = true }) { DeclaringType = host };
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("n", host)), "Item", f.Box, member: new PropertyResult(property, host, []));
    }

    private Expression Through(Expression named, int hops)
    {
        for(var hop = 0; hop < hops; hop++)
        {
            var alias = new LocalVariable($"r{hop}", named.Type) { IsRef = true, Referent = named };
            aliases.Add((alias, named));
            named = Ref(alias);
        }

        return named;
    }

    private bool Owns(LocalVariable local)
    {
        return ReferenceEquals(local, owner);
    }

    private Expression? Referent(LocalVariable local)
    {
        return aliases.Find(alias => ReferenceEquals(alias.Alias, local)).Named;
    }
}