using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class WholeClosingDecisionTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    public void AClosingNamedInsideItsOwnersIsEnclosedByEachOfThem()
    {
        var (outer, middle, inner) = Nest();

        var whole = SlotRoutes.Whole(Construct(inner, shapes.Integer));

        Assert.Equal([shapes.Integer], whole.TypeArguments);
        Assert.Same(middle, whole.Enclosing!.Definition);
        Assert.Equal(middle.TypeParametersList, whole.Enclosing.TypeArguments);
        Assert.Equal(outer.TypeParametersList, whole.Enclosing.Enclosing!.TypeArguments);
    }

    [Fact]
    public void ADefinitionSubstitutedThroughItsOwnerKeepsItsOwnParametersOpen()
    {
        var (outer, middle, inner) = Nest();
        var around = new ConstructedType(middle, [shapes.String], Construct(outer, shapes.Integer));

        var whole = SlotRoutes.Whole(new ConstructedType(inner, [], around));

        Assert.Equal(inner.TypeParametersList, whole.TypeArguments);
        Assert.Same(around, whole.Enclosing);
    }

    [Fact]
    public void AClosingThatNamesEveryTypeAroundItStaysItself()
    {
        var (outer, middle, inner) = Nest();
        var nested = new ConstructedType(inner, [shapes.Integer], new ConstructedType(middle, [shapes.String], Construct(outer, shapes.Integer)));
        var top = Construct(outer, shapes.String);

        Assert.Same(nested, SlotRoutes.Whole(nested));
        Assert.Same(top, SlotRoutes.Whole(top));
    }

    private (ConcreteType Outer, ConcreteType Middle, ConcreteType Inner) Nest()
    {
        var outer = shapes.Type("Outer<>");
        _ = Parameter(outer, "A");
        var middle = new ClassType("Middle<>", "Probe", new Scope(null), outer, null);
        _ = Parameter(middle, "B");
        var inner = new StructType("Inner<>", "Probe", new Scope(null), middle, null);
        _ = Parameter(inner, "C");
        return (outer, middle, inner);
    }
}