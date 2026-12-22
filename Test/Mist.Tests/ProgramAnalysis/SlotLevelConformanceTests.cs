using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SlotLevelConformanceTests
{
    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;
    private readonly AbstractType poke;

    public SlotLevelConformanceTests()
    {
        u = s.U;
        poke = s.Typed(new AbstractType("IPoke", "Probe", new Scope(null), null, null));
    }

    [Theory]
    [InlineData("move", "plain", "MIST0690")]
    [InlineData("write", "readonly ref", "MIST0690")]
    [InlineData("lend", "readonly ref", "MIST0690")]
    [InlineData("lend", "readonly", "MIST0690")]
    [InlineData("write", "plain", null)]
    [InlineData("lend", "plain", null)]
    [InlineData("read", "readonly ref", null)]
    [InlineData("read", "readonly", null)]
    [InlineData("write", "readonly", "MIST0187")]
    public void AMethodThatFillsASlotIsHeldToTheLevelTheSlotStates(string use, string slot, string? expected)
    {
        Slot(slot);
        Conform(u.Gauge);
        _ = s.Method(u.Gauge, "Poke", u.F.Int32, Block(Uses(use)), DeclarationFragments.Public);

        Assert.Equal(expected is null ? [] : [expected], s.Analyze(new ConformanceAnalyzer()).Select(finding => finding.Number.Value));
    }

    [Fact]
    public void AFillerOfAnOrdinaryTypeHasNoLevelForTheSlotToHold()
    {
        Slot("readonly ref");
        Conform(u.F.Counter);
        _ = s.Method(u.F.Counter, "Poke", u.F.Int32, Block(s.Writes(u.F.Count)), DeclarationFragments.Public);

        Assert.Empty(s.Analyze(new ConformanceAnalyzer()));
    }

    [Theory]
    [InlineData("lend", "MIST0690")]
    [InlineData("read", null)]
    [InlineData("write", "MIST0187")]
    public void AGetterThatFillsAReadonlySlotIsHeldToReadonlyRef(string use, string? expected)
    {
        poke.PropertiesList.Add(new Property("Twice", u.F.Int32, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = poke, Getter = new PropertyAccessor() });
        Conform(u.Gauge);
        _ = s.Property(u.Gauge, "Twice", Block(Uses(use)), modifiers: DeclarationFragments.Public);

        Assert.Equal(expected is null ? [] : [expected], s.Analyze(new ConformanceAnalyzer()).Select(finding => finding.Number.Value));
    }

    private void Slot(string states)
    {
        poke.MethodsList.Add(new Method("Poke", u.F.Int32, [], DeclarationFragments.Public with { IsReadonly = states == "readonly" })
        {
            DeclaringType = poke,
            DeclaredThisTier = states == "readonly ref" ? ThisTier.ReadonlyRef : null,
        });
    }

    private void Conform(ConcreteType type)
    {
        type.BaseAbstractTypes.Add(poke);
    }

    private Statement Uses(string use)
    {
        return use switch
        {
            "move" => Calls(s.Sink, null, s.This),
            "lend" => Calls(s.Look, null, OwnedSlotFragments.Access(s.This, u.Inner)),
            "write" => s.Writes(u.V),
            _ => Reads(u.V),
        };
    }
}