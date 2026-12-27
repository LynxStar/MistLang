using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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
        var plan = LocalLifetimes.Plan(new FlowGraphs(), method.Body!, method, tiers: LocalTiers.Declared);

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
    [InlineData("switch", "declaration", true, "Guarded")]
    [InlineData("coalesce", "declaration", true, "None")]
    [InlineData("switch", "declaration", false, "Guarded")]
    [InlineData("switch", "argument", true, "Guarded")]
    [InlineData("coalesce", "argument", true, "None")]
    [InlineData("switch", "return", true, "Guarded")]
    [InlineData("coalesce", "return", true, "None")]
    [InlineData("coalesce", "result", true, "None")]
    [InlineData("switch", "assignment", true, "Guarded")]
    [InlineData("switch", "store", true, "Guarded")]
    [InlineData("switch", "constructor", true, "Guarded")]
    [InlineData("coalesce", "initializer", true, "None")]
    [InlineData("switch", "drop", false, "Guarded")]
    [InlineData("coalesce", "deconstruction", true, "None")]
    public void ASelectionThatIsHandedOnMovesOnlyTheOwnerOfTheArmThatRan(string selection, string position, bool optional, string left)
    {
        IMistType type = optional ? f.Optional(f.Token) : f.Token;
        var a = f.Local("a", type, OwnershipKind.Owned);
        var b = f.Local("b", type, OwnershipKind.Owned);
        var c = f.Local("c", type);
        var chosen = f.Selected(selection, Ref(a), Ref(b));
        var plan = Plan(HandBuiltModel.Block([Declare(b, f.New(2)), Declare(a, f.New(1)), .. Handed(position, chosen, c)]), LocalTiers.Declared);

        Assert.Equal(Enum.Parse<LifetimeRelease>(left), plan.ReleaseOf(a));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(b));

        if(position == "declaration")
        {
            Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(c));
        }
    }

    private Statement[] Handed(string position, Expression chosen, LocalVariable c)
    {
        var pack = HandBuiltModel.Class("Pack");
        var held = new Field("Held", chosen.Type, OwnershipKind.Owned, default) { DeclaringType = pack };
        var made = new Constructor("Pack", pack, [Owned("t", chosen.Type)], default) { DeclaringType = pack };
        var take = new Method("Take", f.Void, [Owned("t", chosen.Type)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var results = new ResultModel();
        return position switch
        {
            "declaration" => [Declare(c, chosen)],
            "argument" => [Run(f.Call(take, chosen))],
            "return" => [Return(chosen)],
            "result" => [Return(new ResultConstructionExpression(HandBuiltModel.Node(), chosen, results.Result(chosen.Type, results.Text), ResultCase.Success))],
            "assignment" => [Declare(c, null), Run(Assign(c, chosen))],
            "store" => [Run(Store(held, chosen))],
            "constructor" => [Run(new NewExpression(HandBuiltModel.Node(), pack, [chosen], made, [], [chosen.Type]))],
            "initializer" => [Run(new NewExpression(HandBuiltModel.Node(), pack, [], null,
                [new ObjectInitializerAssignment(HandBuiltModel.Node(), held.Name, chosen, held.Type, member: new FieldResult(held, pack, []))], []))],
            "drop" => [Run(DropOf(chosen))],
            "deconstruction" => [new TupleDeconstructionStatement([c, f.Local("n", f.Int32)], f.Tuple(chosen, HandBuiltModel.Literal(f.Int32, 3)))],
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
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

        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(new FlowGraphs(), drop.Body, drop, holder, tiers: LocalTiers.Declared).ReleaseOf(slot));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PurityCountsTheDropAUnionLocalOrParameterRunsAtItsExit(bool optional)
    {
        var u = f.Local("u", Union(optional), OwnershipKind.Owned);
        var method = f.Function("Hold", HandBuiltModel.Block(Declare(u, f.New(1))), Owned("p", u.Type));
        var token = f.Token.MethodsList.Single(member => member.Name == "Drop");

        Assert.Equal([("u", token), ("p", token)], PurityJudge.ExitDrops(new FlowGraphs(), method.Body!, method).Select(exit => (exit.Name, exit.Drop)));
    }

    [Theory]
    [InlineData("untracked", "s")]
    [InlineData("lent-argument", "lent t")]
    [InlineData("lent-declaration", "lent v")]
    [InlineData("value-task", "pending")]
    public void PurityCountsTheDropOfAUnionMemberOnEveryExitPath(string path, string name)
    {
        var shared = f.Optional(f.Shared);
        var optional = f.Optional(f.Token);
        var peek = new Method("Peek", f.Void, [Owned("t", optional, OwnershipKind.Frozen)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var pending = f.ValueTaskOf(optional);
        Statement body = path switch
        {
            "untracked" => Declare(f.Local("s", shared), f.Call(Maker(shared))),
            "lent-argument" => Run(f.Call(peek, f.Call(Maker(optional)))),
            "lent-declaration" => Declare(f.Local("v", optional, OwnershipKind.Frozen), f.Call(Maker(optional))),
            "value-task" => Declare(f.Local("pending", pending), f.Call(Maker(pending))),
            _ => throw new ArgumentOutOfRangeException(nameof(path)),
        };
        var method = f.Function("Hold", HandBuiltModel.Block(body));
        var member = (path == "untracked" ? f.Shared : f.Token).MethodsList.Single(drop => drop.Name == "Drop");

        Assert.Contains((name, member), PurityJudge.ExitDrops(new FlowGraphs(), method.Body!, method).Select(exit => (exit.Name, exit.Drop)));
    }

    private Method Maker(IMistType type)
    {
        return new Method("Make", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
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
        return LocalLifetimes.Plan(new FlowGraphs(), body, tiers: tiers);
    }
}