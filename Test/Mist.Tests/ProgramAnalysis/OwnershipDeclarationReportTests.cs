using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnershipDeclarationReportTests
{
    private readonly DeclarationFragments fragment = new();

    [Fact]
    public void AnOwnedValueInAnOrdinaryTypeIsReportedAtTheFieldWithTheDeclarationThatAdmitsIt()
    {
        var garage = fragment.Class("Garage");
        garage.FieldsList.Add(new Field("Main", Engine(), OwnershipKind.Unrestricted, default) { DeclaringType = garage, DeclarationNode = HandBuiltModel.Node(37) });

        var diagnostic = Assert.Single(fragment.Run(new OwnedFieldTypeAnalyzer()));

        Assert.Equal("MIST0531", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Field 'Main' of 'Garage' has owned value type 'Engine', but 'Garage' is not an owned type, and an ordinary type holds no owned value. Declare 'Garage' 'owned', or change the field's type.",
            diagnostic.Message);
    }

    [Fact]
    public void AnOwnedTypeHoldingAnOwnedValueIsAdmitted()
    {
        var car = fragment.Class("Car");
        car.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        car.FieldsList.Add(new Field("Main", Engine(), OwnershipKind.Unrestricted, default) { DeclaringType = car, DeclarationNode = HandBuiltModel.Node(37) });

        Assert.Empty(fragment.Run(new OwnedFieldTypeAnalyzer()));
    }

    [Theory]
    [InlineData(true, "MIST0237")]
    [InlineData(false, null)]
    public void AChangeableFieldIsRefusedOnlyInAnOwnedType(bool owned, string? expected)
    {
        var holder = fragment.Class("Holder");
        holder.Modifiers = DeclarationFragments.Public with { IsOwned = owned };
        holder.FieldsList.Add(new Field("Text", new ClassType("StringBuilder", "System.Text", new Scope(null), null, null), OwnershipKind.Unrestricted, default)
        {
            DeclaringType = holder,
            DeclarationNode = HandBuiltModel.Node(37),
        });

        var found = fragment.Run(new OwnedFieldTypeAnalyzer());

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(38, diagnostic.Position().Start.Column));
    }

    [Fact]
    public void AStaticFieldOfAnOwnedValueTypeIsRefusedAtItsDeclaration()
    {
        var declaring = fragment.Class("C");
        declaring.FieldsList.Add(new Field("S", Engine(), OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = declaring,
            DeclarationNode = HandBuiltModel.Node(37),
        });

        var diagnostic = Assert.Single(fragment.Run(new DisciplineAnalyzer()));

        Assert.Equal("MIST0510", diagnostic.Number.Value);
        Assert.Equal(38, diagnostic.Position().Start.Column);
        Assert.Equal(
            "Static field 'S' of 'C' cannot be marked 'owned' or hold an owned value: a static field is reachable from everywhere, so its value would be shared.",
            diagnostic.Message);
    }

    [Fact]
    public void AStaticFieldHoldingNoOwnedValueIsAdmitted()
    {
        var declaring = fragment.Class("C");
        declaring.FieldsList.Add(new Field("S", fragment.Class("Box"), OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = declaring,
            DeclarationNode = HandBuiltModel.Node(37),
        });

        Assert.Empty(fragment.Run(new DisciplineAnalyzer()));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, "Linear class 'D' cannot derive from owned class 'B': a value held as its base is not dropped at the end of its scope, so the drop it owes would never run.")]
    [InlineData(SubstructuralDiscipline.Affine, "Affine class 'D' cannot derive from owned class 'B': the base permits repeated calls to Drop() on the same value, but an affine value may be dropped at most once.")]
    [InlineData(SubstructuralDiscipline.None, null)]
    public void AClassWhoseDropObligationDiffersFromItsBaseIsRefusedNamingBoth(SubstructuralDiscipline derived, string? message)
    {
        var parent = fragment.Class("B");
        parent.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        _ = DeclarationFragments.Method(parent, "Drop", fragment.Built.Type("Void"));
        var type = fragment.Class("D");
        type.BaseType = parent;
        type.Modifiers = DeclarationFragments.Public with { IsOwned = derived == SubstructuralDiscipline.None, Discipline = derived };

        var found = fragment.Run(new DisciplineAnalyzer());

        Assert.Equal(message is null ? [] : [message], found.Select(diagnostic => diagnostic.Message));
        Assert.All(found, diagnostic => Assert.Equal("MIST0573", diagnostic.Number.Value));
    }

    private ClassType Engine()
    {
        var engine = fragment.Class("Engine");
        engine.Modifiers = DeclarationFragments.Public with { IsOwned = true };
        return engine;
    }
}