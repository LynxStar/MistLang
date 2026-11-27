using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11: a Mist member an owned type fills a .NET slot with is called by .NET with references
/// .NET keeps, so it is refused where it takes a tier .NET cannot give, and only a slot .NET declares is judged.
/// </summary>
[Trait("Tier", "2")]
public sealed class ClrCallbackSiteTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(ThisTier.Owned, true, true, false)]
    [InlineData(ThisTier.Borrowed, true, true, false)]
    [InlineData(ThisTier.Frozen, true, false, false)]
    [InlineData(ThisTier.Owned, false, false, false)]
    [InlineData(ThisTier.Owned, true, true, true)]
    [InlineData(ThisTier.Frozen, true, false, true)]
    public void AMemberFillingADotNetSlotTakesNoTierDotNetCannotGive(ThisTier tier, bool foreign, bool refused, bool throughAMistAbstract)
    {
        var motor = OwnedSlotFragments.Class("Motor", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(motor, "Rpm", f.Int32);
        var comparable = new AbstractType("IComparable", "System", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { IsClrProjected = foreign },
        };
        comparable.MethodsList.Add(new Method("CompareTo", f.Int32, [new Parameter("other", f.Model.Type("Object"))], new MemberModifiers { IsClrProjected = foreign })
        {
            DeclaringType = comparable,
        });
        var mist = new AbstractType("IRanked", "Probe", new Scope(null), null, null);
        mist.BaseAbstractTypes.Add(comparable);
        motor.BaseAbstractTypes.Add(throughAMistAbstract ? mist : comparable);
        var other = new Parameter("other", motor, new ParameterModifier(false, false, OwnershipKind.Frozen)) { DeclarationNode = DeclarationFragments.At<ParameterNode>() };
        motor.MethodsList.Add(new Method("CompareTo", f.Int32, [other], DeclarationFragments.Public)
        {
            DeclaringType = motor,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(),
            DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(37),
        });

        var found = f.Model.Analyze(new ClrBoundaryAnalyzer(), types: [motor]);

        Assert.Equal(refused ? ["MIST0599"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }
}