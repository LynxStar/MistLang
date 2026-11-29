using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// <see cref="OwningUses"/> lists where a value is taken so that a field is never moved out of; the destination judges
/// (<see cref="OwnedDestinations"/>, the owned-return judge, a consuming receiver's tier and the flow's pattern moves) refuse
/// taking a value nothing owns. They stay separate because each judges more than the site, but they must agree on what a
/// taking site is: a lease handed to each kind of use is listed with that kind and refused once there. A <c>with</c> block
/// over a lease is a view, never an install, so <see cref="UseKind.Install"/> has its row in <see cref="SlotMoveSiteTests"/>.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwningUseAgreementTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType locked;

    public OwningUseAgreementTests()
    {
        locked = Class("Locked", new MemberModifiers { IsOwned = true });
        _ = Hold(locked, "Count", f.Counter);
    }

    [Theory]
    [InlineData("Store", "MIST0264", nameof(OwnershipAnalyzer))]
    [InlineData("Argument", "MIST0264", nameof(OwnershipAnalyzer))]
    [InlineData("Receiver", "MIST0231", nameof(TierAnalyzer))]
    [InlineData("Return", "MIST0263", nameof(OwnershipAnalyzer))]
    [InlineData("Element", "MIST0264", nameof(OwnershipAnalyzer))]
    [InlineData("Split", "MIST0264", nameof(OwnershipAnalyzer))]
    [InlineData("Pattern", "MIST0592", nameof(PatternOwnershipAnalyzer))]
    public void ALeaseHandedToATakingUseIsListedWithItsKindAndRefusedOnceThereByItsJudge(string use, string number, string judge)
    {
        var kind = Enum.Parse<UseKind>(use);
        var pair = Tuple(locked, f.Int32);
        var lease = Bound(Parameter("b", kind == UseKind.Split ? pair : locked, OwnershipKind.Borrowed));
        var taken = Ref(lease, 37);
        var close = f.Method(locked, "Close", ThisTier.Owned);
        var take = Static("Take", f.Void, Parameter("t", locked, OwnershipKind.Owned));
        Statement statement = kind switch
        {
            UseKind.Store => Declare(Local("x", locked, OwnershipKind.Owned), taken),
            UseKind.Argument => Run(Call(take, taken)),
            UseKind.Receiver => Run(CallOn(taken, close, 37)),
            UseKind.Return => new ReturnStatement(taken, locked),
            UseKind.Element => Declare(Local("p", pair, OwnershipKind.Owned), Literal(pair, taken, HandBuiltModel.Literal(f.Int32, 1L))),
            UseKind.Split => new TupleDeconstructionStatement([Local("x", locked, OwnershipKind.Owned), Local("n", f.Int32)], taken),
            _ => Run(new IsPatternExpression(HandBuiltModel.Node(), taken, new TypeTestPattern(HandBuiltModel.Node(37), locked, Local("w", locked)) { MovesScrutinee = true }, f.Model.Type("Boolean"))),
        };
        var member = new Method("M", kind == UseKind.Return ? locked : f.Void, [lease.Parameter!], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = locked,
            Body = HandBuiltModel.Block(statement),
            ReturnOwnership = kind == UseKind.Return ? OwnershipKind.Owned : OwnershipKind.Unrestricted,
        };
        locked.MethodsList.Add(member);

        var uses = OwningUses.Of(member.Body!, LocalOwnership.For(member.Body!), new ThisTiers(), f.Model.Model.Clones, new HashSet<Expression>());
        Assert.Contains(uses, use => use.Kind == kind && ReferenceEquals(OwnershipAnalyzer.Unwrapped(use.Value), taken));

        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new HandOutAnalyzer(), new PatternOwnershipAnalyzer(), new TierAnalyzer()];
        var reported = analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, [.. f.Types, locked], locked, member)
            .Select(found => (By: analyzer.GetType().Name, Found: found))).ToList();
        var (by, refused) = Assert.Single(reported, pair => pair.Found.Number.Value == number);
        Assert.Equal(kind == UseKind.Return ? new[] { "MIST0508" } : [], reported.Where(pair => pair.Found.Number.Value != number).Select(pair => pair.Found.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Equal((judge, number), (by, refused.Number.Value));
    }
}