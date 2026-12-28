using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;
using MistLexer = Mist.Lexing.MistLexer;
using MistParser = Mist.Parsing.MistParser;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests;

public sealed class ClosingQualifierParseTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("IA", "1", "Size")]
    [InlineData("IG", "int", "Name")]
    [InlineData("IG", "List<string>", "Name")]
    [InlineData("IPair", "int, string", "Name")]
    [InlineData("ISized", "", "Size")]
    [InlineData("IPick", "", "Pick")]
    [InlineData("IWork", "", "Run")]
    [InlineData(null, "", "Size")]
    public void MethodProjectionPutsTheClosingBeforeTheMemberName(string? owner, string arguments, string name)
    {
        var method = new MethodDeclarationNode
        {
            ReturnType = BindingFragments.TypeName("int"),
            Name = BindingFragments.Token(name),
            Closing = Closing(owner, arguments),
            Body = new CallableNoBodyCallableBodyNode(),
        };

        var tree = MistPropertyGenerator.MakeClassWithMembers("Probe", [new MethodMemberMemberDeclarationNode { Method = method }]);
        Assert.Contains($"int {QualifiedName(owner, arguments, name)}();", MistPrettyPrinter.Print(tree), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "IP", "", "Count")]
    [InlineData(false, "IP", "int", "Label")]
    [InlineData(true, "IP", "2", "Count")]
    [InlineData(false, null, "", "Count")]
    [InlineData(true, null, "", "Count")]
    public void PropertyProjectionUsesTheClosingForEitherBodyForm(bool expressionBody, string? owner, string arguments, string name)
    {
        var type = BindingFragments.TypeName("int");
        var token = BindingFragments.Token(name);
        var closing = Closing(owner, arguments);
        PropertyDeclarationNode property = expressionBody
            ? new ExpressionBodiedPropertyPropertyDeclarationNode
            {
                Type = type,
                Name = token,
                Closing = closing,
                Body = MistAstGenerator.MakeIdentifierExpr("number"),
            }
            : new BlockPropertyPropertyDeclarationNode
            {
                Type = type,
                Name = token,
                Closing = closing,
                Accessors = [new AutoGetAccessorAccessorDeclarationNode()],
            };

        var tree = MistPropertyGenerator.MakeClassWithMembers("Probe", [new PropertyMemberMemberDeclarationNode { Property = property }]);
        var body = expressionBody ? "=> number;" : "{ get; }";
        Assert.Contains($"int {QualifiedName(owner, arguments, name)} {body}", MistPrettyPrinter.Print(tree), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "4")]
    public void SourceToMethodAstDistinguishesQualifiersFromTypeAndMethodArguments()
    {
        AssertSourceMembers(
            ("int IA<1>.Size() { return 17; }", "IA", "Size", true),
            ("string IG<int>.Name() { return \"int\"; }", "IG", "Name", true),
            ("string IG<List<string>>.Name() { return \"\"; }", "IG", "Name", true),
            ("string IPair<int, string>.Name() { return \"\"; }", "IPair", "Name", true),
            ("int ISized.Size() { return 3; }", "ISized", "Size", false),
            ("T IPick.Pick<T>(T value) { return value; }", "IPick", "Pick", false),
            ("async Task<int> IWork.Run() { return 1; }", "IWork", "Run", false));
    }

    [Fact]
    [Trait("Tier", "4")]
    public void SourceToPropertyAstDistinguishesTheClosingFromThePropertyType()
    {
        AssertSourceMembers(
            ("int IP.Count { get; set; }", "IP", "Count", false),
            ("string IP<int>.Label { get { return label; } set { label = value; } }", "IP", "Label", true),
            ("int IP<2>.Count => 3;", "IP", "Count", true));
    }

    [Fact]
    [Trait("Tier", "4")]
    public void SourceToUnqualifiedMemberAstKeepsOrdinaryGenericAndDottedReturnTypes()
    {
        AssertSourceMembers(
            ("public int Size() { return 17; }", null, "Size", false),
            ("public List<int> Size() { return []; }", null, "Size", false),
            ("public int Count { get; set; }", null, "Count", false),
            ("public int Count => 3;", null, "Count", false),
            ("public System.Int32 Size() { return 17; }", null, "Size", false));
    }

    [Fact]
    [Trait("Tier", "4")]
    public void QualifiedMemberSyntaxSurvivesThePrintToParserBoundary()
    {
        var first = Parse("""
            public class Probe : IA<1>
            {
                int IA<1>.Size() { return 17; }
                string IG<List<string>>.Name() { return ""; }
                T IPick.Pick<T>(T value) { return value; }
                int IP.Count { get; set; }
                int IP<2>.Count => 3;
            }
            """);
        var second = Parse(MistPrettyPrinter.Print(first));

        Assert.Equal(Shape(first), Shape(second));
        Assert.Equal(Members(first), Members(second));
    }

    private static void AssertSourceMembers(params (string Source, string? Owner, string Name, bool HasArguments)[] cases)
    {
        var root = Parse($"public class Probe {{ {string.Join(" ", cases.Select(item => item.Source))} }}");

        Assert.Equal(cases.Select(item => (item.Owner, item.Name, item.HasArguments)), Members(root));
    }

    private static SyntaxNode Parse(string source)
    {
        var text = new SourceText("probe.mist", source);
        var diagnostics = new DiagnosticBag();
        var root = new MistParser().Parse(new MistLexer().Lex(text, diagnostics), diagnostics).Root;

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.NotNull(root);
        return root;
    }

    private static IEnumerable<(string? Owner, string Name, bool HasArguments)> Members(SyntaxNode root)
    {
        foreach(var node in Descendants(root))
        {
            var (name, closing) = node switch
            {
                MethodDeclarationNode method => (method.Name.Lexeme, method.Closing),
                BlockPropertyPropertyDeclarationNode property => (property.Name.Lexeme, property.Closing),
                ExpressionBodiedPropertyPropertyDeclarationNode property => (property.Name.Lexeme, property.Closing),
                _ => (null, null),
            };
            if(name is not null)
            {
                yield return (closing?.AbstractName.Lexeme, name, closing?.AbstractTypeArgs is not null);
            }
        }
    }

    private static string Shape(SyntaxNode node)
    {
        return $"{node.GetType().Name}({string.Join(",", node.Children().OfType<SyntaxNode>().Select(Shape))})";
    }

    private static ClosingQualifierNode? Closing(string? owner, string arguments)
    {
        if(owner is null)
        {
            return null;
        }

        var typeArgs = arguments switch
        {
            "" => null,
            "1" or "2" => new TypeArgumentListNode
            {
                TypeArgument = new IntegerLiteralTypeArgumentTypeArgumentNode { Literal = BindingFragments.Token(arguments) },
            },
            "List<string>" => new TypeArgumentListNode
            {
                TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode
                {
                    Type = new TypeReferenceNode
                    {
                        First = new NamedSingleTypeRefSingleTypeRefNode
                        {
                            Name = BindingFragments.Name("List"),
                            TypeArgs = BindingFragments.TypeArguments("string"),
                        },
                    },
                },
            },
            "int, string" => BindingFragments.TypeArguments("int", "string"),
            _ => BindingFragments.TypeArguments(arguments),
        };
        return new ClosingQualifierNode { AbstractName = BindingFragments.Token(owner), AbstractTypeArgs = typeArgs };
    }

    private static string QualifiedName(string? owner, string arguments, string name)
    {
        return owner is null ? name : arguments.Length == 0 ? $"{owner}.{name}" : $"{owner}<{arguments}>.{name}";
    }

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        yield return node;

        foreach(var child in node.Children().OfType<SyntaxNode>())
        {
            foreach(var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }
}