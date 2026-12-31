using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DeconstructionRecoveryBindingTests
{
    [Theory]
    [InlineData(false, "missing", "MIST0296")]
    [InlineData(true, "missing", "MIST0296")]
    [InlineData(false, "reported-local", null)]
    [InlineData(true, "reported-local", null)]
    public void AReportedSourceFailureKeepsEveryNameWithoutClaimingSuccess(bool typed, string source, string? diagnosticId)
    {
        var f = new BindingFragments();
        if(source == "reported-local")
        {
            _ = f.Local(source, ErrorType.Instance, failed: true);
        }

        _ = Assert.IsType<UnsupportedStatement>(Bind(f, Declaration(typed, source)));
        ReadAndCall(f, "first", failed: true);
        ReadAndCall(f, "second", failed: true);

        string[] expected = diagnosticId is null ? [] : [diagnosticId];
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
        Assert.Equal(typed ? "Int32" : "<error>", f.Scope.Locals["first"].Type.Name);
        if(diagnosticId is not null)
        {
            Assert.Equal(typed ? 32 : 23, Assert.Single(f.Diagnostics.ToImmutableArray()).Position().Start.Column);
        }
    }

    [Theory]
    [InlineData(false, "arity", "MIST0365")]
    [InlineData(true, "arity", "MIST0365")]
    [InlineData(false, "non-tuple", "MIST0366")]
    [InlineData(true, "non-tuple", "MIST0366")]
    [InlineData(false, "unfinished", "MIST0366")]
    [InlineData(true, "unfinished", "MIST0366")]
    public void AShapeRefusalReportsOnceAtTheDeclarationAndKeepsRecoveryNames(bool typed, string source, string diagnosticId)
    {
        var f = new BindingFragments();
        var intType = f.Built.Type("Int32");
        _ = f.Local("source", source switch
        {
            "arity" => f.Built.Interner.GetOrCreateTupleType([intType, intType, intType]),
            "unfinished" => ErrorType.Instance,
            _ => intType,
        });

        _ = Assert.IsType<UnsupportedStatement>(Bind(f, Declaration(typed, "source")));
        ReadAndCall(f, "first", failed: true);
        ReadAndCall(f, "second", failed: true);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("fragment.mist", diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 1), new LinePosition(1, typed ? 39 : 30)), diagnostic.Position());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AValidTupleKeepsItsPositionalTypesAndDoesNotRefuseCalls(bool typed)
    {
        var f = new BindingFragments();
        _ = f.Local("source", f.Built.Interner.GetOrCreateTupleType([f.Built.Type("Int32"), f.Built.Type("String")]));

        var statement = Assert.IsType<TupleDeconstructionStatement>(Bind(f, Declaration(typed, "source")));
        Assert.Equal(["Int32", "String"], statement.Targets.Select(target => target.Type.Name));
        ReadAndCall(f, "first", failed: false);
        ReadAndCall(f, "second", failed: false);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARepeatedRecoveryNameStillReportsTheGenuineDuplicateOnce(bool typed)
    {
        var f = new BindingFragments();
        _ = f.Local("source", ErrorType.Instance, failed: true);

        _ = Assert.IsType<UnsupportedStatement>(Bind(f, Declaration(typed, "source", "same", "same")));
        ReadAndCall(f, "same", failed: true);

        Assert.Equal("MIST0367", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        _ = Assert.Single(f.Scope.Locals, pair => pair.Key == "same");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void ATupleElementCarriesPositiveFailureButAnUnfinishedElementRemainsReportable(bool typed, bool reported)
    {
        var f = new BindingFragments();
        _ = f.Local("bad", ErrorType.Instance, failed: reported);
        _ = f.Local("good", f.Built.Type("String"));
        var syntax = Declaration(typed, "(bad, good)");

        _ = Assert.IsType<TupleDeconstructionStatement>(Bind(f, syntax));
        ReadAndCall(f, "first", failed: reported);
        ReadAndCall(f, "second", failed: false);

        string[] expected = reported || typed ? [] : ["MIST0390"];
        Assert.Equal(expected, f.Diagnostics.ToImmutableArray().Select(d => d.Number.Value));
    }

    [Fact]
    public void AReportedDeclaredTargetTypeFailureIsCarriedByThatTargetOnly()
    {
        var f = new BindingFragments();
        _ = f.Local("source", f.Built.Interner.GetOrCreateTupleType([f.Built.Type("Int32"), f.Built.Type("String")]));
        var syntax = ParsedSyntax.Statement("(MissingType first, String second) = source;");

        _ = Assert.IsType<UnsupportedStatement>(Bind(f, syntax));
        ReadAndCall(f, "first", failed: true);
        ReadAndCall(f, "second", failed: false);

        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OnlyTheLambdaInTheFailedDeclarationSlotLosesItsInferenceDiagnostic(bool failedSecond, bool siblingLambda)
    {
        var f = new BindingFragments();
        var first = failedSecond ? "Int32" : "MissingType";
        var second = failedSecond ? "MissingType" : "String";
        const string failed = "affected => affected";
        var sibling = siblingLambda ? "independent => independent" : "good";
        _ = f.Local("good", f.Built.Type(failedSecond ? "Int32" : "String"));
        var elements = failedSecond ? $"{sibling}, {failed}" : $"{failed}, {sibling}";
        var syntax = ParsedSyntax.Statement($"({first} first, {second} second) = ({elements});");

        _ = Assert.IsType<UnsupportedStatement>(Bind(f, syntax));

        var diagnostics = f.Diagnostics.ToImmutableArray();
        string[] expected = siblingLambda ? ["MIST0298", "MIST0360"] : ["MIST0298"];
        Assert.Equal(expected, diagnostics.Select(d => d.Number.Value));
        if(siblingLambda)
        {
            Assert.Equal(new NameValue("independent"), Assert.Single(diagnostics[1].Arguments));
        }

        Assert.Null(f.Binding.TupleTargetElements);
    }

    private static void ReadAndCall(BindingFragments f, string name, bool failed)
    {
        var read = Assert.IsType<LocalReferenceExpression>(f.BindPostfix(name, f.Binding));
        Assert.Equal(failed, PriorFailure.Of(read));
        if(!f.Scope.Locals.ContainsKey("printer"))
        {
            var printer = HandBuiltModel.Class("Printer");
            _ = BindingFragments.Member(printer, "Print", f.Built.Type("Void"), f.Built.Type("Int32"));
            _ = BindingFragments.Member(printer, "Print", f.Built.Type("Void"), f.Built.Type("String"));
            _ = f.Local("printer", printer);
        }

        _ = f.BindPostfix($"printer.Print({name})", f.Binding);
    }

    private static Statement Bind(BindingFragments f, StatementNode syntax)
    {
        return StatementBinder.BindStatement(syntax, f.Binding, f.Builder);
    }
    private static StatementNode Declaration(bool typed, string source, string first = "first", string second = "second")
    {
        var prefix = typed ? $"(Int32 {first}, String {second})" : $"var ({first}, {second})";
        if(source != "reported-local")
        {
            return ParsedSyntax.Statement($"{prefix} = {source};");
        }

        var statement = Assert.IsType<VariableDeclarationStatementStatementNode>(ParsedSyntax.Statement($"{prefix} = placeholder;"));
        var initializer = BindingFragments.Expression(BindingFragments.Identifier(source));
        if(statement.VariableDeclaration is TypedTupleDeconstructionVariableDeclarationStatementNode declaration)
        {
            declaration.Initializer = initializer;
        }
        else
        {
            ((VarTupleDeconstructionVariableDeclarationStatementNode)statement.VariableDeclaration).Initializer = initializer;
        }

        return statement;
    }
}