using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class InheritedSlotNameTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType cell;
    private readonly ClassType four;

    public InheritedSlotNameTests()
    {
        cell = Declare("Cell<,>");
        four = Declare("Four<,>");
        four.BaseType = slots.Closed(cell, four.TypeParametersList[0], slots.Literal(4));
    }

    [Theory]
    [InlineData(false, "__N")]
    [InlineData(true, "__Nǀ1")]
    public void ATestReadsTheSlotOfTheClassItNames(bool ofDerived, string member)
    {
        using var routes = SlotRoutes.Enter(slots.Refinements.Built.Model, [Slot(cell), Slot(four)]);

        Assert.Contains($".{member} == 4)", Asked(slots.Closed(ofDerived ? four : cell, UnknownType.Instance, slots.Literal(4))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, ".__N is ")]
    [InlineData(true, ".__Nǀ1 is ")]
    public void APropertyPatternReadsTheSlotOfTheClassItNames(bool ofDerived, string read)
    {
        using var routes = SlotRoutes.Enter(slots.Refinements.Built.Model, [Slot(cell), Slot(four)]);
        var asked = slots.Closed(ofDerived ? four : cell, UnknownType.Instance, UnknownType.Instance);
        var slot = Slot(ofDerived ? four : cell);
        var matched = new ComparisonPattern(HandBuiltModel.Node(), slots.Int, ComparisonKind.Equal, HandBuiltModel.Literal(slots.Int, 4));
        var tested = new PropertyPattern(HandBuiltModel.Node(), asked,
            [new PropertySubpattern(HandBuiltModel.Node(), "N", matched, slots.Int, new TypeResult(slot))], null, new TypeTestPattern(HandBuiltModel.Node(), asked, null));

        Assert.Contains(read, Asked(tested), StringComparison.Ordinal);
    }

    [Fact]
    public void ASlotTakesANameOfItsOwnOnlyWhereABaseCarriesOneOfItsName()
    {
        using(SlotRoutes.Enter(slots.Refinements.Built.Model, [Slot(four)]))
        {
            Assert.Equal("__N", SlotRoutes.Hidden(Slot(four)));
        }

        var six = Declare("Six<,>");
        six.BaseType = slots.Closed(four, six.TypeParametersList[0], slots.Literal(6));
        using var routes = SlotRoutes.Enter(slots.Refinements.Built.Model, [Slot(cell), Slot(four), Slot(six)]);

        Assert.Equal(["__N", "__Nǀ1", "__Nǀ2"], new[] { cell, four, six }.Select(type => SlotRoutes.Hidden(Slot(type))));
    }

    private ClassType Declare(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        type.TypeParametersList.Add(new TypeParameter("N", 1, type.Scope, type) { IsDependent = true, Domain = (MistType)slots.Int });
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }

    private static TypeParameter Slot(ClassType type)
    {
        return type.TypeParametersList[1];
    }

    private string Asked(IMistType asked)
    {
        return Asked(new TypeTestPattern(HandBuiltModel.Node(), asked, null));
    }

    private string Asked(Pattern pattern)
    {
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), pattern, slots.Refinements.Bool));
    }
}