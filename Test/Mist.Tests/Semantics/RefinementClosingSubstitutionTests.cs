using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 1: TypeSubstitution.Apply over a refinement whose bound names the dependent parameter N.
[Trait("Tier", "1")]
public sealed class RefinementClosingSubstitutionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly TypeParameter size = new("N", 0, new Scope(null), null) { IsDependent = true };
    private readonly TypeParameter element = new("T", 1, new Scope(null), null);

    [Fact]
    public void ANamedDependentTheSubstitutionBinds_IsCarriedBesideTheSharedPredicate()
    {
        var declared = BelowSize();
        var three = new LiftedType(h.Int, 3L);

        var closed = Assert.IsType<RefinedType>(TypeSubstitution.ForParameters([size], [three]).Apply(declared, interner: null));

        Assert.NotSame(declared, closed);
        Assert.Same(declared, closed.Declaration);
        Assert.Same(declared.Predicate, closed.Predicate);
        Assert.Same(three, closed.Closing[size]);
        Assert.False(closed.IsSubstituted);
    }

    [Fact]
    public void ASubstitutionBindingNothingThePredicateNames_KeepsTheRefinementItself()
    {
        var declared = BelowSize();

        Assert.Same(declared, TypeSubstitution.ForParameters([element], [h.String]).Apply(declared, interner: null));
    }

    [Fact]
    public void ARefinementClosedTwice_ComposesTheClosings()
    {
        var forwarded = new TypeParameter("K", 0, new Scope(null), null) { IsDependent = true };
        var three = new LiftedType(h.Int, 3L);
        var once = (RefinedType)TypeSubstitution.ForParameters([size], [forwarded]).Apply(BelowSize(), interner: null);

        var twice = Assert.IsType<RefinedType>(TypeSubstitution.ForParameters([forwarded], [three]).Apply(once, interner: null));

        Assert.Same(three, twice.Closing[size]);
    }

    [Fact]
    public void ASubstitutedBase_StillCarriesTheClosing()
    {
        var declared = HandBuiltRefinements.RefinePattern(element, h.Compare(element, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), size)));
        var three = new LiftedType(h.Int, 3L);

        var closed = Assert.IsType<RefinedType>(TypeSubstitution.ForParameters([size, element], [three, h.Int]).Apply(declared, interner: null));

        Assert.Same(h.Int, closed.BaseType);
        Assert.Same(three, closed.Closing[size]);
        Assert.True(closed.IsSubstituted);
    }

    [Fact]
    public void ARefinementWhosePredicateIsNotBoundYet_ClosesOverTheParametersItsSyntaxCompares()
    {
        var declared = new RefinedType(h.Int, HandBuiltModel.Node(), "Below") { ComparedParameters = [size] };
        var three = new LiftedType(h.Int, 3L);
        var fifty = new LiftedType(h.Int, 50L);

        var union = Assert.IsType<UnionType>(new TypeInterner().GetOrCreateUnionType([close(three), close(fifty), close(three), h.String]));

        Assert.Null(declared.Predicate);
        Assert.Equal(3, union.Constituents.Count);
        Assert.Equal([three, fifty], union.Constituents.OfType<RefinedType>().Select(refined => refined.Closing[size]));

        IMistType close(LiftedType value)
        {
            return TypeSubstitution.ForParameters([size], [value]).Apply(declared, interner: null);
        }
    }

    [Fact]
    public void EqualClosings_AreOneTypeAndDifferentOnesAreNot()
    {
        var declared = BelowSize();
        var three = TypeSubstitution.ForParameters([size], [new LiftedType(h.Int, 3L)]);
        var fifty = TypeSubstitution.ForParameters([size], [new LiftedType(h.Int, 50L)]);

        Assert.Same(three.Apply(declared, interner: null), three.Apply(declared, interner: null));
        Assert.NotSame(three.Apply(declared, interner: null), fifty.Apply(declared, interner: null));
    }

    private RefinedType BelowSize()
    {
        return HandBuiltRefinements.RefinePattern(h.Int, h.Compare(h.Int, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), size)), name: null);
    }
}