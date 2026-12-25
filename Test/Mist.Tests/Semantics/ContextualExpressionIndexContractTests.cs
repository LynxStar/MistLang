using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Theory]
    [InlineData("declared", "Int32")]
    [InlineData("declared beside a two-parameter indexer", "Int32")]
    [InlineData("intrinsic", "Int32")]
    [InlineData("intrinsic over a refinement", "Int32")]
    public void AnIndexNoIndexerTakesAsTheEnclosingTargetHasItIsWrittenAgainstItsParameter(string shape, string written)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var widget = HandBuiltModel.Class("Widget");
        IMistType position = shape == "intrinsic over a refinement" ? HandBuiltModel.Refined(integer, "Bounds") : integer;
        widget.IndexersList.Add(new Indexer(text, [new Parameter("position", position)], DeclarationFragments.Public with { IsIntrinsic = shape.StartsWith("intrinsic", StringComparison.Ordinal) })
        { DeclaringType = widget });
        if(shape == "declared beside a two-parameter indexer")
        {
            widget.IndexersList.Add(new Indexer(text, [new Parameter("row", text), new Parameter("column", text)], DeclarationFragments.Public) { DeclaringType = widget });
        }

        Expression bound;
        using(f.Binding.PushTargetType(text))
        {
            bound = IndexBinder.Bind(
                Index(BindingFragments.Expression(BindingFragments.At<DefaultLiteralExpressionPrimaryNode>())),
                HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(f.Built.Type(written), Assert.IsType<IndexExpression>(bound).Index.Type);
    }

    [Theory]
    [InlineData("lambda", false)]
    [InlineData("lambda", true)]
    [InlineData("method name", false)]
    [InlineData("method name", true)]
    [InlineData("default", false)]
    [InlineData("default", true)]
    public void AnIndexThatNeedsATargetIsWrittenAgainstTheParameterItsIndexersShareAndElseTheEnclosingTarget(string form, bool shared)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var function = f.Built.Interner.GetOrCreateFunctionType([integer], integer);
        var widget = HandBuiltModel.Class("Widget");
        var taking = new Indexer(shared ? text : function, [new Parameter("step", function)], DeclarationFragments.Public) { DeclaringType = widget };
        widget.IndexersList.Add(taking);
        if(!shared)
        {
            widget.IndexersList.Add(new Indexer(function, [new Parameter("key", text)], DeclarationFragments.Public) { DeclaringType = widget });
        }

        f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), f.Function("Step", integer, integer), f.Diagnostics);
        var written = form switch
        {
            "lambda" => new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("x"))) },
            "method name" => BindingFragments.Expression(BindingFragments.Identifier("Step")),
            _ => BindingFragments.Expression(BindingFragments.At<DefaultLiteralExpressionPrimaryNode>()),
        };

        Expression bound;
        using(f.Binding.PushTargetType(shared ? text : function))
        {
            bound = IndexBinder.Bind(Index(written), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var index = Assert.IsType<IndexExpression>(bound);
        Assert.Same(taking, index.Indexer);
        Assert.Same(function, index.Index.Type);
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
    [InlineData("default", "MIST0379")]
    [InlineData("method name", "MIST0387")]
    [InlineData("unknown name", "MIST0296")]
    public void AnIndexNoTargetReachesIsRefusedOnceAndItsTrialReportsNothing(string form, string refusal)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        var widget = HandBuiltModel.Class("Widget");
        widget.IndexersList.Add(new Indexer(text, [new Parameter("position", integer)], DeclarationFragments.Public) { DeclaringType = widget });
        widget.IndexersList.Add(new Indexer(text, [new Parameter("key", text)], DeclarationFragments.Public) { DeclaringType = widget });
        f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), f.Function("Step", integer, integer), f.Diagnostics);
        PrimaryNode written = form switch
        {
            "default" => BindingFragments.At<DefaultLiteralExpressionPrimaryNode>(),
            "method name" => BindingFragments.Identifier("Step"),
            _ => BindingFragments.Identifier("missing"),
        };

        Expression bound;
        using(f.Binding.PushTargetType(form == "unknown name" ? text : null))
        {
            bound = IndexBinder.Bind(Index(BindingFragments.Expression(written)), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        _ = Assert.IsType<ErrorExpression>(bound);
        Assert.Equal(refusal, Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ATrialOfAnIndexDeclaresNothingTheBindingAfterItMeetsAgain()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var widget = HandBuiltModel.Class("Widget");
        var taking = new Indexer(text, [new Parameter("flag", f.Built.Type("Boolean"))], DeclarationFragments.Public) { DeclaringType = widget };
        widget.IndexersList.Add(taking);
        widget.IndexersList.Add(new Indexer(text, [new Parameter("key", text)], DeclarationFragments.Public) { DeclaringType = widget });
        _ = f.Local("n", f.Built.Type("Int64"));
        var written = (AssignmentFormExpressionNode)BindingFragments.Expression(BindingFragments.Identifier("n"));
        var relational = (RelationalComparisonRelationalNode)written.Assignment.Target.Left.Left.Left.Left;
        written.Assignment.Target.Left.Left.Left.Left = new IsExpressionRelationalNode
        {
            Left = relational.Left,
            Pattern = new PatternNode
            {
                OrPattern = new OrPatternNode
                {
                    Left = new AndPatternNode
                    {
                        Left = new DirectPatternUnaryPatternNode
                        {
                            Primary = new TypePatternPrimaryPatternNode { Type = BindingFragments.TypeName("Int64"), Name = BindingFragments.Token("seen") },
                        },
                    },
                },
            },
        };

        Expression bound;
        using(f.Binding.PushTargetType(text))
        {
            bound = IndexBinder.Bind(Index(written), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(taking, Assert.IsType<IndexExpression>(bound).Indexer);
        Assert.NotNull(f.Scope.Lookup(new LookupRequest("seen", MemberVisibility.InstanceAndStatic, null)));
    }

    [Theory]
    [InlineData("Index", "Index")]
    [InlineData("Range", "Range")]
    [InlineData("Int16", "Int32")]
    [InlineData("default", "Int32")]
    public void ASwitchIndexIsWrittenAgainstThePositionUnlessItIsAnIndexOrARangeOfItself(string arm, string written)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var text = f.Built.Type("String");
        text.IndexersList.Add(new Indexer(integer, [new Parameter("position", integer)], DeclarationFragments.Public with { IsIntrinsic = true }) { DeclaringType = text });
        _ = f.Local("n", integer);
        _ = f.Local("picked", f.Built.Type(arm == "default" ? "Int32" : arm));
        PrimaryNode result = arm == "default" ? BindingFragments.At<DefaultLiteralExpressionPrimaryNode>() : BindingFragments.Identifier("picked");

        Expression bound;
        using(f.Binding.PushTargetType(text))
        {
            bound = IndexBinder.Bind(Index(Switch(result)), HandBuiltModel.Literal(text), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var selection = Assert.IsType<SwitchExpression>(Assert.IsType<IndexExpression>(bound).Index);
        Assert.Same(f.Built.Type(written), selection.Type);
        Assert.Same(f.Built.Type(arm == "default" ? written : arm), Assert.Single(selection.Arms).Result.Type);
    }

    [Theory]
    [InlineData("Int16", "String", "Int16", "switch of 1", true, "Int16")]
    [InlineData("Pos", "String", "Pos", "switch of 1", true, "Pos")]
    [InlineData("Pos", "String", "Small", "switch of 1", true, "Pos")]
    [InlineData("Regex", "Int32", "Regex", "text", true, "Regex")]
    [InlineData("Regex", "String", "Regex", "text", true, "Regex")]
    [InlineData("Regex", "String", "Regex", "switch of text", true, "Regex")]
    [InlineData("String", "Int32", "String", "switch of 1", false, "Int32")]
    [InlineData("unknown", "Int32", "Regex", "text", true, "Regex")]
    [InlineData("unknown", "Int32", "Regex", "switch of text", true, "Regex")]
    [InlineData("unknown", "Int32", "Int64[]", "array of 1", true, "Int64")]
    [InlineData("unknown", "", "Regex", "text", true, "Regex")]
    [InlineData("unknown", "", "Regex", "switch of text", true, "Regex")]
    [InlineData("unknown", "", "Int64[]", "array of 1", true, "Int64")]
    [InlineData("unknown", "String", "Pos", "switch of 1", true, "unknown")]
    [InlineData("unknown", "String", "Pos[]", "array of 1", true, "Int32")]
    [InlineData("unknown", "", "Pos", "switch of 1", true, "unknown")]
    [InlineData("unknown", "", "Pos[]", "array of 1", true, "Int32")]
    [InlineData("Pos", "", "Int32", "switch of 1", true, "Pos")]
    [InlineData("unknown", "", "func<Int32, Int32>", "lambda", true, "func<Int32, Int32>")]
    [InlineData("unknown", "String", "func<Int32, Pos>", "typed lambda", true, "func<Int32, Int32>")]
    [InlineData("unknown", "", "func<Int32, Pos>", "typed lambda", true, "func<Int32, Int32>")]
    [InlineData("unknown", "", "func<Int32, Pos>", "lambda", true, "func<Int32, Pos>")]
    [InlineData("unknown", "String", "func<Int32, Pos>", "lambda", true, "func<Int32, Pos>")]
    public void AnIndexKeepsTheEnclosingTargetOnlyWhereAnIndexerTakesItAsThatTargetHasIt(
        string key, string other, string target, string form, bool keyed, string written)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        f.Register(f.Built.Type("Array<,>"));
        var known = new Dictionary<string, IMistType>
        {
            ["Pos"] = HandBuiltModel.Refined(integer, "Pos"),
            ["Small"] = HandBuiltModel.Refined(integer, "Small"),
            ["unknown"] = UnknownType.Instance,
        };
        known["func<Int32, Int32>"] = f.Built.Interner.GetOrCreateFunctionType([integer], integer);
        known["func<Int32, Pos>"] = f.Built.Interner.GetOrCreateFunctionType([integer], known["Pos"]);
        var widget = HandBuiltModel.Class("Widget");
        var first = new Indexer(named(target), [new Parameter("key", named(key))], DeclarationFragments.Public) { DeclaringType = widget };
        widget.IndexersList.Add(first);
        var second = other.Length == 0 ? null : new Indexer(named(target), [new Parameter("other", named(other))], DeclarationFragments.Public) { DeclaringType = widget };
        if(second is not null)
        {
            widget.IndexersList.Add(second);
        }

        _ = f.Local("n", integer);
        PrimaryNode leaf = form.EndsWith("text", StringComparison.Ordinal)
            ? new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"a+\"") }
            : Integer("1");
        var value = form switch
        {
            "lambda" or "typed lambda" => new LambdaFormExpressionNode
            {
                Lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier("x")), form == "lambda" ? null : "Int32"),
            },
            "array of 1" => BindingFragments.Expression(Array(leaf)),
            "text" => BindingFragments.Expression(leaf),
            _ => Switch(leaf),
        };

        Expression bound;
        using(f.Binding.PushTargetType(named(target)))
        {
            bound = IndexBinder.Bind(Index(value), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var index = Assert.IsType<IndexExpression>(bound);
        Assert.Same(keyed ? first : second, index.Indexer);
        Assert.Same(named(written), index.Index is ArrayLiteralExpression literal ? literal.ElementType : index.Index.Type);

        IMistType named(string name)
        {
            return name.EndsWith("[]", StringComparison.Ordinal)
                ? f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [named(name[..^2]), f.Built.Interner.GetOrCreateUnknownValue(integer)])
                : known.GetValueOrDefault(name) ?? f.Built.Type(name);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(12)]
    public void AnIndexInsideAnIndexIsWrittenAsThePositionHasItAtEveryDepth(int depth)
    {
        var f = new BindingFragments();
        var pattern = f.Built.Type("Regex");
        var widget = HandBuiltModel.Class("Widget");
        widget.IndexersList.Add(new Indexer(pattern, [new Parameter("key", UnknownType.Instance)], DeclarationFragments.Public) { DeclaringType = widget });
        _ = f.Local("widget", widget);
        var written = BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"a+\"") });
        for(var level = 1; level < depth; level++)
        {
            written = BindingFragments.Expression(BindingFragments.Identifier("widget"), Index(written));
        }

        Expression bound;
        using(f.Binding.PushTargetType(pattern))
        {
            bound = IndexBinder.Bind(Index(written), HandBuiltModel.Literal(widget), f.Binding, f.Builder);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var innermost = Assert.IsType<IndexExpression>(bound).Index;
        while(innermost is IndexExpression nested)
        {
            innermost = nested.Index;
        }

        Assert.Same(pattern, innermost.Type);
    }

    private static ArrayLiteralExpressionPrimaryNode Array(PrimaryNode element)
    {
        var literal = BindingFragments.At<ArrayLiteralExpressionPrimaryNode>();
        literal.Elements = new ArrayElementListNode { First = BindingFragments.Expression(element), Expressions = [] };
        return literal;
    }

    private static ExpressionNode Switch(PrimaryNode result)
    {
        var selection = BindingFragments.At<SwitchExpressionSuffixPostfixSuffixNode>();
        selection.Arms = new SwitchArmListNode
        {
            SwitchArm = new SwitchArmNode
            {
                Pattern = new PatternNode
                {
                    OrPattern = new OrPatternNode
                    {
                        Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = new DiscardPatternPrimaryPatternNode() } },
                    },
                },
                Result = BindingFragments.Expression(result),
            },
        };
        return BindingFragments.Expression(BindingFragments.Identifier("n"), selection);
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