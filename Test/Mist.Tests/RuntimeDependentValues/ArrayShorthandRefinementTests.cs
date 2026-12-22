using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The name in the array shorthand's brackets, <c>int[Small]</c>, fills <c>Length</c> as the generic spelling's argument
/// list does (runtime-dependent-values Requirement 5.3): a refinement of the slot's domain becomes the refinement slot
/// argument, whether or not it fits the domain, and any other type stays the type it names.
/// </summary>
[Trait("Tier", "1")]
public sealed class ArrayShorthandRefinementTests
{
    private readonly BindingFragments f = new();
    private readonly HandBuiltRefinements refinements = new();
    private readonly MemberType array;

    public ArrayShorthandRefinementTests()
    {
        var zeroOrPositive = refinements.Refine(f.Built.Type("Int32"), ComparisonKind.GreaterThanOrEqual, 0L, "ZeroOrPositiveInt");
        array = f.Built.Type("Array<,>");
        array.TypeParametersList.Add(new TypeParameter("T", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = zeroOrPositive });
        f.Register(array);
        f.Register(refinements.Between(f.Built.Type("Int32"), 5L, 10L, "Small"));
        f.Register(refinements.Refine(f.Built.Type("Int32"), ComparisonKind.LessThan, 0L, "Neg"));
        f.Register(HandBuiltModel.Class("Box"));
    }

    private ConstructedType Shorthand(string length)
    {
        var rank = BindingFragments.At<NamedSizedArrayRankArrayRankSuffixNode>();
        rank.Length = BindingFragments.Name(length);

        return Assert.IsType<ConstructedType>(f.Builder.Resolver.ResolveNamedLength(rank, f.Built.Type("Int32"), f.Scope));
    }

    private IMistType Generic(string length)
    {
        return f.Builder.Resolver.ResolveTypeArguments(BindingFragments.TypeArguments("Int32", length), f.Scope, array)[1];
    }

    [Fact]
    public void ARefinementOfTheDomainClosesTheArrayAsTheGenericSpellingDoes()
    {
        var shorthand = Shorthand("Small");

        var argument = Assert.IsType<RefinementArgument>(shorthand.TypeArguments[1]);
        Assert.Equal("Small", argument.Refinement.Name);
        Assert.Same(Generic("Small"), argument);
        Assert.Equal("int[Small]", TypeDisplay.Mist(shorthand));
        Assert.Null(RefinementAnalyzer.DomainFinding(array.TypeParametersList[1], argument));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ARefinementOutsideTheDomainIsRefusedAsTheGenericSpellingIs()
    {
        var argument = Assert.IsType<RefinementArgument>(Shorthand("Neg").TypeArguments[1]);

        Assert.Same(Generic("Neg"), argument);
        Assert.Same(ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, RefinementAnalyzer.DomainFinding(array.TypeParametersList[1], argument));
    }

    [Fact]
    public void ATypeThatIsNoRefinementStaysTheTypeAndIsRefusedAsTheGenericSpellingIs()
    {
        var length = Shorthand("Box").TypeArguments[1];

        Assert.Equal("Box", length.Name);
        Assert.Same(Generic("Box"), length);
        Assert.Same(ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, RefinementAnalyzer.DomainFinding(array.TypeParametersList[1], length));
    }
}