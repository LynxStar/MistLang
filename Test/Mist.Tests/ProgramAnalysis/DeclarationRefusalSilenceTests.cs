using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The queries every other rule asks so that a declaration the tier rules refuse draws one report: a refused parameter
/// (an indexer's at any tier) lends nothing any rule judges.
/// </summary>
[Trait("Tier", "1")]
public sealed class DeclarationRefusalSilenceTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("an untiered owned value", true)]
    [InlineData("a 'ref frozen' owned value", true)]
    [InlineData("a tier on an ordinary type", true)]
    [InlineData("a borrowed owned value", false)]
    [InlineData("an untiered ordinary value", false)]
    [InlineData("a frozen owned value of an indexer", true)]
    [InlineData("a frozen ordinary value of an indexer", true)]
    [InlineData("an untiered ordinary value of an indexer", false)]
    public void ARefusedParameterIsOneNoUseOfItIsJudgedFor(string parameter, bool refused)
    {
        var declared = parameter switch
        {
            "a frozen owned value of an indexer" => Parameter("k", f.Engine, false, false, OwnershipKind.Frozen),
            "a frozen ordinary value of an indexer" => Parameter("k", f.Counter, false, false, OwnershipKind.Frozen),
            "an untiered ordinary value of an indexer" => Parameter("k", f.Counter, false, false, OwnershipKind.Unrestricted),
            "a 'ref frozen' owned value" => Parameter("e", f.Engine, false, true, OwnershipKind.Frozen, refFirst: true),
            "a tier on an ordinary type" => Parameter("c", f.Counter, false, false, OwnershipKind.Frozen),
            "a borrowed owned value" => Parameter("e", f.Engine, false, false, OwnershipKind.Borrowed),
            "an untiered ordinary value" => Parameter("c", f.Counter, false, false, OwnershipKind.Unrestricted),
            _ => Parameter("e", f.Engine, false, false, OwnershipKind.Unrestricted),
        };
        declared.OfIndexer = parameter.EndsWith("of an indexer", StringComparison.Ordinal);
        var local = new LocalVariable(declared.Name, declared.Type) { Parameter = declared, Ownership = declared.Modifier.Ownership, IsRef = declared.Modifier.IsRef };

        Assert.Equal(refused, DeclarationTiers.RefusesParameter(local, f.Clones));
    }
}