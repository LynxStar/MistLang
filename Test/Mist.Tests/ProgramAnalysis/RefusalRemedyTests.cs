using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The advice an ownership refusal gives is one the compiler then accepts for that program: no tier or 'owned' on a type
/// that cannot be declared owned, no 'Clone()' where there is none, and no plain ':=' where the slot has no default.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefusalRemedyTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("class", true)]
    [InlineData("interface", false)]
    [InlineData("array", false)]
    [InlineData("func", false)]
    [InlineData("type-parameter", false)]
    [InlineData(".NET class", false)]
    [InlineData("newtype", false)]
    public void OnlyAMistClassOrStructCanBeDeclaredOwned(string shape, bool declarable)
    {
        var type = shape switch
        {
            ".NET class" => new ClassType("List", "System", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } },
            "newtype" => new Newtype("Meters", "Probe", new Scope(null), null, DeclarationFragments.At<Generated.NewtypeDeclarationNode>()) { SourceType = f.Counter },
            _ => f.Of(shape),
        };

        Assert.Equal(declarable, DeclarationTiers.Declarable(type));
    }

    [Theory]
    [InlineData("class", "Owned", "Remove 'owned', or declare 'Counter' 'owned'.")]
    [InlineData("interface", "Frozen", "Remove 'frozen'.")]
    [InlineData("array", "Borrowed", "Remove 'borrowed'.")]
    [InlineData("class", "SlotBorrow", "Write a bare 'ref' instead of 'borrowed ref', or declare 'Counter' 'owned'.")]
    [InlineData("interface", "SlotBorrow", "Write a bare 'ref' instead of 'borrowed ref'.")]
    public void ATierOnAnOrdinaryTypeAdvisesDeclaringItOwnedOnlyWhereThatCanBeDone(string shape, string tier, string remedy)
    {
        Assert.Equal(remedy, DeclarationTierAnalyzer.OrdinaryRemedy(Site(SiteKind.Parameter, f.Of(shape), Enum.Parse<Tier>(tier))));
    }

    [Theory]
    [InlineData("an owned class with a derived Clone", "Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.")]
    [InlineData("a linear class", "Take its value with ':=', or replace it with '=:'.")]
    [InlineData("a type parameter constrained owned", "Replace it with '=:'.")]
    [InlineData("an optional owned class", "Take its value with ':=', replace it with '=:', or copy it with 'Clone()'.")]
    public void AMoveOutOfAnOwningSlotAdvisesOnlyTheExchangesAndCopyThatExist(string slot, string remedy)
    {
        var engine = f.Engine;
        var type = slot switch
        {
            "a linear class" => f.Token,
            "a type parameter constrained owned" => f.Constrained,
            "an optional owned class" => f.Model.Interner.GetOrCreateUnionType([engine, f.Void]),
            _ => engine,
        };

        Assert.Equal(remedy, SlotMoveAnalyzer.Remedy(type, new CloneDerivation([engine, f.Token, f.Counter])));
    }

    [Theory]
    [InlineData("no base", "Declare 'Garage' 'owned', or change the field's type.")]
    [InlineData("a Mist base", "Declare 'Garage' and its base classes 'owned', or change the field's type.")]
    [InlineData("a .NET base", "Change the field's type: 'Garage' derives from 'Collection', which cannot be declared owned.")]
    public void AnOwnedValueInAnOrdinaryTypeAdvisesDeclaringItsWholeChainOwnedOnlyWhereThatCanBeDone(string chain, string remedy)
    {
        var garage = Declared("Garage", default);
        garage.BaseType = chain switch
        {
            "a Mist base" => Declared("Base", default),
            "a .NET base" => new ClassType("Collection", "System.Collections.ObjectModel", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } },
            _ => null,
        };

        Assert.Equal(remedy, OwnedFieldTypeAnalyzer.Remedy(garage));
    }

    [Theory]
    [InlineData("owned", false, "Write 'owned' to take the value, or 'borrowed ref' to lend the caller's location.")]
    [InlineData("ordinary", false, "'Counter' is an ordinary type, so write a bare 'ref' to alias the caller's location, or no keyword to pass the object.")]
    [InlineData("ordinary", true, "'Counter' is an ordinary type, so write 'readonly ref' to lend a view of the caller's location, or a bare 'ref' to alias it.")]
    public void AMalformedParameterSpecifierAdvisesASpellingItsTypeAccepts(string type, bool isReadonly, string remedy)
    {
        var parameter = Parameter("x", type == "owned" ? f.Engine : f.Counter, isReadonly, true, isReadonly ? OwnershipKind.Borrowed : OwnershipKind.Owned);
        var refusal = isReadonly ? DeclarationModifierDiagnostics.ReadonlySlotBorrow : DeclarationModifierDiagnostics.RefWithOwned;

        Assert.Equal(remedy, DeclarationPlacementAnalyzer.Remedy(refusal, parameter, f.Clones));
    }
}