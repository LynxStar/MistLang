using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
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

    [Theory]
    [InlineData("frozen parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("readonly ref parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("field of a frozen holder", ThisTier.Borrowed, "MIST0231")]
    [InlineData("cast of a frozen parameter", ThisTier.Borrowed, "MIST0231")]
    [InlineData("owned local", ThisTier.Borrowed, null)]
    [InlineData("borrowed parameter", ThisTier.Borrowed, null)]
    [InlineData("field of a borrowed holder", ThisTier.Borrowed, null)]
    [InlineData("frozen parameter", null, null)]
    [InlineData("readonly ref parameter", ThisTier.Frozen, "MIST0231")]
    [InlineData("frozen parameter", ThisTier.Frozen, null)]
    public void ACopyALendMakesNeedsWhatItsSlotsClonesNeedOfItsSource(string source, ThisTier? cloneTier, string? expected)
    {
        Clone(cloneTier);
        var holder = Class("Holder", new MemberModifiers { IsOwned = true });
        var slot = Hold(holder, "S", f.Margin);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var frozen = Bound(Parameter("p", f.Margin, OwnershipKind.Frozen));
        var owned = Local("o", f.Margin, OwnershipKind.Owned);
        var (lent, given) = source switch
        {
            "readonly ref parameter" => ReadonlyRef("p", f.Margin),
            "field of a frozen holder" => Holding(holder, slot, OwnershipKind.Frozen),
            "field of a borrowed holder" => Holding(holder, slot, OwnershipKind.Borrowed),
            "cast of a frozen parameter" => (new CastExpression(HandBuiltModel.Node(), Ref(frozen), f.Margin, [], f.Margin), frozen.Parameter),
            "owned local" => (Ref(owned), null),
            "borrowed parameter" => Holding(null, null, OwnershipKind.Borrowed),
            _ => (Ref(frozen), frozen.Parameter),
        };
        Statement[] statements = given is null ? [Declare(owned, New(f.Margin)), Run(Call(tune, Copy(lent)))] : [Run(Call(tune, Copy(lent)))];
        var pass = new Method("Pass", f.Void, given is null ? [] : [given], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(statements),
        };

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData(null, ThisTier.Borrowed, new string[0])]
    [InlineData(ThisTier.Frozen, ThisTier.Borrowed, new[] { "MIST0231", "MIST0232" })]
    public void AMemberThatLendsACopyOfThisNeedsWhatTheCopyNeeds(ThisTier? declared, ThisTier inferred, string[] expected)
    {
        Clone(ThisTier.Borrowed);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var give = new Method("Give", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Margin,
            DeclaredThisTier = declared,
            DeclarationNode = HandBuiltModel.Node(),
            Body = HandBuiltModel.Block(Run(Call(tune, Copy(This(f.Margin))))),
        };
        f.Margin.MethodsList.Add(give);

        var found = f.Model.Analyze(new TierAnalyzer(), give.Body!, owner: f.Margin, member: give).Select(diagnostic => diagnostic.Number.Value).Order();

        Assert.Equal(inferred, new ThisTiers().Inferred(give));
        Assert.Equal(expected, found);
    }

    [Fact]
    public void AnInferredLocalLentAsACopyIsInferredAtTheTierTheCopyNeeds()
    {
        Clone(ThisTier.Borrowed);
        var tune = Static("Tune", f.Void, Parameter("s", f.Margin, OwnershipKind.Borrowed));
        var s = Local("s", f.Margin, OwnershipKind.Owned);
        var copy = Local("s2", f.Margin, infers: true);
        var pass = new Method("Pass", f.Void, [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Counter,
            Body = HandBuiltModel.Block(Declare(s, New(f.Margin)), Declare(copy, Ref(s)), Run(Call(tune, Copy(Ref(copy))))),
        };

        var found = f.Model.Analyze(new TierAnalyzer(), pass.Body!, owner: f.Counter, member: pass);

        Assert.Empty(found);
    }

    private static CloneExpression Copy(Expression source)
    {
        return new CloneExpression(HandBuiltModel.Node(), source, copiesOwnedFields: true);
    }

    private static (Expression Lent, Parameter Given) ReadonlyRef(string name, IMistType type)
    {
        var given = new Parameter(name, type, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted));
        return (Ref(new LocalVariable(name, type) { Parameter = given, IsRef = true }), given);
    }

    private (Expression Lent, Parameter Given) Holding(ClassType? holder, Field? slot, OwnershipKind tier)
    {
        var bound = Bound(Parameter(holder is null ? "p" : "h", (IMistType?)holder ?? f.Margin, tier));
        return (slot is null ? Ref(bound) : Access(Ref(bound), slot), bound.Parameter!);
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