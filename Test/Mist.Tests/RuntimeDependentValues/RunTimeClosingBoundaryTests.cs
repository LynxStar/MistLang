using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The type a closing has where it comes back from CLR code (runtime-dependent-values design, <em>A run-time closing
/// at the .NET boundary</em>): a class or abstract closing that is not all literals comes back as <c>T | void</c>, a
/// struct closing does only when written with a dependent parameter or a refinement no member of which can be named,
/// an array of class closings comes back with optional elements, and none of it depends on how the backend routes the
/// declaration.
/// </summary>
[Trait("Tier", "1")]
public sealed class RunTimeClosingBoundaryTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly AbstractType sized;
    private readonly StructType cell;
    private readonly IMistType voidType;

    public RunTimeClosingBoundaryTests()
    {
        ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        sized = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ISized<>", "Probe", new Scope(null), null, null), "N", slots.Int);
        cell = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.Int);
        voidType = slots.Refinements.Built.Type("Void");
    }

    [Theory]
    [InlineData("literal", false, false)]
    [InlineData("capture", true, false)]
    [InlineData("refinement", true, false)]
    [InlineData("dependent parameter", true, true)]
    [InlineData("unknown", true, false)]
    [InlineData("unnamed refinement", true, true)]
    public void AClassOrAbstractClosingComesBackOptionalUnlessAllLiteralsAndAStructClosingOnlyWhereNoCSharpTypeNamesItsSlot(
        string written, bool referenceLifted, bool structLifted)
    {
        var argument = Argument(written);

        Assert.Equal(referenceLifted, RunTimeClosings.Qualifies(slots.Closed(ring, argument)));
        Assert.Equal(referenceLifted, RunTimeClosings.Qualifies(slots.Closed(sized, argument)));
        Assert.Equal(structLifted, RunTimeClosings.Qualifies(slots.Closed(cell, argument)));
    }

    [Fact]
    public void ALiftedClosingIsItsTypeOrVoidAndALiteralClosingComesBackAsItself()
    {
        var literal = slots.Closed(ring, slots.Literal(5));
        var captured = slots.Closed(ring, Argument("capture"));

        Assert.Same(literal, RunTimeClosings.Lift(literal, voidType, Interner));
        var lifted = Assert.IsType<UnionType>(RunTimeClosings.Lift(captured, voidType, Interner));
        Assert.True(OptionalUnion.ContainsVoid(lifted));
        Assert.Contains(captured, lifted.Constituents);
    }

    [Fact]
    public void AnArrayOfClassClosingsComesBackWithOptionalElementsAndAnArrayOfStructClosingsKeepsItsElements()
    {
        var length = slots.Literal(2);
        var rings = slots.Closed(slots.Array, slots.Closed(ring, Argument("capture")), length);
        var cells = slots.Closed(slots.Array, slots.Closed(cell, Argument("dependent parameter")), length);

        var lifted = Assert.IsType<ConstructedType>(RunTimeClosings.Lift(rings, voidType, Interner));

        Assert.Same(slots.Array, lifted.Definition);
        Assert.True(OptionalUnion.ContainsVoid(Assert.IsType<UnionType>(lifted.TypeArguments[0])));
        Assert.Same(length, lifted.TypeArguments[1]);
        Assert.Same(cells, RunTimeClosings.Lift(cells, voidType, Interner));
        Assert.False(RunTimeClosings.Qualifies(rings));
    }

    [Fact]
    public void TheBoundaryTypeIsTheSameWhicheverRouteTheBackendTakes()
    {
        var captured = slots.Closed(ring, Argument("capture"));
        var parameter = slots.Closed(cell, Argument("dependent parameter"));
        bool carried;
        bool valued;

        using(SlotRoutes.Enter([]))
        {
            carried = RunTimeClosings.Qualifies(captured) && RunTimeClosings.Qualifies(parameter);
        }

        using(SlotRoutes.Enter([ring.TypeParametersList[0], cell.TypeParametersList[0]]))
        {
            valued = RunTimeClosings.Qualifies(captured) && RunTimeClosings.Qualifies(parameter);
        }

        Assert.True(carried);
        Assert.True(valued);
    }

    [Fact]
    public void AClrArrayParameterTakesTheOptionalElementsOfTheArrayItWasHandedBack()
    {
        var length = slots.Literal(2);
        var element = slots.Closed(ring, Argument("capture"));
        var declared = slots.Closed(slots.Array, element, length);
        var handed = Assert.IsType<ConstructedType>(RunTimeClosings.Lift(declared, voidType, Interner));
        var clr = new Parameter("array", declared) { IsClrProjected = true };
        var mist = new Parameter("array", declared);

        Assert.Same(handed, ClrInboundLifting.Parameter(clr, declared, handed, Interner));
        Assert.Same(declared, ClrInboundLifting.Parameter(mist, declared, handed, Interner));
        Assert.Same(declared, ClrInboundLifting.Parameter(clr, declared, declared, Interner));
    }

    private TypeInterner Interner => slots.Refinements.Built.Interner;

    private IMistType Argument(string written)
    {
        return written switch
        {
            "literal" => slots.Literal(7),
            "capture" => slots.Capture(new LocalVariable("k", slots.Int)).Value,
            "refinement" => new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null),
            "dependent parameter" => slots.Dependent("M"),
            "unknown" => Interner.GetOrCreateUnknownValue(slots.Int),
            _ => new RefinementArgument(slots.Int, HandBuiltRefinements.RefinePattern(slots.Int,
                slots.Refinements.Compare(slots.Int, ComparisonKind.LessThan, HandBuiltRefinements.Local(slots.Int, "limit")), "Below"), null),
        };
    }
}