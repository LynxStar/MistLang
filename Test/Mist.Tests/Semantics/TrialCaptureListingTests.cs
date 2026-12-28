using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// Which types the interner lists as the program's own when a body is bound in a pass whose tree is dropped.
/// </summary>
[Trait("Tier", "1")]
public sealed class TrialCaptureListingTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType cell = HandBuiltModel.Class("Cell<>");
    private readonly TypeParameter size;

    public TrialCaptureListingTests()
    {
        size = new TypeParameter("N", 0, cell.Scope, cell) { IsDependent = true, Domain = built.Type("Int32") };
        cell.TypeParametersList.Add(size);
    }

    [Fact]
    public void IsolatingTrialTypesPreservesTheModelsConversionRules()
    {
        var original = built.Interner;
        var isolated = built.Model.Discarding(() => built.Interner, isolateTypes: true);

        Assert.NotSame(original, isolated);
        Assert.Same(original.Emitted, isolated.Emitted);
        Assert.Same(original, built.Interner);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public void ATypeOverACaptureMadeInADroppedPassIsNotListed(bool isolateTypes, bool keepsTree, bool listed)
    {
        var (closing, union) = built.Model.Discarding(Bind, isolateTypes, keepsTree);

        Assert.Equal(listed, built.Interner.ConstructedTypes.Contains(closing));
        Assert.Equal(listed, built.Interner.UnionTypes.Contains(union));
    }

    [Fact]
    public void ATypeOverADroppedCaptureIsStillInternedOnce()
    {
        var capture = built.Model.Discarding(Capture);

        Assert.Same(Close(capture), Close(capture));
        Assert.Empty(built.Interner.ConstructedTypes);
    }

    [Fact]
    public void ATypeOverACaptureOfTheKeptTreeIsListedThoughADroppedPassSpellsItFirst()
    {
        var kept = Capture();
        var closing = built.Model.Discarding(() => Close(kept));

        Assert.Same(closing, Assert.Single(built.Interner.ConstructedTypes));
    }

    [Fact]
    public void ANestedPassKeepsDroppingAfterTheInnerOneEnds()
    {
        var closing = built.Model.Discarding(() =>
        {
            _ = built.Model.Discarding(Capture);
            return Close(Capture());
        });

        Assert.DoesNotContain(closing, built.Interner.ConstructedTypes);
        Assert.Contains(Close(Capture()), built.Interner.ConstructedTypes);
    }

    private (ConstructedType Closing, UnionType Union) Bind()
    {
        var closing = Close(Capture());
        return (closing, (UnionType)built.Interner.GetOrCreateUnionType([closing, built.Type("Void")]));
    }

    private ConstructedType Close(SlotCapture capture)
    {
        return built.Interner.GetOrCreateConstructedType(cell, [capture.Value]);
    }

    private SlotCapture Capture()
    {
        var value = HandBuiltRefinements.Local(built.Type("Int32"), "n", offset: 4);
        return Assert.IsType<SlotCapture>(SlotValueBinder.Capture(value, size, "n", built.Interner));
    }
}