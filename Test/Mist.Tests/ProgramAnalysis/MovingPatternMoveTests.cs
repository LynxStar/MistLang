using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class MovingPatternMoveTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AUnionAMovingPatternMayHaveConsumedCannotBePassedOn()
    {
        var u = f.Local("u", f.TokenOrText, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), f.Local("t")), HandBuiltModel.Block()), Pass(u));

        Assert.Equal("MIST0227", Assert.Single(f.AnalyzeMoves(body)).Number.Value);
    }

    [Fact]
    public void ALendingPatternLeavesTheUnionToBePassedOn()
    {
        var u = f.Local("u", f.TokenOrText, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Lending(Ref(u), f.Local("t")), HandBuiltModel.Block()), Pass(u));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    [Fact]
    public void AUnionRefilledInTheMovingPatternsBranchCanBePassedOn()
    {
        var u = f.Local("u", f.TokenOrText, OwnershipKind.Owned);
        var refill = HandBuiltModel.Block(Run(Assign(u, f.New(2))));
        var body = HandBuiltModel.Block(Declare(u, f.New(1)), When(f.Moving(Ref(u), f.Local("t")), refill), Pass(u));

        Assert.Empty(f.AnalyzeMoves(body));
    }

    private ExpressionStatement Pass(LocalVariable union)
    {
        var take = new Method("TakeUnion", f.Void, [Owned("u", f.TokenOrText)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        return Run(f.Call(take, Ref(union)));
    }
}