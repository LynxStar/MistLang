using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualExpressionIndexContractTests
{
    [Fact]
    public void ARefusedElementAccessOwnsItsDiagnosticAndRetainsBothInputs()
    {
        var f = new BindingFragments();
        var receiver = HandBuiltModel.Literal(f.Built.Type("Int32"), 5L);
        var node = Index();

        var bound = Assert.IsType<ErrorExpression>(IndexBinder.Bind(node, receiver, f.Binding, f.Builder));

        Assert.True(bound.IsReported);
        Assert.Same(receiver, bound.Children[0]);
        _ = Assert.IsType<LiteralExpression>(bound.Children[1]);
        Assert.True(PriorFailure.Of(bound));
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0354", diagnostic.Number.Value);
        Assert.Contains("'int'", diagnostic.Message);
        Assert.Equal("hand-built.mist", diagnostic.Location.Path);
        Assert.Equal(new LinePositionSpan(new LinePosition(1, 46), new LinePosition(1, 47)), diagnostic.Position());
    }

    [Fact]
    public void ARefusedElementAccessDoesNotAddADerivedCallRefusal()
    {
        var f = new BindingFragments();
        var printer = HandBuiltModel.Class("Printer");
        _ = BindingFragments.Member(printer, "Take", f.Built.Type("Void"), f.Built.Type("Int32"));
        _ = BindingFragments.Member(printer, "Take", f.Built.Type("Void"), f.Built.Type("String"));
        _ = f.Local("printer", printer);
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Take");
        call.Arguments = BindingFragments.Arguments(BindingFragments.Expression(Integer("5"), Index()));

        var bound = Assert.IsType<ErrorExpression>(f.Bind(BindingFragments.Identifier("printer"), call));

        Assert.True(bound.IsReported);
        Assert.Equal("MIST0354", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        Assert.Contains(bound.Children, child => child is ErrorExpression { Children.Count: 2 });
    }

    [Theory]
    [InlineData("receiver")]
    [InlineData("index")]
    public void APositivelyFailedInputKeepsItsOwnerAndBothChildren(string failed)
    {
        var f = new BindingFragments();
        var receiver = failed == "receiver"
            ? (Expression)new ErrorExpression(HandBuiltModel.Node())
            : HandBuiltModel.Literal(f.Built.Type("Int32"), 5L);
        _ = f.Local("broken", ErrorType.Instance, failed: true);
        var node = Index(failed == "index" ? BindingFragments.Expression(BindingFragments.Identifier("broken")) : null);

        var bound = Assert.IsType<ErrorExpression>(IndexBinder.Bind(node, receiver, f.Binding, f.Builder));

        Assert.Same(receiver, bound.Children[0]);
        Assert.Equal(2, bound.Children.Count);
        Assert.True(PriorFailure.Of(bound));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnUnfinishedReceiverStillNeedsTheExistingCallFallback()
    {
        var f = new BindingFragments();
        var receiver = new UnresolvedExpression(HandBuiltModel.Node());

        var bound = Assert.IsType<IndexExpression>(IndexBinder.Bind(Index(), receiver, f.Binding, f.Builder));

        _ = Assert.IsType<ErrorType>(bound.Type);
        Assert.False(PriorFailure.Of(bound));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var first = f.Function("Take", f.Built.Type("Void"), f.Built.Type("Int32"));
        var second = f.Function("Take", f.Built.Type("Void"), f.Built.Type("String"));
        var choice = OverloadResolution.Select(new[] { first, second }, [bound], null, null, f.Built.Interner);
        _ = OverloadFailure.Retain(choice, new[] { first, second }, [bound], "method 'Take'", HandBuiltModel.Node(), f.Diagnostics);
        Assert.Equal("MIST0390", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("lambda", false)]
    [InlineData("lambda", true)]
    [InlineData("parenthesized lambda", false)]
    [InlineData("empty array", false)]
    [InlineData("empty array", true)]
    [InlineData("new", false)]
    [InlineData("new", true)]
    public void AnIndexThatNeedsATargetSelectsTheOneIndexerItFits(string form, bool targeted)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var function = f.Built.Interner.GetOrCreateFunctionType([integer], integer);
        var array = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [integer, f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        var key = HandBuiltModel.Class("Key");
        key.ConstructorsList.Add(new Constructor("Key", key, [], DeclarationFragments.Public) { DeclaringType = key });
        var (wanted, other) = form switch
        {
            "empty array" => ((IMistType)array, (IMistType)text),
            "new" => (key, function),
            _ => (function, text),
        };
        var widget = HandBuiltModel.Class("Widget");
        var taking = new Indexer(integer, [new Parameter("wanted", wanted)], DeclarationFragments.Public) { DeclaringType = widget };
        widget.IndexersList.Add(new Indexer(text, [new Parameter("other", other)], DeclarationFragments.Public) { DeclaringType = widget });
        widget.IndexersList.Add(taking);
        var lambda = new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("x"))) };
        var written = form switch
        {
            "lambda" => lambda,
            "parenthesized lambda" => BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = lambda }),
            "empty array" => BindingFragments.Expression(BindingFragments.At<ArrayLiteralExpressionPrimaryNode>()),
            _ => BindingFragments.Expression(BindingFragments.At<TargetTypedNewExpressionNoArgsPrimaryNode>()),
        };

        Expression bound;
        using(f.Binding.PushTargetType(targeted ? integer : null))
        {
            bound = IndexBinder.Bind(Index(written), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var index = Assert.IsType<IndexExpression>(bound);
        Assert.Same(taking, index.Indexer);
        Assert.Same(integer, index.Type);
        Assert.Same(wanted, index.ParameterType);
    }

    [Fact]
    public void AConstructionSelectsNoIndexerWhoseKeyHasNoKnownConstructorForItsArguments()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var key = HandBuiltModel.Class("Key");
        key.Assembly = MistAssembly.Ambient;
        var widget = HandBuiltModel.Class("Widget");
        widget.IndexersList.Add(new Indexer(text, [new Parameter("key", key)], DeclarationFragments.Public) { DeclaringType = widget });
        widget.IndexersList.Add(new Indexer(text, [new Parameter("other", HandBuiltModel.Class("Other"))], DeclarationFragments.Public) { DeclaringType = widget });
        var written = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>();
        written.Arguments = BindingFragments.Arguments(BindingFragments.Expression(Integer("5")));

        var bound = IndexBinder.Bind(Index(BindingFragments.Expression(written)), HandBuiltModel.Literal(widget), f.Binding, f.Builder);

        _ = Assert.IsType<ErrorExpression>(bound);
        Assert.Equal("MIST0378", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("array")]
    [InlineData("string")]
    [InlineData("user")]
    public void SupportedElementContractsKeepTheirSelectionAndConversion(string shape)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var receiverType = shape == "string" ? f.Built.Type("String") : HandBuiltModel.Class("Widget");
        var indexer = new Indexer(integer, [new Parameter("position", integer)], DeclarationFragments.Public with { IsIntrinsic = shape == "string" })
        { DeclaringType = receiverType };
        receiverType.IndexersList.Add(indexer);
        var receiver = shape == "array"
            ? HandBuiltModel.Literal(f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [integer, new UnknownValueType(integer)]))
            : HandBuiltModel.Literal(receiverType);
        _ = f.Local("position", f.Built.Type("Int16"));

        var bound = Assert.IsType<IndexExpression>(IndexBinder.Bind(
            Index(BindingFragments.Expression(BindingFragments.Identifier("position"))), receiver, f.Binding, f.Builder));

        Assert.Same(integer, bound.Type);
        Assert.Same(shape == "user" ? indexer : null, bound.Indexer);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        if(shape != "array")
        {
            Assert.Same(integer, bound.ParameterType);
            Assert.Same(f.Built.Type("Int16"), bound.Index.Type);
        }
    }

    private static IndexSuffixPostfixSuffixNode Index(ExpressionNode? value = null)
    {
        var node = BindingFragments.At<IndexSuffixPostfixSuffixNode>(45);
        node.Index = value ?? BindingFragments.Expression(Integer("0"));
        return node;
    }

    private static IntegerLiteralExpressionPrimaryNode Integer(string value)
    {
        var node = BindingFragments.At<IntegerLiteralExpressionPrimaryNode>();
        node.IntegerLiteral = BindingFragments.Token(value);
        return node;
    }
}