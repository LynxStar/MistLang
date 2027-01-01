using Mist.ProgramModel.Construction;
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
        var isolated = BindingAttempt.Probe(fragments.Builder, trial => trial.ProgramModel.TypeInterner, isolateTypes: true);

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
            ? fragments.Binding.Attempt(fragments.Builder, (_, builder) => Bind(builder)).RetainTree()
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
        var kept = Capture(fragments.Builder);
        var closing = BindingAttempt.Probe(fragments.Builder, trial => Close(kept, trial));

        Assert.Same(closing, Assert.Single(Built.Interner.ConstructedTypes));
    }

    [Fact]
    public void ANestedPassKeepsDroppingAfterTheInnerOneEnds()
    {
        var closing = BindingAttempt.Probe(fragments.Builder, trial =>
        {
            _ = BindingAttempt.Probe(trial, Capture);
            return Close(Capture(trial), trial);
        });

        Assert.DoesNotContain(closing, Built.Interner.ConstructedTypes);
        Assert.Contains(Close(Capture(fragments.Builder)), Built.Interner.ConstructedTypes);
    }

    [Fact]
    public void AnIndependentParentCaptureStaysListedWhileTheChildIsPending()
    {
        var held = BindingAttempt.Probe(fragments.Builder, trial =>
        {
            var capture = Capture(trial);
            var dropped = Close(capture, trial);
            var parent = Close(Capture(fragments.Builder));
            Assert.Same(parent, Assert.Single(Built.Interner.ConstructedTypes));
            Assert.Same(dropped, Close(capture));
            return parent;
        });

        Assert.Same(held, Assert.Single(Built.Interner.ConstructedTypes));
    }

    [Fact]
    public void AKeptInnerCaptureWaitsForItsEnclosingAttempt()
    {
        var outer = fragments.Binding.Attempt(fragments.Builder, (child, trial) => child.Attempt(trial, (_, builder) => Bind(builder)).Apply());

        Assert.Empty(Built.Interner.ConstructedTypes);
        Assert.Empty(Built.Interner.UnionTypes);
        var later = Close(Capture(fragments.Builder));
        var (closing, union) = outer.Apply();

        Assert.Equal([closing, later], Built.Interner.ConstructedTypes);
        Assert.Same(union, Assert.Single(Built.Interner.UnionTypes));
    }

    private (ConstructedType Closing, UnionType Union) Bind(BuilderContext builder)
    {
        var closing = Close(Capture(builder), builder);
        return (closing, (UnionType)builder.ProgramModel.TypeInterner.GetOrCreateUnionType([closing, Built.Type("Void")]));
    }

    private ConstructedType Close(SlotCapture capture, BuilderContext? builder = null)
    {
        return (builder ?? fragments.Builder).ProgramModel.TypeInterner.GetOrCreateConstructedType(cell, [capture.Value]);
    }

    private SlotCapture Capture(BuilderContext builder)
    {
        var value = HandBuiltRefinements.Local(Built.Type("Int32"), "n", offset: 4);
        return Assert.IsType<SlotCapture>(SlotValueBinder.Capture(value, size, "n", builder.ProgramModel.TypeInterner));
    }
}