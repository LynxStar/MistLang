using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneConformanceTests
{
    private readonly CloneFragments f = new();

    [Fact]
    public void AnUntieredOwnedCloneFillerReportsResultNotOwnedAndTheUnfilledSlot()
    {
        var engine = Class("Engine", owned: true);
        var findings = Conform(engine, ownedReturn: false).Concat(f.Model.Analyze(new DeclarationTierAnalyzer(), types: [f.Clonable, engine])).ToList();

        Assert.Equal(["MIST0186", "MIST0556"], findings.Select(finding => finding.Number.Value).Order(StringComparer.Ordinal));
        Assert.Contains(findings, finding => finding.Message.Contains("'Clone' returns the owned value type 'Engine' without 'owned'", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOwnedCloneTakingThisOwnedDoesNotFillIClonable()
    {
        var diagnostic = Assert.Single(Conform(Class("Engine", owned: true), ownedReturn: true, thisTier: ThisTier.Owned));

        Assert.Equal("MIST0544", diagnostic.Number.Value);
        Assert.Contains("'Engine Clone()'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACloneThatNeitherReturnsOwnedNorLeavesItsReceiverIsRefusedForEach()
    {
        var found = Conform(Class("Engine", owned: true), ownedReturn: false, thisTier: ThisTier.Owned);

        Assert.Equal(["MIST0186", "MIST0544"], found.Select(diagnostic => diagnostic.Number.Value).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("owned-type-owned-clone")]
    [InlineData("ordinary-type-plain-clone")]
    [InlineData("ordinary-type-owned-clone")]
    [InlineData("copyable-owned-struct-plain-clone")]
    [InlineData("owned-clone-lending-this")]
    public void AFillerThatKeepsTheSlotsPromiseFillsIClonable(string shape)
    {
        var point = Struct("Point");
        point.Modifiers = Public with { IsOwned = true, IsReadonly = true };

        var found = shape switch
        {
            "owned-type-owned-clone" => Conform(Class("Engine", owned: true), ownedReturn: true),
            "ordinary-type-plain-clone" => Conform(Class("Cache"), ownedReturn: false),
            "ordinary-type-owned-clone" => Conform(Class("Cache"), ownedReturn: true),
            "copyable-owned-struct-plain-clone" => Conform(point, ownedReturn: false),
            _ => Conform(Class("Engine", owned: true), ownedReturn: true, thisTier: ThisTier.Borrowed),
        };

        Assert.Empty(found);
    }

    private IReadOnlyList<Diagnostic> Conform(ConcreteType type, bool ownedReturn, ThisTier? thisTier = null)
    {
        f.Conform(type);
        var clone = new Method("Clone", type, [], Public with { IsOwned = ownedReturn })
        {
            DeclaringType = type,
            DeclaredThisTier = thisTier,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(Return(New(type))),
        };
        type.MethodsList.Add(clone);
        return f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Clonable, type]);
    }
}