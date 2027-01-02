using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class OperatorDeclarationConstructionTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType host;

    public OperatorDeclarationConstructionTests()
    {
        host = new ClassType("Holder", "Probe", f.Types, null, null);
    }

    [Fact]
    public void AGenericOperatorOwnsItsTypeParametersAndKeepsItsSyntax()
    {
        var declaration = Operator("static T operator +<T, U>(T left, U right) where T : class { }");

        var built = Build(declaration);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(["T", "U"], built.TypeParametersList.Select(parameter => parameter.Name));
        Assert.All(built.TypeParametersList, parameter => Assert.Same(built, parameter.DeclaringMethod));
        Assert.Same(built.TypeParametersList[0], built.ReturnType);
        Assert.Equal(built.TypeParametersList, built.ParametersList.Select(parameter => parameter.Type));
        Assert.NotEmpty(built.TypeParametersList[0].ConstraintsList);
        Assert.Empty(built.TypeParametersList[1].ConstraintsList);
        Assert.Same(declaration, built.DeclarationNode);
        Assert.Same(((CallableBlockBodyCallableBodyNode)declaration.Body).Block, built.Body!.Node);
        Assert.Same(host, built.DeclaringType);
        Assert.True(Assert.IsType<MethodScope>(built.Scope).IsStatic);
        Assert.False(built.ReturnTypeIsFailed);
    }

    [Fact]
    public void AMalformedOperatorIsRefusedInOrderAndStillRegistered()
    {
        var built = Build(Operator("[Lost] async Missing operator -(Int32 a, Int32 b, Int32 c) { }"));

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(
            [
                ProgramModelDiagnostics.UnresolvedType.Number, ProgramModelDiagnostics.OperatorMustBeStatic.Number,
                ProgramModelDiagnostics.AsyncOnlyOnMethods.Number, ProgramModelDiagnostics.OperatorWrongParameterCount.Number,
                ProgramModelDiagnostics.UnresolvedType.Number,
            ],
            refusals.Select(diagnostic => diagnostic.Number));
        Assert.Equal("Operator expects 1 or 2 parameter(s) but has 3.", refusals[3].Message);
        Assert.True(built.ReturnTypeIsFailed);
        Assert.Equal(3, built.ParametersList.Count);
        Assert.False(Assert.IsType<MethodScope>(built.Scope).IsStatic);
    }

    [Fact]
    public void ACastWithAFailedTargetKeepsTheFirstParameterAndTheFailure()
    {
        Cast("static async explicit operator Missing(Int32 first, Int32 second) { }");

        Assert.Equal(
            [
                ProgramModelDiagnostics.UnresolvedType.Number, ProgramModelDiagnostics.AsyncOnlyOnMethods.Number,
                ProgramModelDiagnostics.CastOperatorTooManyParameters.Number,
            ],
            f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number));
        var built = Assert.Single(host.CastOperatorsList);
        Assert.True(built.ReturnTypeIsFailed);
        Assert.False(built.IsImplicit);
        Assert.Equal("first", built.SourceParameter.Name);
        Assert.Same(built.SourceParameter, Assert.Single(built.ParametersList));
        Assert.True(Assert.IsType<MethodScope>(built.Scope).IsStatic);
    }

    [Theory]
    [InlineData("Missing.Result", 0)]
    [InlineData("intrinsic Int32", 1)]
    public void ACloneNeverResolvesAnOperatorItOmits(string head, int expected)
    {
        host.CloneSource = new ClassType("Source", "Probe", f.Types, null, null);

        new OperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(
            Operator($"static {head} operator +(Missing left, Int32 right) {{ }}"), host);

        Assert.Equal(expected, host.OperatorsList.Count);
        Assert.Equal(expected == 0, f.Diagnostics.ToImmutableArray().IsEmpty);
    }

    private Operator Build(OperatorDeclarationNode declaration)
    {
        new OperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(declaration, host);
        return Assert.Single(host.OperatorsList);
    }

    private void Cast(string text)
    {
        new CastOperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(
            ParsedSyntax.Parse(text, MistParser.WithPositions.ParseCastOperatorDeclaration), host);
    }

    private static OperatorDeclarationNode Operator(string text)
    {
        return ParsedSyntax.Parse(text, MistParser.WithPositions.ParseOperatorDeclaration);
    }

    private DelegateResolver Delegates()
    {
        var resolver = f.Builder.Resolver;
        return new DelegateResolver(f.Builder, new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), resolver);
    }
}