using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class LocalBindingContractOriginBindingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryDeclarationsReportTheSecondTypedOrInferredName(bool typed)
    {
        var f = new BindingFragments();
        var block = ParsedSyntax.Parse(typed
            ? "{ var item = 1;\n  Int32\n  item = 1; }"
            : "{ var item = 1;\n  var\n  item = 1; }", MistParser.WithPositions.ParseBlock, "ordinary-locals.mist");
        var first = block.Statements[0];
        var second = block.Statements[1];

        _ = StatementBinder.BindStatement(first, f.Binding, f.Builder);
        _ = StatementBinder.BindStatement(second, f.Binding, f.Builder);

        AssertDuplicate(f, "ordinary-locals.mist", 3, 3);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ForHeaderNamesPermitBodyShadowingButBodyRepeatsStillRefuse(bool typed, bool repeatBody)
    {
        var f = new BindingFragments();
        var headerType = typed ? "Int32" : "var";
        var second = repeatBody ? "  var item = 1;\n" : "";
        var syntax = ParsedSyntax.Parse($"for ({headerType} item = 0;;) {{\n  var item = 1;\n{second}}}",
            MistParser.WithPositions.ParseStatement, "for-locals.mist");

        var bound = Assert.IsType<ForStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        var header = Assert.IsType<LocalDeclarationStatement>(bound.Initializer);
        var shadow = Assert.IsType<LocalDeclarationStatement>(bound.Body.Statements[0]);
        Assert.NotSame(header.Local, shadow.Local);
        Assert.Empty(f.Scope.Locals);
        if(repeatBody)
        {
            AssertDuplicate(f, "for-locals.mist", 3, 7);
        }
        else
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
    }

    [Fact]
    public void RepeatedMethodParameterReportsTheRetainedSecondParameterToken()
    {
        var f = new BindingFragments();
        var syntax = ParsedSyntax.Parse("Int32 item,\n  Int32 item", MistParser.WithPositions.ParseParameterList, "parameters.mist");
        var second = syntax.Parameters[0];
        var parameters = new ParameterBuilder(f.Builder.Resolver, f.Builder.Attributes, f.Diagnostics)
            .Resolve(syntax, f.Types);
        var method = new Method("Repeat", f.Built.Type("Void"), parameters, new MemberModifiers())
        {
            Scope = f.Scope,
            Body = new Block(new BlockNode { Statements = [] }),
        };

        BodyBinder.BindDelegate(method, f.Builder);

        Assert.Same(second, parameters[1].DeclarationNode);
        AssertDuplicate(f, "parameters.mist", 2, 9);
    }

    [Fact]
    public void AMethodLocalCollidingWithItsParameterReportsTheLocalToken()
    {
        var f = new BindingFragments();
        var parameterSyntax = ParsedSyntax.Parse("Int32 item", MistParser.WithPositions.ParseParameter, "method-local.mist");
        var parameter = new Parameter("item", f.Built.Type("Int32")) { DeclarationNode = parameterSyntax };
        var body = ParsedSyntax.Parse("{\n  var item = 1; }", MistParser.WithPositions.ParseBlock, "method-local.mist");
        var method = new Method("Collision", f.Built.Type("Void"), [parameter], new MemberModifiers())
        {
            Scope = f.Scope,
            Body = new Block(body),
        };

        BodyBinder.BindDelegate(method, f.Builder);

        AssertDuplicate(f, "method-local.mist", 2, 7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LambdaParameterCollisionsReportTheSecondToken(bool typed)
    {
        var f = new BindingFragments();
        var lambda = ParsedSyntax.Parse(typed ? "(Int32 item,\n  Int32 item) => item" : "(item,\n  item) => item",
            MistParser.WithPositions.ParseLambdaExpression, "lambda-parameters.mist");
        var type = f.Built.Type("Int32");

        using(f.Binding.PushTargetType(f.Built.Interner.GetOrCreateFunctionType([type, type], type)))
        {
            _ = LambdaBinder.Bind(lambda, f.Binding, f.Builder);
        }

        AssertDuplicate(f, "lambda-parameters.mist", 2, typed ? 9 : 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PatternBindingsReportTheirRepeatedNameToken(bool typed)
    {
        var f = new BindingFragments();
        _ = f.Local("item", f.Built.Type("Int32"));
        var pattern = ParsedSyntax.Parse(typed ? "Int32\n  item" : "var\n  item", MistParser.WithPositions.ParsePattern, "pattern.mist");

        _ = PatternBinder.Bind(pattern, f.Built.Type("Int32"), f.Binding, f.Builder);

        AssertDuplicate(f, "pattern.mist", 2, 3);
    }

    [Fact]
    public void NamedTuplePatternBindingsRetainTheirElementNameSites()
    {
        var f = new BindingFragments();
        var pattern = ParsedSyntax.Parse("(Int32 item,\n  Int32 item) whole", MistParser.WithPositions.ParsePattern, "tuple-pattern.mist");
        var type = f.Built.Type("Int32");

        _ = PatternBinder.Bind(pattern, f.Built.Interner.GetOrCreateTupleType([type, type]), f.Binding, f.Builder);

        AssertDuplicate(f, "tuple-pattern.mist", 2, 9);
    }

    private static void AssertDuplicate(BindingFragments f, string path, int line, int column)
    {
        var duplicate = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0367", duplicate.Number.Value);
        Assert.Equal(path, duplicate.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(line, column), new LinePosition(line, column + 4)), duplicate.Position());
    }
}