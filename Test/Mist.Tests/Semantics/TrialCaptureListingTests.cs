using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// Which types the interner lists as the program's own when a body is bound in a pass whose tree is dropped.
/// </summary>
[Trait("Tier", "2")]
public sealed class TrialCaptureListingTests
{
    private readonly BindingFragments fragments = new();
    private readonly ClassType cell = HandBuiltModel.Class("Cell<>");
    private readonly TypeParameter size;

    private HandBuiltModel Built => fragments.Built;

    public TrialCaptureListingTests()
    {
        size = new TypeParameter("N", 0, cell.Scope, cell) { IsDependent = true, Domain = Built.Type("Int32") };
        cell.TypeParametersList.Add(size);
    }

    [Fact]
    public void IsolatingTrialTypesPreservesTheModelsConversionRules()
    {
        var original = Built.Interner;
        var isolated = BindingAttempt.Probe(fragments.Builder, () => Built.Interner, isolateTypes: true);

        Assert.NotSame(original, isolated);
        Assert.Same(original.Emitted, isolated.Emitted);
        Assert.Same(original, Built.Interner);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public void ATypeOverACaptureMadeInADroppedPassIsNotListed(bool isolateTypes, bool keepsTree, bool listed)
    {
        var (closing, union) = keepsTree
            ? fragments.Binding.Attempt(fragments.Builder, _ => Bind()).RetainTree()
            : BindingAttempt.Probe(fragments.Builder, Bind, isolateTypes);

        Assert.Equal(listed, Built.Interner.ConstructedTypes.Contains(closing));
        Assert.Equal(listed, Built.Interner.UnionTypes.Contains(union));
    }

    [Fact]
    public void ATypeOverADroppedCaptureIsStillInternedOnce()
    {
        var capture = BindingAttempt.Probe(fragments.Builder, Capture);

        Assert.Same(Close(capture), Close(capture));
        Assert.Empty(Built.Interner.ConstructedTypes);
    }

    [Fact]
    public void ATypeOverACaptureOfTheKeptTreeIsListedThoughADroppedPassSpellsItFirst()
    {
        var kept = Capture();
        var closing = BindingAttempt.Probe(fragments.Builder, () => Close(kept));

        Assert.Same(closing, Assert.Single(Built.Interner.ConstructedTypes));
    }

    [Fact]
    public void ANestedPassKeepsDroppingAfterTheInnerOneEnds()
    {
        var closing = BindingAttempt.Probe(fragments.Builder, () =>
        {
            _ = BindingAttempt.Probe(fragments.Builder, Capture);
            return Close(Capture());
        });

        Assert.DoesNotContain(closing, Built.Interner.ConstructedTypes);
        Assert.Contains(Close(Capture()), Built.Interner.ConstructedTypes);
    }

    [Fact]
    public void AKeptInnerCaptureWaitsForItsEnclosingAttempt()
    {
        var outer = fragments.Binding.Attempt(fragments.Builder, child => child.Attempt(fragments.Builder, _ => Bind()).Apply());

        Assert.Empty(Built.Interner.ConstructedTypes);
        Assert.Empty(Built.Interner.UnionTypes);
        var later = Close(Capture());
        var (closing, union) = outer.Apply();

        Assert.Equal([closing, later], Built.Interner.ConstructedTypes);
        Assert.Same(union, Assert.Single(Built.Interner.UnionTypes));
    }

    private (ConstructedType Closing, UnionType Union) Bind()
    {
        var closing = Close(Capture());
        return (closing, (UnionType)Built.Interner.GetOrCreateUnionType([closing, Built.Type("Void")]));
    }

    private ConstructedType Close(SlotCapture capture)
    {
        return Built.Interner.GetOrCreateConstructedType(cell, [capture.Value]);
    }

    private SlotCapture Capture()
    {
        var value = HandBuiltRefinements.Local(Built.Type("Int32"), "n", offset: 4);
        return Assert.IsType<SlotCapture>(SlotValueBinder.Capture(value, size, "n", Built.Interner));
    }
}