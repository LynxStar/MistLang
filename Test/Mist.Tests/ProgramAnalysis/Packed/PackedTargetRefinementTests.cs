using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

[Trait("Tier", "2")]
public sealed class PackedTargetRefinementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACheckedNumericCastStillOwesTheTargetPredicate(bool alias)
    {
        var h = new HandBuiltRefinements();
        var packed = HandBuiltModel.Struct("Packet");
        var number = new StructType("Byte", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        var field = new Field("Value", number, default, default) { DeclaringType = packed };
        packed.FieldsList.Add(field);
        var region = new PackedRegion(HandBuiltModel.Node(), true, 1, null);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        packed.PackedRegions.Add(region);
        IMistType refined = HandBuiltRefinements.RefinePattern(packed,
            new PropertyPattern(HandBuiltModel.Node(), packed, [new PropertySubpattern(HandBuiltModel.Node(), "Value", h.Compare(field.Type, ComparisonKind.GreaterThan, 0L), field.Type, new FieldResult(field, packed, []))]), "Positive");
        if(alias)
        {
            refined = new TypeAlias("Alias", "Probe", packed.Scope, null, new TypeAliasDeclarationNode()) { AliasedType = refined };
        }

        var cast = new CastExpression(HandBuiltModel.Node(24), h.Literal(0L, field.Type), refined, [],
            h.Built.Interner.GetOrCreateUnionType([refined, h.Built.Type("Void")]));

        var finding = Assert.Single(h.Built.Analyze(new RefinementAnalyzer(), cast));
        Assert.Equal("MIST0272", finding.Number.Value);
        Assert.Equal(25, finding.Position().Start.Column);

        var plain = new CastExpression(HandBuiltModel.Node(), cast.Operand, packed, [], packed);
        Assert.Empty(h.Built.Analyze(new RefinementAnalyzer(), plain));
    }
}