using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies: a clone the binder inserts calls the type's <c>Clone()</c> as a written one would, so a lease
/// that cannot give the access that <c>Clone()</c> needs is refused there, and a member cloning <c>this</c> needs it.
/// </summary>
[Trait("Tier", "2")]
public sealed class AutomaticCloneReceiverTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(ThisTier.Borrowed, new[] { "MIST0231" })]
    [InlineData(null, new string[0])]
    public void AnAutomaticCloneOfAFrozenLeaseIsRefusedWhereItsCloneNeedsMoreThanTheLeaseGives(ThisTier? cloneTier, string[] expected)
    {
        Clone(cloneTier);
        var x = Bound(Parameter("x", f.Engine, OwnershipKind.Frozen));
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var pass = new Method("Pass", f.Void, [x.Parameter!], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(Run(Call(keep, new CloneExpression(HandBuiltModel.Node(), Ref(x))))),
        };

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(expected, found);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, ThisTier.Borrowed)]
    [InlineData(null, ThisTier.None)]
    public void AMemberThatClonesThisNeedsWhatItsCloneNeeds(ThisTier? cloneTier, ThisTier needed)
    {
        Clone(cloneTier);
        var keep = Static("Keep", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var give = f.Body(f.Engine, "Give", null, Run(Call(keep, new CloneExpression(HandBuiltModel.Node(), This(f.Engine)) { PendingSelf = true })));

        Assert.Equal(needed, new ThisTiers().Inferred(give));
    }

    private void Clone(ThisTier? tier)
    {
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Engine,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(new ReturnStatement(New(f.Engine), f.Engine)),
        });
    }
}