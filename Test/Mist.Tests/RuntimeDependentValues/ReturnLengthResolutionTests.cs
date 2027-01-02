using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class ReturnLengthResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly Parameter n;

    public ReturnLengthResolutionTests()
    {
        var array = f.Built.Type("Array<,>");
        array.TypeParametersList.Add(new TypeParameter("T", 0, array.Scope, array));
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = f.Built.Type("Int32") });
        f.Register(array);

        f.Register(HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", f.Built.Type("Int32")));
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        f.Register(box);

        n = new Parameter("n", f.Built.Type("Int32"), new ParameterModifier(IsReadonly: true, IsRef: false, OwnershipKind.Unrestricted));
    }

    private IReadOnlyList<string> Numbers()
    {
        return [.. f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value)];
    }

    [Fact]
    public void TheReturnTypesOwnLengthHoldsTheParameter()
    {
        var syntax = ParsedSyntax.Parse("int[n]", MistParser.WithPositions.ParseTypeReference);
        var returned = Assert.IsType<ConstructedType>(f.Builder.Resolver.ResolveReturnType(syntax, f.Scope, [n]));

        Assert.Same(n, Assert.IsType<ParameterValue>(returned.TypeArguments[1]).Parameter);
        Assert.Equal("int[n]", TypeDisplay.Mist(returned));
        Assert.Empty(Numbers());
    }

    [Theory]
    [InlineData("Box<int[n]>")]
    [InlineData("Ring<n>")]
    [InlineData("int[n]?")]
    [InlineData("func[n]?")]
    public void ReturnLengthNameRequiresATopLevelNonOptionalArray(string type)
    {
        var syntax = ParsedSyntax.Parse(type, MistParser.WithPositions.ParseTypeReference);
        _ = f.Builder.Resolver.ResolveReturnType(syntax, f.Scope, [n]);

        Assert.Equal(["MIST0487"], Numbers());
    }

    [Fact]
    public void AParametersTypeKeepsRefusingTheName()
    {
        var syntax = ParsedSyntax.Parse("int[n]", MistParser.WithPositions.ParseTypeReference);
        _ = f.Builder.Resolver.Resolve(syntax, f.Scope);

        Assert.Equal(["MIST0487"], Numbers());
    }

    [Fact]
    public void ARefusedReturnParameterFailsTheWholeArrayAndDoesNotEscapeItsResolution()
    {
        var syntax = ParsedSyntax.Parse("int[n]", MistParser.WithPositions.ParseTypeReference);
        var resolver = f.Builder.Resolver;
        var mutable = new Parameter("n", n.Type);

        var refused = resolver.ResolveReturnTypeWithFailure(syntax, f.Scope, [mutable]);
        var ordinary = resolver.ResolveWithFailure(syntax, f.Scope);

        Assert.True(refused.IsFailed);
        Assert.Same(ErrorType.Instance, refused.Type);
        Assert.True(ordinary.IsFailed);
        Assert.Same(ErrorType.Instance, Assert.IsType<ConstructedType>(ordinary.Type).TypeArguments[1]);
        Assert.Equal(["MIST0504", "MIST0487"], Numbers());
    }

    [Fact]
    public void EqualNamesInNestedRanksOnlyCaptureAtTheOuterRank()
    {
        var syntax = ParsedSyntax.Parse("(int[n])[n]", MistParser.WithPositions.ParseTypeReference);

        var result = f.Builder.Resolver.ResolveReturnTypeWithFailure(syntax, f.Scope, [n]);

        Assert.True(result.IsFailed);
        var outer = Assert.IsType<ConstructedType>(result.Type);
        Assert.Same(n, Assert.IsType<ParameterValue>(outer.TypeArguments[1]).Parameter);
        Assert.Same(ErrorType.Instance, Assert.IsType<ConstructedType>(outer.TypeArguments[0]).TypeArguments[1]);
        Assert.Equal(["MIST0487"], Numbers());
    }
}