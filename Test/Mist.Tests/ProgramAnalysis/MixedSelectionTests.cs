using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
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
public sealed class MixedSelectionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("switch", "binding")]
    [InlineData("switch", "owned")]
    [InlineData("switch", "return")]
    [InlineData("switch", "field")]
    [InlineData("switch", "drop")]
    [InlineData("switch", "initializer")]
    [InlineData("switch", "install")]
    [InlineData("coalesce", "binding")]
    [InlineData("coalesce", "owned")]
    [InlineData("coalesce", "return")]
    [InlineData("coalesce", "field")]
    [InlineData("coalesce", "drop")]
    [InlineData("coalesce", "initializer")]
    [InlineData("coalesce", "install")]
    public void EveryPossibleInstalledSourceIsCheckedAtTheConsumingOperation(string selection, string operation)
    {
        var r = f.Local("r");
        var selected = f.Selected(selection, Ref(r), f.New(2));
        var take = new Method("Take", f.Void, [Tiered("value", f.Token)], new MemberModifiers { IsStatic = true });
        Statement consuming = operation switch
        {
            "binding" => Declare(f.Local("alias"), selected),
            "return" => Return(selected),
            "field" => Run(Store(new Field("Value", f.Token, OwnershipKind.Owned, default) { DeclaringType = HandBuiltModel.OwnedClass("Holder") }, selected)),
            "drop" => Run(DropOf(selected)),
            "install" => With(selected, HandBuiltModel.Block()),
            "initializer" => Run(Initialized(selected)),
            _ => Run(f.Call(take, selected)),
        };
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(consuming)));
        Assert.Contains(f.Model.Analyze(new OwnershipAnalyzer(), body), diagnostic => diagnostic.Number.Value == "MIST0479");
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void OwningSelectionTransfersCleanupAtEachArmAndKeepsBothLexicalFlags(string selection)
    {
        var r = f.Local("r");
        var s = f.Local("s");
        var left = Ref(r);
        var right = Ref(s);
        var value = f.Selected(selection, left, right);
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), Declare(s, f.New(2)), With(value, HandBuiltModel.Block()));
        var plan = LocalLifetimes.Plan(body);
        Assert.Equal(r, Assert.Single(plan.MarksAfter(left)).Owner);
        Assert.Equal(s, Assert.Single(plan.MarksAfter(right)).Owner);
        Assert.Empty(plan.MarksAfter(value));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(r));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(s));
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void AnInferredSelectionWithAFreshArmOwnsEveryArm(string selection)
    {
        var r = f.Local("r");
        var alias = new LocalVariable("alias", f.Token) { InfersOwnership = true };
        var declaration = Declare(alias, f.Selected(selection, Ref(r), f.New(2)));
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(declaration, Run(f.Call(f.Peek, Ref(alias))))));

        Assert.Equal(ThisTier.Owned, LocalOwnership.For(body).Of(alias));
        Assert.Equal("MIST0479", Assert.Single(f.Model.Analyze(new OwnershipAnalyzer(), body)).Number.Value);
    }

    [Theory]
    [InlineData("switch")]
    [InlineData("coalesce")]
    public void AnInferredSelectionOfLeasesUnderAnInstallOwnsNothing(string selection)
    {
        var r = f.Local("r");
        var lent = new LocalVariable("lent", f.Token) { Ownership = OwnershipKind.Frozen, Parameter = Tiered("lent", f.Token, OwnershipKind.Frozen) };
        var alias = new LocalVariable("alias", f.Token) { InfersOwnership = true };
        var declaration = Declare(alias, f.Selected(selection, Ref(r), Ref(lent)));
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(declaration, Run(f.Call(f.Peek, Ref(alias))))));

        var locals = LocalOwnership.For(body);
        Assert.True(locals.IsLoan(alias));
        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(body).ReleaseOf(alias));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
    }

    private NewExpression Initialized(Expression value)
    {
        var container = HandBuiltModel.Class("Container");
        container.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var field = new Field("Value", f.Token, OwnershipKind.Owned, default) { DeclaringType = container };
        container.FieldsList.Add(field);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, value, field.Type, member: new FieldResult(field, container, []));
        return new NewExpression(HandBuiltModel.Node(), container, [], null, [entry], []);
    }

    [Fact]
    public void CoalescingAnOptionalLeaseKeepsBothSourcesNonOwning()
    {
        var r = f.Local("r");
        var optional = f.Local("optional", new UnionType([f.Token, f.Void]), OwnershipKind.Frozen);
        var fallback = f.Local("fallback", ownership: OwnershipKind.Frozen);
        var left = Ref(optional);
        var right = Ref(fallback);
        var selected = new CoalesceExpression(HandBuiltModel.Node(), left, right, f.Token);
        var body = HandBuiltModel.Block(Declare(r, f.New(1)), With(Ref(r), HandBuiltModel.Block(
            Declare(optional, Ref(r)), Declare(fallback, Ref(r)), With(selected, HandBuiltModel.Block()),
            Run(f.Call(f.Peek, Ref(r))))));

        Assert.True(LifetimeOwners.IsView(selected));
        Assert.Empty(f.Model.Analyze(new OwnershipAnalyzer(), body));
        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
        var plan = LocalLifetimes.Plan(body);
        Assert.Empty(plan.MarksAfter(left));
        Assert.Empty(plan.MarksAfter(right));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(optional));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(fallback));
    }

    [Fact]
    public void EmptySelectionHasNoResolvedPlace()
    {
        var value = new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32), [], f.Token);
        Assert.Same(value, OwnershipAnalyzer.Resolved(value));
    }
}