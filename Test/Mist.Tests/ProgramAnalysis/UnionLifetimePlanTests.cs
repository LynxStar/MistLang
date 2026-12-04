using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class UnionLifetimePlanTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnerLocalEndsItsValueAtItsScopesExit(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);

        Assert.Equal(LifetimeRelease.AtExit, Plan(HandBuiltModel.Block(Declare(u, f.New(1))), LocalTiers.Declared).ReleaseOf(u));
    }

    [Theory]
    [InlineData(true, OwnershipKind.Frozen)]
    [InlineData(true, OwnershipKind.Borrowed)]
    [InlineData(false, OwnershipKind.Frozen)]
    [InlineData(false, OwnershipKind.Borrowed)]
    public void AWrittenLeaseEndsNothingAndItsOwnerKeepsItsEnd(bool optional, OwnershipKind lease)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var v = f.Local("v", u.Type, lease);
        var plan = Plan(HandBuiltModel.Block(Declare(u, f.New(1)), HandBuiltModel.Block(Declare(v, Ref(u)))), LocalTiers.Declared);

        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(v));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(u));
    }

    [Theory]
    [InlineData(true, "Borrowed", "None", "AtExit")]
    [InlineData(false, "Borrowed", "None", "AtExit")]
    [InlineData(true, "Owner", "AtExit", "None")]
    [InlineData(false, "Owner", "AtExit", "None")]
    public void AVarAliasEndsTheValueOnlyWhereTheCheckMadeItTheOwner(bool optional, string inferred, string alias, string owner)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var v = f.Local("v", u.Type);
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, v) ? Enum.Parse<Holder>(inferred) : null, _ => null);
        var plan = Plan(HandBuiltModel.Block(Declare(u, f.New(1)), HandBuiltModel.Block(Declare(v, Ref(u)))), tiers);

        Assert.Equal(Enum.Parse<LifetimeRelease>(alias), plan.ReleaseOf(v));
        Assert.Equal(Enum.Parse<LifetimeRelease>(owner), plan.ReleaseOf(u));
    }

    [Fact]
    public void ACalleeLeavesAFrozenOrBorrowedUnionParameterToItsCaller()
    {
        Parameter[] leases = [Owned("a", f.Optional(f.Token), OwnershipKind.Frozen), Owned("b", f.Optional(f.Token), OwnershipKind.Borrowed), Owned("c", f.TokenOrText, OwnershipKind.Frozen), Owned("d", f.TokenOrText, OwnershipKind.Borrowed)];
        Parameter[] owned = [Owned("o", f.Optional(f.Token)), Owned("p", f.TokenOrText)];
        var method = f.Function("Peek", HandBuiltModel.Block(), [.. leases, .. owned]);
        var plan = LocalLifetimes.Plan(method.Body!, method, tiers: LocalTiers.Declared);

        Assert.All(leases, parameter => Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(parameter)));
        Assert.All(owned, parameter => Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(parameter)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALocalMovedIntoACallEndsNothingInTheCaller(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var take = new Method("Take", f.Void, [Owned("t", u.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        Assert.Equal(LifetimeRelease.None, Plan(HandBuiltModel.Block(Declare(u, f.New(1)), Run(f.Call(take, Ref(u)))), LocalTiers.Declared).ReleaseOf(u));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithBindingThatTookAFreshValueEndsIt(bool optional)
    {
        var (scope, b, tiers) = Fresh(Union(optional));

        Assert.Equal(LifetimeRelease.AtExit, Plan(HandBuiltModel.Block(scope), tiers).ReleaseOf(b));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWithBindingOfAFreshUnionWithAnAffineMemberIsEndedByItsScope(bool optional)
    {
        var (scope, b, tiers) = Fresh(optional ? f.Optional(f.Once) : new UnionType([f.Once, f.Text]));

        Assert.Equal<(object, LifetimeRelease)?>((b, LifetimeRelease.AtExit), Plan(HandBuiltModel.Block(scope), tiers).ReleaseAt(scope));
    }

    [Theory]
    [InlineData(true, false, "AtExit")]
    [InlineData(false, false, "AtExit")]
    [InlineData(true, true, "None")]
    [InlineData(false, true, "None")]
    public void AWithOverAnOwnerThatTookTheValueLeavesTheOwnerNothingToEnd(bool optional, bool takes, string owner)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var b = f.Local("b", u.Type);
        var scope = With(Ref(u), HandBuiltModel.Block(), b);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? takes : null);

        Assert.Equal(Enum.Parse<LifetimeRelease>(owner), Plan(HandBuiltModel.Block(Declare(u, f.New(1)), scope), tiers).ReleaseOf(u));
    }

    [Theory]
    [InlineData("switch", "declaration", "Guarded")]
    [InlineData("coalesce", "declaration", "None")]
    [InlineData("switch", "argument", "Guarded")]
    [InlineData("coalesce", "argument", "None")]
    public void ASelectionThatIsHandedOnMovesOnlyTheOwnerOfTheArmThatRan(string selection, string position, string left)
    {
        var a = f.Local("a", f.Optional(f.Token), OwnershipKind.Owned);
        var b = f.Local("b", f.Optional(f.Token), OwnershipKind.Owned);
        var c = f.Local("c", f.Optional(f.Token));
        var chosen = f.Selected(selection, Ref(a), Ref(b));
        var take = new Method("Take", f.Void, [Owned("t", chosen.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Statement handed = position == "declaration" ? Declare(c, chosen) : Run(f.Call(take, chosen));
        var plan = Plan(HandBuiltModel.Block(Declare(b, f.New(2)), Declare(a, f.New(1)), handed), LocalTiers.Declared);

        Assert.Equal(Enum.Parse<LifetimeRelease>(left), plan.ReleaseOf(a));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(b));
        Assert.Equal(position == "declaration" ? LifetimeRelease.AtExit : LifetimeRelease.None, plan.ReleaseOf(c));
    }

    [Fact]
    public void ADeclaredDropOwesAUnionFieldItDoesNotHandOn()
    {
        var holder = HandBuiltModel.Class("Sack");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Field("Slot", f.TokenOrText, OwnershipKind.Owned, default) { DeclaringType = holder };
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        holder.FieldsList.Add(slot);
        holder.MethodsList.Add(drop);

        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(drop.Body, drop, holder, tiers: LocalTiers.Declared).ReleaseOf(slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PurityCountsTheDropAUnionLocalOrParameterRunsAtItsExit(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var method = f.Function("Hold", HandBuiltModel.Block(Declare(u, f.New(1))), Owned("p", u.Type));
        var token = f.Token.MethodsList.Single(member => member.Name == "Drop");

        Assert.Equal([("u", token), ("p", token)], PurityJudge.ExitDrops(method.Body!, method).Select(exit => (exit.Name, exit.Drop)));
    }

    private (WithBlockStatement Scope, LocalVariable Binding, LocalTiers Tiers) Fresh(IMistType type)
    {
        var make = new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var b = f.Local("b", type);
        var scope = With(f.Call(make), HandBuiltModel.Block(), b);
        return (scope, b, new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, b) ? true : null));
    }

    private IMistType Union(bool optional)
    {
        return optional ? f.Optional(f.Token) : f.TokenOrText;
    }

    private static LifetimePlan Plan(Block body, LocalTiers tiers)
    {
        return LocalLifetimes.Plan(body, tiers: tiers);
    }
}