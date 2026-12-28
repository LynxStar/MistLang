using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

public class AbstractDefaultMethodParsingTests
{
    private static readonly ILexer Lexer = new Mist.Lexing.MistLexer();
    private static readonly IParser Parser = new Mist.Parsing.MistParser();

    private static (CompilationUnitNode? Cu, ImmutableArray<Diagnostic> Diagnostics) Parse(string source)
    {
        var sourceText = new Mist.Common.Source.SourceText("test.mist", source);
        var bag = new DiagnosticBag();
        var tokens = Lexer.Lex(sourceText, bag);
        var result = Parser.Parse(tokens, bag);
        return (result.Root as CompilationUnitNode, bag.ToImmutableArray());
    }

    private static TypeBodyDeclarationNode ParseAbstract(string source)
    {
        var (cu, diagnostics) = Parse(source);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0,
            $"Unexpected parse errors:\n  {string.Join("\n  ", errors.Select(e => e.Message))}");
        Assert.NotNull(cu);
        var types = cu!.GetTypes();
        Assert.NotEmpty(types);
        var bodyType = Assert.IsType<BodyTypeTypeDeclarationNode>(types[0]);
        _ = Assert.IsType<AbstractKeywordTypeKeywordNode>(bodyType.TypeBody.Keyword);
        return bodyType.TypeBody;
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Slot classification (no body) — Requirement 13.2
    // ═══════════════════════════════════════════════════════════════════════

