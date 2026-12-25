using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationTierFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class RefusalRemedyTests
{
    private readonly DeclarationTierFragments f = new();

    [Theory]
    [InlineData("no base", "Declare 'Garage' 'owned', or change the field's type.")]
    [InlineData("a Mist base", "Declare 'Garage' and its base classes 'owned', or change the field's type.")]
    [InlineData("a .NET base", "Change the field's type: 'Garage' derives from 'Collection', which cannot be declared owned.")]
    [InlineData("a relevant base", "Change the field's type: 'Garage' derives from 'Lease', which cannot be declared owned.")]
    [InlineData("a relevant holder", "Change the field's type: 'Garage' cannot be declared owned.")]
    public void AnOwnedValueInAnOrdinaryTypeAdvisesDeclaringItsWholeChainOwnedOnlyWhereThatCanBeDone(string chain, string remedy)
    {
        var garage = chain == "a relevant holder" ? Relevant("Garage") : Declared("Garage", default);
        garage.BaseType = chain switch
        {
            "a Mist base" => Declared("Base", default),
            "a .NET base" => new ClassType("Collection", "System.Collections", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsClrProjected = true } },
            "a relevant base" => Relevant("Lease"),
            _ => null,
        };

        Assert.Equal(remedy, OwnedFieldTypeAnalyzer.Remedy(garage));
    }

    [Theory]
    [InlineData(true, "Declare 'Garage' 'owned' and constrain 'T' 'owned', or change the field's type.")]
    [InlineData(false, "Declare 'Garage' 'owned', or change the field's type.")]
    public void AnOrdinaryHolderIsAdvisedOwnedWithEveryOtherFieldAnOwnedTypeCannotHold(bool holdsParameter, string remedy)
    {
        var garage = Declared("Garage<>", default);
        var item = DeclarationFragments.Parameter(garage, garage.Scope, "T");
        _ = Hold(garage, "Main", f.Engine);
        _ = Hold(garage, "Spare", holdsParameter ? item : f.Int32);

        Assert.Equal(remedy, OwnedFieldTypeAnalyzer.Remedy(garage, new CloneDerivation([garage, f.Engine])));
    }

    [Theory]
    [InlineData(null, "this.Main", "")]
    [InlineData(ThisTier.Frozen, "this.Main", " To exchange it, remove 'with frozen'.")]
    [InlineData(ThisTier.ReadonlyRef, "this.Main", " To exchange it, remove 'with readonly ref'.")]
    [InlineData(ThisTier.Frozen, "a static field", "")]
    public void ARefReturnFromAReceiverDeclaredFrozenOrReadonlyAdvisesRemovingThatLevel(ThisTier? tier, string returned, string hint)
    {
        var holder = Declared("Garage", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var main = new Field("Main", f.Engine, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = returned == "a static field" }) { DeclaringType = holder };
        holder.FieldsList.Add(main);
        var get = new Method("Get", f.Engine, [], default) { DeclaringType = holder, DeclaredThisTier = tier };
        Expression value = returned == "a static field"
            ? new FieldReferenceExpression(HandBuiltModel.Node(), main)
            : new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), holder), "Main", f.Engine, member: new FieldResult(main, holder, []));
        var clones = new CloneDerivation([f.Engine, f.Token, holder]);
        var plain = DeclarationTierAnalyzer.RefReturnRemedy(f.Engine, method: null, [value], clones);

        Assert.Equal(plain + hint, DeclarationTierAnalyzer.RefReturnRemedy(f.Engine, get, [value], clones));
    }

    private static ClassType Relevant(string name)
    {
        return Declared(name, new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
    }
}