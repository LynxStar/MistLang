using Mist.ProgramAnalysis.Flow;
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
/// A member that spends a selection as its receiver takes only the arm the selection chose, so a holder whose arm was not
/// chosen still releases its value; and a with over a relevant value of a type parameter keeps its holder's own release, as
/// one over a closed relevant type does, where a linear one hands its release to the with.
/// </summary>
[Trait("Tier", "2")]
public sealed class SpentSelectionLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(ThisTier.Owned, "Guarded")]
    [InlineData(ThisTier.Borrowed, "AtExit")]
    public void AReceiverThatSpendsASelectionTakesOnlyTheArmItChose(ThisTier tier, string expected)
    {
        var spend = new Method("Spend", f.Void, [], default) { DeclaringType = f.Token, DeclaredThisTier = tier, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        f.Token.MethodsList.Add(spend);
        var t = f.Local("t", f.Optional(f.Token));
        var receiver = new CoalesceExpression(HandBuiltModel.Node(), Ref(t), f.New(5), f.Token);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Spend", f.Void), [], f.Void, spend, []);

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(t, f.New(1)), Run(call)));

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), plan.ReleaseOf(t));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Relevant, "AtExit")]
    [InlineData(TypeParameterConstraintKind.Linear, "None")]
    public void AWithOverARelevantTypeParameterKeepsItsHoldersRelease(TypeParameterConstraintKind constraint, string expected)
    {
        var item = new TypeParameter("X", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(constraint));
        var x = new Parameter("x", item);
        var scope = With(Ref(x), HandBuiltModel.Block());
        var function = f.Function("RW", HandBuiltModel.Block(scope), x);

        var plan = LocalLifetimes.Plan(function.Body!, function);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), plan.ReleaseOf(x));
    }
}