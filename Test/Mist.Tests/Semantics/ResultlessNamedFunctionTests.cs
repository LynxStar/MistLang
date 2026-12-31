using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ResultlessNamedFunctionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StandardFuncWithoutArgumentsFailsOnce(bool pure)
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        var node = ParsedSyntax.Parse(pure ? "pure Func" : "Func", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void AnotherTypeNamedFuncCanBeUsedWithoutArguments()
    {
        var f = new BindingFragments();
        var definition = HandBuiltModel.Class("Func");
        f.Register(definition);
        var node = ParsedSyntax.Parse("Func", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.False(resolution.IsFailed);
        Assert.Same(definition, resolution.Type);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("Func", false, false)]
    [InlineData("Func<>", false, false)]
    [InlineData("Func<,,,>", false, false)]
    [InlineData("Func<,>", true, true)]
    public void EmptyFunctionListUsesTheVisibleTypeFamily(string? shadow, bool qualified, bool standard)
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        if(shadow is not null)
        {
            f.Register(HandBuiltModel.Class(shadow));
        }

        var node = ParsedSyntax.Parse(qualified ? "Standard.Func<>" : "Func<>", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Same(standard ? ProgramModelDiagnostics.FunctionTypeNeedsAResult : ParserDiagnostics.ParseIncomplete,
            Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void EmptyFunctionListInAnArrayRetainsTheArrayShape()
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        f.Register(f.Built.Type("Array<,>"));
        var node = ParsedSyntax.Parse("Func<>[1]", MistParser.WithPositions.ParseSingleTypeRef);

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, Indexability.ArrayElement(resolution.Type));
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Theory]
    [InlineData("Func", false, false)]
    [InlineData("Func", false, true)]
    [InlineData("Unfinished", false, false)]
    [InlineData("Func", true, false)]
    public void InferredArrayStorageCarriesOnlyAReportedElementTypeFailure(string name, bool hasSignature, bool missingIndex)
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        f.Register(f.Built.Type("Array<,>"));
        f.Types.DeclareTopLevelType("Unfinished", ErrorType.Instance);
        var element = hasSignature ? $"{name}<Int32, Int32>" : name;
        var declaration = ParsedSyntax.Statement($"var slots = new {element}[1];");
        var local = Assert.IsType<LocalDeclarationStatement>(
            StatementBinder.BindStatement(declaration, f.Binding, f.Builder)).Local;

        var index = missingIndex ? "missing" : "1";
        var assignment = ParsedSyntax.Expression($"slots[{index}] = x => x");
        var bound = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(assignment, f.Binding, f.Builder));
        var diagnostics = f.Diagnostics.Admitted.Select(diagnostic => diagnostic.Descriptor);

        if(hasSignature)
        {
            Assert.False(local.TypeIsFailed);
            Assert.Same(f.Built.Type("Int32"), Assert.Single(Assert.IsType<LambdaExpression>(bound.Value).Parameters).Type);
            Assert.Empty(diagnostics);
        }
        else if(name == "Unfinished")
        {
            Assert.False(local.TypeIsFailed);
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, Assert.Single(diagnostics));
        }
        else
        {
            Assert.True(local.TypeIsFailed);
            Assert.Same(ErrorType.Instance, Assert.IsType<ErrorExpression>(bound.Target).FailedStorageType);
            MistDiagnostic[] expected = missingIndex
                ? [ProgramModelDiagnostics.FunctionTypeNeedsAResult, ProgramModelDiagnostics.UnresolvedIdentifier]
                : [ProgramModelDiagnostics.FunctionTypeNeedsAResult];
            Assert.Equal(expected, diagnostics);
        }
    }

    private static void RegisterStandardFunc(BindingFragments f)
    {
        var definition = f.Built.Type("Func<,>");
        definition.TypeParametersList.Add(new TypeParameter("TArgs", 0, definition.Scope, definition)
        {
            PackKind = TypePackKind.Unbracketed,
            Domain = HandBuiltModel.Class("TypeArray"),
        });
        definition.TypeParametersList.Add(new TypeParameter("TResult", 1, definition.Scope, definition));
        f.Register(definition);
    }
}