using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DeclaredTypeFailureBindingTests
{
    [Theory]
    [InlineData("initialized")]
    [InlineData("uninitialized")]
    [InlineData("for")]
    [InlineData("with")]
    [InlineData("foreach")]
    [InlineData("function")]
    [InlineData("lambda")]
    public void DeclaredTypeRefusalSurvivesEveryParameterAndLocalConstruction(string site)
    {
        var f = new BindingFragments();
        var local = BindLocal(f, site, "Missing");

        Assert.Equal("r", local.Name);
        Assert.True(local.IsFailed);
        Assert.Same(ErrorType.Instance, local.Type);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", diagnostic.Number.Value);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        var column = site switch
        {
            "for" or "with" => 6,
            "foreach" => 10,
            "function" => 8,
            "lambda" => 2,
            _ => 1,
        };
        Assert.Equal(new LinePositionSpan(new LinePosition(1, column), new LinePosition(1, column + "Missing".Length)), diagnostic.Position());

        ReportOverload(f, local);
        _ = Assert.Single(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("initialized")]
    [InlineData("uninitialized")]
    [InlineData("for")]
    [InlineData("with")]
    [InlineData("foreach")]
    [InlineData("function")]
    [InlineData("lambda")]
    public void AnUnfinishedDeclaredTypeStillReportsItsOverloadRefusal(string site)
    {
        var f = new BindingFragments();
        f.Types.DeclareTopLevelType("Unfinished", ErrorType.Instance);
        var local = BindLocal(f, site, "Unfinished");

        Assert.False(local.IsFailed);
        Assert.Same(ErrorType.Instance, local.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        ReportOverload(f, local);
        Assert.Equal("MIST0390", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("initialized")]
    [InlineData("uninitialized")]
    [InlineData("for")]
    [InlineData("with")]
    [InlineData("foreach")]
    [InlineData("function")]
    [InlineData("lambda")]
    public void AValidDeclaredTypeKeepsItsTypeWithoutFailure(string site)
    {
        var f = new BindingFragments();
        var local = BindLocal(f, site, "Int32");

        Assert.False(local.IsFailed);
        Assert.Same(f.Built.Type("Int32"), local.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void UnrelatedEarlierDiagnosticsDoNotMarkTheNextResolutionFailed()
    {
        var f = new BindingFragments();
        var failed = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("Missing"), f.Scope);
        var valid = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("Int32"), f.Scope);
        f.Types.DeclareTopLevelType("Unfinished", ErrorType.Instance);
        var unfinished = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("Unfinished"), f.Scope);

        Assert.True(failed.IsFailed);
        Assert.False(valid.IsFailed);
        Assert.False(unfinished.IsFailed);
        _ = Assert.Single(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AFailedTypeInsideAConstructedFunctionRetainsItsPositiveEvidence()
    {
        var f = new BindingFragments();
        var node = ParsedSyntax.TypeReference("func<Missing, Int32>");

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        var function = Assert.IsType<FunctionType>(resolution.Type);
        Assert.Same(ErrorType.Instance, Assert.Single(function.ParameterTypes));
        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("Missing", true)]
    [InlineData("Unfinished", false)]
    [InlineData("String", false)]
    public void AReportedParameterTypeFailureBelongsToTheLambdaWhileItsBodyStaysBound(string parameterType, bool failed)
    {
        var f = new BindingFragments();
        f.Types.DeclareTopLevelType("Unfinished", ErrorType.Instance);
        var integer = f.Built.Type("Int32");
        _ = f.Local("result", integer);
        f.Binding.TargetType = f.Built.Interner.GetOrCreateFunctionType([integer], integer);
        var syntax = ParsedSyntax.Parse($"({parameterType} x) => result", MistParser.WithPositions.ParseLambdaExpression);

        var lambda = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(syntax, f.Binding, f.Builder));

        Assert.Equal(failed, PriorFailure.Of(lambda));
        Assert.Equal(failed, Assert.Single(lambda.Parameters).TypeIsFailed);
        _ = Assert.IsType<LocalReferenceExpression>(lambda.Result);
        string[] expected = failed ? ["MIST0298"] : [];
        Assert.Equal(expected, f.Diagnostics.Admitted.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public void NestedLambdaUsesTheReportedFailureOfTheResultSlot(bool blockBodied, bool reported, bool hasSignature)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        IMistType target = hasSignature ? f.Built.Interner.GetOrCreateFunctionType([integer], ErrorType.Instance) : ErrorType.Instance;
        var parameter = hasSignature ? "x" : "(Int32 x)";
        var syntax = ParsedSyntax.Parse(blockBodied ? $"{parameter} => {{ return x => x; }}" : $"{parameter} => x => x",
            MistParser.WithPositions.ParseLambdaExpression);
        f.Binding.ReturnType = integer;
        f.Binding.ReturnTypeIsFailed = !reported;

        using(f.Binding.PushTargetType(target, isFailed: reported))
        {
            _ = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(syntax, f.Binding, f.Builder));
            Assert.Equal(reported, f.Binding.TargetTypeIsFailed);
        }

        Assert.Same(integer, f.Binding.ReturnType);
        Assert.Equal(!reported, f.Binding.ReturnTypeIsFailed);
        string[] expected = reported ? [] : ["MIST0360"];
        Assert.Equal(expected, f.Diagnostics.Admitted.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(false, "MIST0360")]
    [InlineData(true, "MIST0296")]
    public void AFailedCompositeTargetStillReportsTheIndependentLiteralElement(bool array, string expectedDiagnostic)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var error = ErrorType.Instance;
        var integer = f.Built.Type("Int32");
        if(array)
        {
            using(f.Binding.PushTargetType(f.Builder.Resolver.ConstructArray(error, length: 2), isFailed: true))
            {
                _ = f.BindPostfix("[x => x, missing]", f.Binding);
            }
        }
        else
        {
            using(f.Binding.PushTargetType(f.Built.Interner.GetOrCreateTupleType([error, integer]), isFailed: true))
            {
                _ = f.BindPostfix("(x => x, x => x)", f.Binding);
            }
        }

        Assert.Equal(expectedDiagnostic, Assert.Single(f.Diagnostics.Admitted).Number.Value);
    }

    [Fact]
    public void AReportedAliasTargetSurvivesLaterReferencesWithoutAnotherDiagnostic()
    {
        var f = new BindingFragments();
        var declaration = ParsedSyntax.Parse("type Broken = Missing;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias("Broken", "Probe", f.Types, null, declaration);
        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
        f.Register(alias);

        var resolution = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("Broken"), f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnUnreportedAliasErrorTypeRemainsUnfinished()
    {
        var f = new BindingFragments();
        var alias = new TypeAlias("Unfinished", "Probe", f.Types, null, BindingFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = ErrorType.Instance,
        };
        f.Register(alias);

        var resolution = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.TypeReference("Unfinished"), f.Scope);

        Assert.False(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static LocalVariable BindLocal(BindingFragments f, string site, string name)
    {
        _ = f.Local("source", f.Built.Type("Int32"));
        switch(site)
        {
            case "initialized":
            case "uninitialized":
                var declaration = ParsedSyntax.Statement(site == "initialized" ? $"{name} r = source;" : $"{name} r;");
                return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(declaration, f.Binding, f.Builder)).Local;

            case "for":
                var loop = ParsedSyntax.Statement($"for ({name} r = source;;) {{ }}");
                var boundFor = Assert.IsType<ForStatement>(StatementBinder.BindStatement(loop, f.Binding, f.Builder));
                return Assert.IsType<LocalDeclarationStatement>(boundFor.Initializer).Local;

            case "with":
                var with = ParsedSyntax.Statement($"with {name} r = source;");
                var boundWith = StatementBinder.BindWithDeclaration(ParsedSyntax.Block("{}"), with, [], f.Binding, f.Builder);
                return Assert.IsType<WithBlockStatement>(boundWith).Binding!;

            case "foreach":
                var each = ParsedSyntax.Statement($"foreach ({name} r in source) {{ }}");
                return Assert.IsType<ForEachStatement>(StatementBinder.BindStatement(each, f.Binding, f.Builder)).Variable;

            case "function":
                var local = Assert.IsType<LocalFunctionDeclarationStatementStatementNode>(ParsedSyntax.Statement($"Void F({name} r) {{ }}"));
                LocalFunctionBinder.Declare([local], f.Binding, f.Builder);
                var boundFunction = Assert.IsType<LocalFunctionStatement>(LocalFunctionBinder.BindBody(local.LocalFunction, f.Binding, f.Builder));
                return Assert.Single(boundFunction.Parameters);

            case "lambda":
                var lambda = ParsedSyntax.Parse($"({name} r) => source", MistParser.WithPositions.ParseLambdaExpression);
                var boundLambda = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(lambda, f.Binding, f.Builder));
                return Assert.Single(boundLambda.Parameters);

            default:
                throw new ArgumentOutOfRangeException(nameof(site));
        }
    }

    private static void ReportOverload(BindingFragments f, LocalVariable local)
    {
        var candidate = f.Function("Take", f.Built.Type("Void"), f.Built.Type("Int32"));
        var choice = new OverloadChoice<Method> { Selected = null, Unresolvable = [candidate] };
        OverloadFailure.Report(choice, [candidate], [new LocalReferenceExpression(BindingFragments.At<CompilationUnitNode>(), local)],
            "method 'Take'", BindingFragments.At<CompilationUnitNode>(), f.Diagnostics);
    }
}

[Trait("Tier", "1")]
public sealed class ParameterFailureBindingTests
{
    [Fact]
    public void AParameterCopiesOnlyTheRecordedTypeFailureIntoItsBodyLocal()
    {
        var failed = new Parameter("failed", ErrorType.Instance) { IsFailed = true };
        var unfinished = new Parameter("unfinished", ErrorType.Instance);

        Assert.True(BodyBinder.ParameterLocal(failed).IsFailed);
        Assert.False(BodyBinder.ParameterLocal(unfinished).IsFailed);
    }
}