using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class LocalTiersPlanTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AReadonlyAliasOfAnOrdinaryTypeIsNoLeaseSoThePlanLeavesItsScopeExitDropToItsDeclaration()
    {
        var held = f.Local("held", f.Shared);
        var alias = new LocalVariable("alias", f.Shared) { IsRef = true, IsReadonly = true };
        var declaration = Declare(alias, Ref(held));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(held, f.New(1, f.Shared)), declaration), tiers: LocalTiers.Declared);

        Assert.False(plan.Covers(declaration));
    }

    [Theory]
    [InlineData("Owner", "AtExit", "None")]
    [InlineData("Borrowed", "None", "AtExit")]
    public void ANameDeclaredFromAnOwnerEndsTheValueOnlyWhereTheCheckMadeItTheOwner(string inferred, string alias, string original)
    {
        var source = f.Local("original", ownership: OwnershipKind.Owned);
        var declared = f.Local("alias");
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), HandBuiltModel.Block(Declare(declared, Ref(source))));
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, tiers: new LocalTiers(asked => ReferenceEquals(asked, declared) ? Enum.Parse<Holder>(inferred) : null, _ => null));

        Assert.Equal(Enum.Parse<LifetimeRelease>(alias), plan.ReleaseOf(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(original), plan.ReleaseOf(source));
    }

    [Theory]
    [InlineData(false, "None")]
    [InlineData(true, "AtExit")]
    public void AnInsertedCloneEndsItsSourceOnlyWhereTheCheckMadeItACopyOfALease(bool lent, string original)
    {
        var source = f.Local("original", ownership: OwnershipKind.Owned);
        var lease = f.Local("lease", ownership: OwnershipKind.Borrowed);
        var clone = new CloneExpression(HandBuiltModel.Node(), Ref(lent ? lease : source));
        var mine = f.Local("mine", ownership: OwnershipKind.Owned);
        var body = HandBuiltModel.Block([Declare(source, f.New(1)), .. lent ? [Declare(lease, Ref(source))] : Array.Empty<Statement>(), Declare(mine, clone)]);
        var graphs = new FlowGraphs(f.Model.Model);
        var results = Check(body, graphs);
        var plan = LocalLifetimes.Plan(graphs, body);

        Assert.Equal(lent, results.RunsClone(clone));
        Assert.Equal(Enum.Parse<LifetimeRelease>(original), plan.ReleaseOf(source));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(mine));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInsertedCloneThatIsAMoveHandsItsSourceOnAfterTheLastArgumentThatMayThrow(bool selected)
    {
        var source = f.Local("original", ownership: OwnershipKind.Owned);
        var taken = selected ? f.Selected("switch", Ref(source), Ref(source)) : Ref(source);
        var clone = new CloneExpression(HandBuiltModel.Node(), taken);
        var later = f.Call(f.Risky);
        var pair = new Method("Pair", f.Void, [Owned("t", f.Token), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), Run(f.Call(pair, clone, later)));
        var graphs = new FlowGraphs(f.Model.Model);
        _ = Check(body, graphs);
        var plan = LocalLifetimes.Plan(graphs, body);

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(source));
        Assert.False(plan.HoldsOperand(clone));
        Assert.Equal([new LifetimeMark(source, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData(true, "AtExit")]
    [InlineData(false, "None")]
    public void AWithBindingEndsItsValueOnlyWhereItsScopeTookIt(bool takes, string release)
    {
        var binding = f.Local("installed");
        var scope = With(f.Call(f.Make), HandBuiltModel.Block(), binding);
        var tiers = new LocalTiers(_ => Holder.Borrowed, asked => ReferenceEquals(asked, scope) || ReferenceEquals(asked, binding) ? takes : null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(scope), tiers: tiers);

        Assert.Equal(Enum.Parse<LifetimeRelease>(release), plan.ReleaseOf(binding));
    }

    [Theory]
    [InlineData(true, "None", "AtExit")]
    [InlineData(false, "AtExit", "None")]
    public void AnAliasOfAnOwnedUnionOwesCleanupOnlyWhenItTakesOwnership(bool usedAfter, string alias, string original)
    {
        var (made, look, result) = Carrier();
        var source = new LocalVariable("made", result) { InfersOwnership = true };
        var declared = new LocalVariable("alias", result) { InfersOwnership = true };
        Statement[] after = usedAfter ? [Run(f.Call(look, Ref(source)))] : [];
        var body = HandBuiltModel.Block([Declare(source, f.Call(made)), HandBuiltModel.Block(Declare(declared, Ref(source)), Run(f.Call(look, Ref(declared)))), .. after]);
        var results = Check(body);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, tiers: results.Locals);

        Assert.Equal(usedAfter, results.Locals.IsLoan(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(alias), plan.ReleaseOf(declared));
        Assert.Equal(Enum.Parse<LifetimeRelease>(original), plan.ReleaseOf(source));
    }

    [Fact]
    public void AWithOverAnInferredLeaseOfAnOwnedUnionEndsNothing()
    {
        var (made, look, result) = Carrier();
        var source = new LocalVariable("made", result) { InfersOwnership = true };
        var declared = new LocalVariable("alias", result) { InfersOwnership = true };
        var binding = f.Local("installed", result);
        var with = With(Ref(declared), HandBuiltModel.Block(), binding);
        var inner = HandBuiltModel.Block(Declare(declared, Ref(source)), with);
        var body = HandBuiltModel.Block(Declare(source, f.Call(made)), inner, Run(f.Call(look, Ref(source))));
        var results = Check(body);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, tiers: results.Locals);

        Assert.True(results.Locals.IsLoan(declared));
        Assert.Equal(false, results.Takes(with));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(source));
    }

    private OwnershipResults Check(Block body, FlowGraphs? graphs = null)
    {
        return OwnershipResults.Of(f.Model.Context(new OwnershipCheckAnalyzer(), new DiagnosticBag(), body, [f.Token, f.Sink], graphs: graphs));
    }

    private (Method Made, Method Look, IMistType Result) Carrier()
    {
        var result = new UnionType([f.Token, f.Model.Type("String")]);
        var made = new Method("Made", result, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink, ReturnOwnership = OwnershipKind.Owned };
        var look = new Method("Look", f.Void, [Owned("value", result, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return (made, look, result);
    }
}