using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ClosedCarrierPatternTests
{
    private readonly HandBuiltModel built = new();
    private readonly TypeParameter item = new("T", 0, new Scope(null), declaringType: null);
    private readonly SyntaxNode node = HandBuiltModel.Node();

    public ClosedCarrierPatternTests()
    {
        BodyEmitter.ResetTemporaries();
    }

    [Theory]
    [InlineData("void", "held.AsVoidOrNull is Void")]
    [InlineData("not void", "(held is var __e1 && !((__e1.AsVoidOrNull is Void)))")]
    [InlineData("T", "(held is var __e1 && (__e1.IsInt32 || __e1.IsString))")]
    [InlineData("{ }", "(held is var __e1 && (__e1.IsInt32 || __e1.IsString))")]
    [InlineData("int", "held.AsInt32OrNull is int")]
    [InlineData("bool", "(held is var __e1 && (__e1.Payload is bool))")]
    [InlineData("3", "(held is var __e1 && ((object)__e1.Payload is 3))")]
    public void ATestOfAnOptionalThatFlattensIntoAUnion_AsksItsEntriesOrTheHeldObject(string pattern, string expected)
    {
        var optional = Union(item, built.Type("Void"));
        _ = Union(built.Type("Int32"), built.Type("String"), built.Type("Void"));

        Assert.Equal(expected, Rendered(optional, Union(built.Type("Int32"), built.Type("String")), Written(pattern)));
    }

    [Theory]
    [InlineData("String", "Int32", "(held is var __e1 && ((object)__e1 is string))")]
    [InlineData("Int64", "Int32", "(held is var __e1 && ((object)__e1 is long))")]
    [InlineData("Int32", "Byte", "(held is var __e1 && ((object)__e1 is int))")]
    [InlineData("Int32", "Int32", "held is int")]
    public void ATestOfAnOptionalForATypeTheClosedArgumentCannotBe_WidensWhatThePatternMeets(string tested, string argument, string expected)
    {
        Assert.Equal(expected, Rendered(Union(item, built.Type("Void")), built.Type(argument), Test(built.Type(tested))));
    }

    [Fact]
    public void ATestOfAnOptionalForATupleOfOtherElements_WidensWhatThePatternMeets()
    {
        var argument = new TupleType([built.Type("Int32"), built.Type("String")]);
        var tested = new TupleType([built.Type("Int64"), built.Type("String")]);

        Assert.Equal("held is (object and System.ValueTuple<long, string>)", Rendered(Union(item, built.Type("Void")), argument, Test(tested)));
    }

    private Pattern Written(string pattern)
    {
        return pattern switch
        {
            "void" => new TypeTestPattern(node, built.Type("Void"), binding: null) { TestsAbsence = true },
            "not void" => new NegatedPattern(node, item, Written("void")),
            "T" => Test(item),
            "{ }" => new PropertyPattern(node, item, []),
            "3" => new ComparisonPattern(node, item, ComparisonKind.Equal, HandBuiltModel.Literal(built.Type("Int32"), 3L)),
            "int" => Test(built.Type("Int32")),
            _ => Test(built.Type("Boolean")),
        };
    }

    private TypeTestPattern Test(IMistType tested)
    {
        return new TypeTestPattern(node, tested, binding: null);
    }

    private string Rendered(IMistType held, IMistType argument, Pattern pattern)
    {
        var diagnostics = new DiagnosticBag();
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));
        var test = new IsPatternExpression(node, new LocalReferenceExpression(node, new LocalVariable("held", held)), pattern, built.Type("Boolean"));
        var rendered = BodyEmitter.Render(test, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return rendered;
    }

    private UnionType Union(params IMistType[] constituents)
    {
        return (UnionType)built.Interner.GetOrCreateUnionType([.. constituents]);
    }
}