    [Trait("Tier", "4")]
    [Fact]
    public void MethodWithoutBody_IsClassifiedAsSlot()
    {
        var typeBody = ParseAbstract("abstract IGreeting { string Name(); }");

        var member = Assert.Single(typeBody.Members);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(member);
        _ = Assert.IsType<CallableNoBodyCallableBodyNode>(methodMember.Method.Body);
        Assert.Equal("Name", methodMember.Method.Name.Lexeme);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void SlotWithParameters_IsClassifiedAsSlot()
    {
        var typeBody = ParseAbstract("abstract ICalc { int Add(int a, int b); }");

        var member = Assert.Single(typeBody.Members);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(member);
        _ = Assert.IsType<CallableNoBodyCallableBodyNode>(methodMember.Method.Body);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Default classification (braced body) — Requirements 13.1, 13.4
    // ═══════════════════════════════════════════════════════════════════════

    [Trait("Tier", "4")]
    [Fact]
    public void MethodWithBody_IsClassifiedAsDefault()
    {
        var typeBody = ParseAbstract(
            "abstract IGreeting { string Greet() { return \"hi\"; } }");

        var member = Assert.Single(typeBody.Members);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(member);
        Assert.Equal("Greet", methodMember.Method.Name.Lexeme);
        _ = Assert.IsType<CallableBlockBodyCallableBodyNode>(methodMember.Method.Body);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void DefaultMethodWithEmptyBody_IsClassifiedAsDefault()
    {
        var typeBody = ParseAbstract("abstract IFoo { void Noop() { } }");

        var member = Assert.Single(typeBody.Members);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(member);
        _ = Assert.IsType<CallableBlockBodyCallableBodyNode>(methodMember.Method.Body);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Mixed slots and defaults in any order — Requirement 13.5
    // ═══════════════════════════════════════════════════════════════════════

    [Trait("Tier", "4")]
    [Fact]
    public void SlotsAndDefaults_MixedInAnyOrder_ClassifiedIndividually()
    {
        var source = """
            abstract IMixed
            {
                string Name();
                string Greet() { return "hi"; }
                int Count();
                bool IsReady() { return true; }
            }
            """;

        var typeBody = ParseAbstract(source);

        Assert.Equal(4, typeBody.Members.Length);

        var member0 = Assert.IsType<MethodMemberMemberDeclarationNode>(typeBody.Members[0]);
        _ = Assert.IsType<CallableNoBodyCallableBodyNode>(member0.Method.Body);

        var member1 = Assert.IsType<MethodMemberMemberDeclarationNode>(typeBody.Members[1]);
        _ = Assert.IsType<CallableBlockBodyCallableBodyNode>(member1.Method.Body);

        var member2 = Assert.IsType<MethodMemberMemberDeclarationNode>(typeBody.Members[2]);
        _ = Assert.IsType<CallableNoBodyCallableBodyNode>(member2.Method.Body);

        var member3 = Assert.IsType<MethodMemberMemberDeclarationNode>(typeBody.Members[3]);
        _ = Assert.IsType<CallableBlockBodyCallableBodyNode>(member3.Method.Body);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void PropertySlotAlongsideDefaultMethod_BothParse()
    {
        var source = """
            abstract IHasProp
            {
                int Value { get; set; }
                string Describe() { return "x"; }
            }
            """;

        var typeBody = ParseAbstract(source);

        Assert.Equal(2, typeBody.Members.Length);
        _ = Assert.IsType<PropertyMemberMemberDeclarationNode>(typeBody.Members[0]);

        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeBody.Members[1]);
        _ = Assert.IsType<CallableBlockBodyCallableBodyNode>(methodMember.Method.Body);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void DefaultMethodBodyContainingLambda_DoesNotTriggerPropertyError()
    {
        // A lambda's `=>` lives inside the method body (deeper brace depth) and must
        // not be mistaken for an expression-bodied property at the member level.
        var source = """
            abstract IFoo
            {
                int Compute() { var f = (x) => x + 1; return f(2); }
            }
            """;

        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics,
            d => d.Number.Value == "MIST0127");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    // ═══════════════════════════════════════════════════════════════════════
    // Property-with-body diagnostic — Requirement 13.3
    // ═══════════════════════════════════════════════════════════════════════

    [Trait("Tier", "4")]
    [Fact]
    public void PropertyWithBlockAccessorBody_EmitsDiagnostic()
    {
        var source = "abstract IFoo { int Value { get { return 1; } } }";

        var (_, diagnostics) = Parse(source);

        var diag = Assert.Single(diagnostics,
            d => d.Number.Value == "MIST0127");
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Equal(
            "Property slots cannot have default implementations. Only methods can have defaults.",
            diag.Message);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void PropertyWithExpressionAccessorBody_EmitsDiagnostic()
    {
        var source = "abstract IFoo { int Value { get => 1; } }";

        var (_, diagnostics) = Parse(source);

        Assert.Contains(diagnostics, d => d.Number.Value == "MIST0127");
    }

    [Trait("Tier", "4")]
    [Fact]
    public void ExpressionBodiedProperty_EmitsDiagnostic()
    {
        var source = "abstract IFoo { int Value => 1; }";

        var (_, diagnostics) = Parse(source);

        Assert.Contains(diagnostics, d => d.Number.Value == "MIST0127");
    }

    [Trait("Tier", "4")]
    [Fact]
    public void ValidPropertySlot_DoesNotEmitDiagnostic()
    {
        var source = "abstract IFoo { int Value { get; set; } }";

        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics,
            d => d.Number.Value == "MIST0127");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Trait("Tier", "4")]
    [Fact]
    public void NestedClassPropertyWithBody_InsideAbstract_IsNotFlagged()
    {
        // A property with a body is legitimate on a nested class — only DIRECT
        // members of the abstract body are subject to the no-default rule.
        var source = """
            abstract IFoo
            {
                string Name();
                class Helper
                {
                    int X { get { return 1; } }
                }
            }
            """;

        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics,
            d => d.Number.Value == "MIST0127");
    }

    [Trait("Tier", "4")]
    [Fact]
    public void NestedAbstractPropertyWithBody_IsFlagged()
    {
        var source = """
            abstract IOuter
            {
                abstract IInner
                {
                    int Value { get => 1; }
                }
            }
            """;

        var (_, diagnostics) = Parse(source);

        Assert.Contains(diagnostics, d => d.Number.Value == "MIST0127");
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("abstract Shape { (int, int) Pair { get { return (1, 2); } } }")]
    [InlineData("abstract Shape { (int, int) Pair { get => (1, 2); } }")]
    [InlineData("abstract Shape { (int, int) Pair => (1, 2); }")]
    [InlineData("abstract Shape { public (int x, (int, int) y) Pair { get => (1, (2, 3)); } }")]
    [InlineData("abstract Shape { (int | string) Value { get { return 1; } } }")]
    [InlineData("abstract Shape { (int, int)[] Pairs { get { return [(1, 2)]; } } }")]
    [InlineData("abstract Shape { List<(int, int)> Pairs { get { return new List<(int, int)>(); } } }")]
    public void ParenthesizedTypePropertyWithBody_EmitsDiagnostic(string source)
    {
        var (_, diagnostics) = Parse(source);

        _ = Assert.Single(diagnostics, d => d.Number.Value == "MIST0127");
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("abstract Shape { (int, int) Pair { get; } }")]
    [InlineData("abstract Shape { (int, int) Pair(); }")]
    [InlineData("abstract Shape { (int, int) Pair() { return (1, 2); } }")]
    [InlineData("abstract Shape { (T, T) Twice<T>(T value) { return (value, value); } }")]
    [InlineData("abstract Shape { int Sum((int, int) pair) { return pair.Item1; } }")]
    [InlineData("abstract Shape { (int, int) Pair { get; } class Helper { (int, int) Pair { get { return (1, 2); } } } }")]
    public void ParenthesizedTypeSlotOrMethod_DoesNotEmitDiagnostic(string source)
    {
        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics, d => d.Number.Value == "MIST0127");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("abstract Shape { [Foo(1)] int P { get { return 1; } } }")]
    [InlineData("abstract Shape { [Foo(1)] int P { get => 1; } }")]
    [InlineData("abstract Shape { [Foo(1)] int P => 1; }")]
    [InlineData("abstract Shape { [Foo<int>(1)] int P { get { return 1; } } }")]
    [InlineData("abstract Shape { [Foo([1, 2])] int P { get { return 1; } } }")]
    [InlineData("abstract Shape { [Foo] [Bar(1), Baz(Size = 2)] public (int, int) P { get { return (1, 2); } } }")]
    [InlineData("abstract Shape { int Q { get; } [Foo(1)] int P { get { return 1; } } }")]
    [InlineData("abstract Shape { int M(); [Foo(1)] int P { get { return 1; } } }")]
    public void PropertyWithBodyAfterAttributeArguments_EmitsDiagnostic(string source)
    {
        var (_, diagnostics) = Parse(source);

        _ = Assert.Single(diagnostics, d => d.Number.Value == "MIST0127");
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("abstract Shape { [Foo(1)] int P { get; } }")]
    [InlineData("abstract Shape { [Foo(1)] int[] P { get; } }")]
    [InlineData("abstract Shape { [Foo(1)] int M() { var f = (x) => x + 1; return f(2); } }")]
    [InlineData("abstract Shape { [Foo(1)] (int, int) M() { return (1, 2); } }")]
    [InlineData("abstract Shape { [Foo(1)] class Helper { int X { get { return 1; } } } }")]
    public void OtherMemberAfterAttributeArguments_DoesNotEmitDiagnostic(string source)
    {
        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics, d => d.Number.Value == "MIST0127");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [Trait("Tier", "3")]
    [InlineData("abstract Shape { Shape operator +(Shape a, Shape b) { return a; } }")]
    [InlineData("abstract Shape { implicit operator (int, int)(Shape s) { return (1, 2); } }")]
    public void OperatorWithBody_InsideAbstract_IsNotFlagged(string source)
    {
        var (_, diagnostics) = Parse(source);

        Assert.DoesNotContain(diagnostics, d => d.Number.Value == "MIST0127");
    }
}