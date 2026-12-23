using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class BoxedReencodingTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly StructType grid;
    private readonly ConstructedType asked;

    public BoxedReencodingTests()
    {
        grid = HandBuiltModel.Struct("Grid<,>");
        grid.TypeParametersList.Add(new TypeParameter("T", 0, grid.Scope, grid));
        grid.TypeParametersList.Add(new TypeParameter("M", 1, grid.Scope, grid) { IsDependent = true, Domain = (MistType)slots.Int });
        asked = slots.Closed(grid, UnknownType.Instance, UnknownType.Instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABindingSharesTheBoxOnlyWhereTheTestedValueIsHeldInOne(bool isBoxed)
    {
        var bound = new LocalVariable("bound", asked);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), asked, bound);
        using var routes = SlotRoutes.Enter([grid.TypeParametersList[1]]);
        using var anchors = SlotAnchors.Enter([]);
        var subject = isBoxed ? slots.Refinements.Built.Interner.GetOrCreateUnionType([asked, slots.Refinements.Built.Type("Void")]) : UnknownType.Instance;
        ViewedStructs.Reset();

        _ = PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(),
            HandBuiltRefinements.Local(subject, "x"), pattern, slots.Refinements.Bool));

        Assert.Equal(isBoxed, ViewedStructs.Shares(new LocalReferenceExpression(HandBuiltModel.Node(), bound)));
    }
}