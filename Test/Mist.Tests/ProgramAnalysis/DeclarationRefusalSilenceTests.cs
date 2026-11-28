using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The queries every other rule asks so that a declaration the tier rules refuse draws one report: a refused result
/// gives its callers the owned value its fix writes, a refused parameter (an indexer's at any tier) lends nothing any rule
/// judges, and a context binding is left to the flow only where the flow refuses its move.
/// </summary>
[Trait("Tier", "1")]
public sealed class DeclarationRefusalSilenceTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("an untiered result of an owned value", true)]
    [InlineData("an operator result of an owned value", true)]
    [InlineData("a cast result of an owned value without 'owned'", true)]
    [InlineData("an untiered result of an ordinary type", false)]
    [InlineData("an untiered result of a copyable value", false)]
    public void ARefusedResultGivesItsCallersAnOwnedValue(string result, bool owned)
    {
        var modifiers = DeclarationFragments.Public with { IsStatic = true };
        var method = result switch
        {
            "an operator result of an owned value" => new Operator(OperatorKind.Plus, f.Engine, [Parameter("a", f.Engine, false, false, OwnershipKind.Borrowed)], modifiers) { DeclarationNode = HandBuiltModel.Node(37) },
            "a cast result of an owned value without 'owned'" => new CastOperator(f.Engine, Parameter("n", f.Int32, false, false, OwnershipKind.Unrestricted), isImplicit: true, modifiers) { DeclarationNode = HandBuiltModel.Node(37) },
            "an untiered result of an ordinary type" => new Method("Make", f.Counter, [], modifiers) { DeclarationNode = HandBuiltModel.Node(37) },
            "an untiered result of a copyable value" => new Method("Make", f.Int32, [], modifiers) { DeclarationNode = HandBuiltModel.Node(37) },
            _ => new Method("Make", f.Engine, [], modifiers) { DeclarationNode = HandBuiltModel.Node(37) },
        };

        Assert.Equal(owned, DeclarationTiers.GivesOwned(method));
    }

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

    [Theory]
    [InlineData("a linear context binding", true)]
    [InlineData("an owned context binding", false)]
    [InlineData("a linear local", false)]
    public void OnlyAContextBindingTheFlowRefusesToMoveIsLeftToTheFlow(string binding, bool installed)
    {
        var local = new LocalVariable("ctx", binding == "an owned context binding" ? f.Engine : f.Token) { IsContextBound = binding != "a linear local" };

        Assert.Equal(installed, OwnedDestinations.InstalledContext(local));
    }
}