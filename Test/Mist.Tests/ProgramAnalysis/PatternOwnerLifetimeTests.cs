using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternOwnerLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AMoveOfTheBindingBeforeItsBranchIsEnteredIsAMoveOfItsHolder()
    {
        var u = f.Local("u");
        var t = f.Local("t");
        var passed = Ref(t);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Both(f.Moving(Ref(u), t), f.Call(f.Take, passed)), HandBuiltModel.Block()));
        var plan = LocalLifetimes.Plan(body);

        Assert.Equal([new LifetimeMark(u, Owned: false)], plan.MarksAfter(passed));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(t));
    }

    [Fact]
    public void ATestNoBranchGuardsHandsTheValueOverAsItMatches()
    {
        var u = f.Local("u");
        var t = f.Local("t");
        var test = f.Moving(Ref(u), t);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(u, f.New(1)), Declare(f.Local("ok", f.Boolean), f.Both(test, f.Condition()))));

        Assert.Same(t, Assert.Single(plan.Bound[test]));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(u));
    }

    [Fact]
    public void AFieldItsTypesOwnDropTestsIsHandedToTheBinding()
    {
        var t = f.Local("t");
        var drop = f.HolderDrop(HandBuiltModel.Block(When(f.Moving(Ref(f.First), t), HandBuiltModel.Block(Run(f.Call(f.Take, Ref(t)))))));
        var plan = LocalLifetimes.Plan(drop.Body!, drop, f.Holder);

        Assert.Same(f.First, plan.Taken[t].Holder);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(f.First));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(t));
    }

    [Theory]
    [InlineData("a field read")]
    [InlineData("a tested field")]
    public void AFieldPathOverATemporaryIsHeldByItsStatement(string shape)
    {
        _ = f.HolderDrop(HandBuiltModel.Block());
        var made = f.Call(f.Making("MakeHolder", f.Holder));
        var field = new MemberAccessExpression(HandBuiltModel.Node(), made, f.First.Name, f.Token, member: new FieldResult(f.First, f.Holder, []));
        var statement = shape == "a field read" ? (ProgramModel.Model.Statements.Statement)Run(f.CallOn(field, conditional: false)) : When(f.Lending(field, f.Local("t")), HandBuiltModel.Block());

        Assert.Equal([made], LentValues.Once(statement));
    }
}